using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Kalla.Worker;

/// <summary>Where <c>parse</c> sends a document (processing design §3.2).</summary>
public enum ParseRoute
{
    Html,
    Text,
    Csv,
    Parser,

    /// <summary>An unnamed compound file: outcome <c>unsupported</c>, reason <c>format_deferred</c>.</summary>
    Deferred,

    /// <summary>Archives, executables, unknown: outcome <c>unsupported</c>.</summary>
    Unsupported,
}

/// <summary>Media types and their routes (processing design §3.2; parser design §3).</summary>
public static class ProcessingMediaTypes
{
    public const string Html = "text/html";
    public const string Xhtml = "application/xhtml+xml";
    public const string PlainText = "text/plain";
    public const string Markdown = "text/markdown";
    public const string Csv = "text/csv";
    public const string Pdf = "application/pdf";
    public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string Pptx = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Odt = "application/vnd.oasis.opendocument.text";
    public const string Ods = "application/vnd.oasis.opendocument.spreadsheet";
    public const string Odp = "application/vnd.oasis.opendocument.presentation";
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";
    public const string Tiff = "image/tiff";
    public const string Doc = "application/msword";
    public const string Xls = "application/vnd.ms-excel";
    public const string Ppt = "application/vnd.ms-powerpoint";
    public const string Ole = "application/x-ole-storage";
    public const string Rtf = "application/rtf";
    public const string Eml = "message/rfc822";
    public const string Msg = "application/vnd.ms-outlook";

    // Macro-enabled Word, Excel and PowerPoint (A-49; parser design §3.1), lower case as Essence leaves a declared type.
    public const string Docm = "application/vnd.ms-word.document.macroenabled.12";
    public const string Xlsm = "application/vnd.ms-excel.sheet.macroenabled.12";
    public const string Pptm = "application/vnd.ms-powerpoint.presentation.macroenabled.12";

    /// <summary>A macro-enabled package of no format the parser reads (a template, an add-in, a binary workbook).</summary>
    public const string OtherMacroEnabled = "application/vnd.ms-office.macroenabled";
    public const string Zip = "application/zip";
    public const string OctetStream = "application/octet-stream";

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.Ordinal)
    {
        [Pdf] = ".pdf", [Docx] = ".docx", [Pptx] = ".pptx", [Xlsx] = ".xlsx", [Odt] = ".odt", [Ods] = ".ods",
        [Odp] = ".odp", [Png] = ".png", [Jpeg] = ".jpg", [Tiff] = ".tif",
        // Legacy Word, Excel, PowerPoint and RTF: the parser converts them with LibreOffice (parser ume_parser/legacy.py).
        [Doc] = ".doc", [Xls] = ".xls", [Ppt] = ".ppt", [Rtf] = ".rtf",
        // E-mail: Docling's e-mail backend and the parser's attachment splitter (parser design §5; connectors §10).
        [Eml] = ".eml", [Msg] = ".msg",
        // Macro-enabled Office: the parser converts a macro-free copy, never the code parts (parser design §3.1).
        [Docm] = ".docm", [Xlsm] = ".xlsm", [Pptm] = ".pptm",
    };

    // An unnamed compound file stays deferred. Declared text/rtf whose bytes are not RTF ({\rtf, sniffed as application/rtf)
    // is not RTF at all: unsupported (A-47; it used to be format_deferred).
    private static readonly HashSet<string> Deferred = new(StringComparer.Ordinal)
    {
        Ole,
    };

    /// <summary>The parser-bound types: those <see cref="Route"/> sends to <see cref="ParseRoute.Parser"/>.</summary>
    public static IReadOnlyCollection<string> ParserTypes => Extensions.Keys;

    /// <summary>The parser's <c>file_ext</c> for a parser-bound type, else null.</summary>
    public static string? FileExtension(string mediaType) => Extensions.GetValueOrDefault(mediaType);

    /// <summary>Types the parser inspects (PDF, TIFF, Office, ODF; processing design §2).</summary>
    public static bool IsInspected(string mediaType) => mediaType is Pdf or Tiff or Docx or Pptx or Xlsx or Odt or Ods or Odp or Docm or Xlsm or Pptm;

    public static ParseRoute Route(string mediaType) => mediaType switch
    {
        Html or Xhtml => ParseRoute.Html,
        PlainText or Markdown => ParseRoute.Text,
        Csv => ParseRoute.Csv,
        _ when Extensions.ContainsKey(mediaType) => ParseRoute.Parser,
        _ when Deferred.Contains(mediaType) => ParseRoute.Deferred,
        _ => ParseRoute.Unsupported,
    };

    /// <summary>The media type without parameters, lower case (<c>text/html; charset=utf-8</c> → <c>text/html</c>).</summary>
    public static string? Essence(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared))
        {
            return null;
        }

        var semicolon = declared.IndexOf(';', StringComparison.Ordinal);
        return (semicolon < 0 ? declared : declared[..semicolon]).Trim().ToLowerInvariant();
    }
}

/// <summary>
/// Magic-byte sniffing (processing design §2): PDF, ZIP with <c>[Content_Types].xml</c> (OOXML by its part folders), ODF
/// by its <c>mimetype</c> entry, PNG, JPEG, TIFF, OLE (legacy Office), RTF; then the declared type for text. The parser
/// re-sniffs anyway (parser design §3).
/// </summary>
public static class MediaTypeSniffer
{
    private const int MaxZipEntries = 10_000;

    public static string Sniff(ReadOnlySpan<byte> bytes, string? declared)
    {
        var essence = ProcessingMediaTypes.Essence(declared);
        if (bytes.StartsWith("%PDF-"u8))
        {
            return ProcessingMediaTypes.Pdf;
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return ProcessingMediaTypes.Png;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ProcessingMediaTypes.Jpeg;
        }

        if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8))
        {
            return ProcessingMediaTypes.Tiff;
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
        {
            // Legacy .doc/.xls/.ppt/.msg: keep the declared type when there is one (they go to the parser); an undeclared
            // compound file is format_deferred.
            return essence is ProcessingMediaTypes.Doc or ProcessingMediaTypes.Xls or ProcessingMediaTypes.Ppt or ProcessingMediaTypes.Msg
                || (essence is not null && ProcessingMediaTypes.Route(essence) == ParseRoute.Deferred) ? essence : ProcessingMediaTypes.Ole;
        }

        if (bytes.StartsWith(@"{\rtf"u8))
        {
            return ProcessingMediaTypes.Rtf;
        }

        if (bytes.StartsWith("PK\x03\x04"u8))
        {
            return SniffZip(bytes);
        }

        // Text: no magic bytes. Trust a declared text type; sniff HTML when nothing useful was declared.
        if (essence is ProcessingMediaTypes.Html or ProcessingMediaTypes.Xhtml or ProcessingMediaTypes.PlainText
            or ProcessingMediaTypes.Markdown or ProcessingMediaTypes.Csv)
        {
            return essence;
        }

        if (essence is "text/x-markdown")
        {
            return ProcessingMediaTypes.Markdown;
        }

        if (LooksLikeHtml(bytes))
        {
            return ProcessingMediaTypes.Html;
        }

        return essence is null or ProcessingMediaTypes.OctetStream ? ProcessingMediaTypes.OctetStream : essence;
    }

    private static string SniffZip(ReadOnlySpan<byte> bytes)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes.ToArray(), writable: false), ZipArchiveMode.Read);
            var names = archive.Entries.Take(MaxZipEntries).Select(e => e.FullName).ToList();
            if (names.Contains("[Content_Types].xml", StringComparer.Ordinal))
            {
                // Macro-enabled when a code part is there (a VBA project, an Excel 4.0 macro sheet) or the main part's
                // content type says so, whatever the extension (parser design §3.1: the parser names it the same way).
                var macro = OoxmlMacro.IsMacroEnabled(archive);
                if (names.Any(n => n.StartsWith("word/", StringComparison.Ordinal)))
                {
                    return macro ? ProcessingMediaTypes.Docm : ProcessingMediaTypes.Docx;
                }

                if (names.Any(n => n.StartsWith("xl/", StringComparison.Ordinal)))
                {
                    return macro ? ProcessingMediaTypes.Xlsm : ProcessingMediaTypes.Xlsx;
                }

                if (names.Any(n => n.StartsWith("ppt/", StringComparison.Ordinal)))
                {
                    return macro ? ProcessingMediaTypes.Pptm : ProcessingMediaTypes.Pptx;
                }

                if (macro)
                {
                    return ProcessingMediaTypes.OtherMacroEnabled; // unsupported
                }
            }

            if (archive.Entries.FirstOrDefault() is { FullName: "mimetype", Length: < 200 } first)
            {
                using var reader = new StreamReader(first.Open(), Encoding.ASCII);
                var type = reader.ReadToEnd().Trim();
                if (type is ProcessingMediaTypes.Odt or ProcessingMediaTypes.Ods or ProcessingMediaTypes.Odp)
                {
                    return type;
                }
            }
        }
        catch (InvalidDataException)
        {
            // A broken archive is not one of ours.
        }

        return ProcessingMediaTypes.Zip;
    }

    private static bool LooksLikeHtml(ReadOnlySpan<byte> bytes)
    {
        var head = Encoding.UTF8.GetString(bytes[..Math.Min(bytes.Length, 1024)]).TrimStart('﻿', ' ', '\t', '\r', '\n');
        return head.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Whether an OOXML package carries code (parser design §3.1; the parser's <c>ume_parser/macro.py</c> finds the same parts
/// and leaves them out of the copy it converts). A package is macro-enabled when a part is a VBA project's (project, data,
/// signatures) or an Excel 4.0 macro sheet by its name, by a relationship of a code type, or by its content type, or when
/// a main part's content type is a macro-enabled one (its <c>Override</c>, else the <c>Default</c> for <c>xml</c>). Names
/// compare without case, as OPC part names do. Whatever cannot be read safely (two entries of one name, an index part
/// over 32 MB (64 MB in all) or with a DTD, broken XML) counts as macro-enabled: such a file is never served (knowledge design §3.5), and
/// the parser refuses it.
/// </summary>
public static class OoxmlMacro
{
    private const int MaxEntries = 10_000;
    private const long MaxIndexBytes = 32 * 1024 * 1024;
    private const long MaxIndexBytesInAll = 64 * 1024 * 1024;
    private const string TypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly string[] CodeRelationships =
        ["/vbaProject", "/vbaProjectSignature", "/vbaProjectSignatureAgile", "/vbaProjectSignatureV3", "/wordVbaData", "/xlMacrosheet", "/xlIntlMacrosheet"];

    private static readonly string[] CodeContentTypes = ["vbaProject", "vbaData", "vbaProjectSignature", "macrosheet"];

    private static readonly string[] MainParts = ["word/document.xml", "xl/workbook.xml", "ppt/presentation.xml"];

    /// <summary>A VBA project's part (project, data, signatures) or an Excel 4.0 macro sheet, by its name.</summary>
    public static bool IsCodePartName(string name)
    {
        var file = name[(name.LastIndexOf('/') + 1)..];
        return file.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase)
            || file.Equals("vbaData.xml", StringComparison.OrdinalIgnoreCase)
            || (file.StartsWith("vbaProjectSignature", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            || name.StartsWith("xl/macrosheets/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsMacroEnabled(ZipArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var entries = archive.Entries.Take(MaxEntries).ToList();
        if (entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count
            || entries.Any(e => IsCodePartName(e.FullName)))
        {
            return true;
        }

        var budget = MaxIndexBytesInAll;
        try
        {
            var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (entries.FirstOrDefault(e => e.FullName == "[Content_Types].xml") is { } types)
            {
                foreach (var (name, attributes) in Elements(types, TypesNamespace, ref budget))
                {
                    if (name == "Override" && attributes.GetValueOrDefault("PartName") is { } part)
                    {
                        overrides[part.TrimStart('/')] = attributes.GetValueOrDefault("ContentType") ?? "";
                    }
                    else if (name == "Default" && attributes.GetValueOrDefault("Extension") is { } extension)
                    {
                        defaults[extension] = attributes.GetValueOrDefault("ContentType") ?? "";
                    }
                }
            }

            string TypeOf(string part) =>
                overrides.GetValueOrDefault(part) ?? defaults.GetValueOrDefault(Path.GetExtension(part).TrimStart('.')) ?? "";

            if (entries.Any(e => CodeContentTypes.Any(t => TypeOf(e.FullName).Contains(t, StringComparison.OrdinalIgnoreCase)))
                || MainParts.Any(p => TypeOf(p).Contains("macroEnabled", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            foreach (var rels in entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)
                && (e.FullName.StartsWith("_rels/", StringComparison.Ordinal) || e.FullName.Contains("/_rels/", StringComparison.Ordinal))))
            {
                foreach (var (name, attributes) in Elements(rels, RelationshipsNamespace, ref budget))
                {
                    if (name == "Relationship" && attributes.GetValueOrDefault("TargetMode") != "External"
                        && attributes.GetValueOrDefault("Type") is { } type
                        && CodeRelationships.Any(c => type.EndsWith(c, StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception e) when (e is XmlException or InvalidDataException or IOException)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// The child elements of a flat index part in its own namespace, with their attributes that have none (DTDs refused, at
    /// most 32 MB, within the budget). An element of another namespace or a namespaced attribute (<c>x:TargetMode</c>) is not
    /// the one a reader takes, so it is left out, as the parser's <c>_read_flat</c> leaves it out.
    /// </summary>
    private static List<(string Name, Dictionary<string, string> Attributes)> Elements(ZipArchiveEntry entry, string ns, ref long budget)
    {
        if (entry.Length > MaxIndexBytes || (budget -= entry.Length) < 0)
        {
            throw new InvalidDataException("index part too large");
        }

        var found = new List<(string, Dictionary<string, string>)>();
        if (entry.Length == 0)
        {
            return found; // an empty index names nothing (the parser refuses such a package as corrupt)
        }

        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        while (reader.Read())
        {
            if (reader is { NodeType: XmlNodeType.Element, Depth: 1 } && reader.NamespaceURI == ns)
            {
                var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
                {
                    if (reader.NamespaceURI.Length == 0)
                    {
                        attributes[reader.LocalName] = reader.Value;
                    }
                }

                reader.MoveToElement();
                found.Add((reader.LocalName, attributes));
            }
        }

        return found;
    }
}
