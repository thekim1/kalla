namespace Kalla.Worker.Processing.Detect;

/// <summary>
/// The <c>RawContent</c> stage value (engine design §2.2) as processing reads it: the bytes, what the source declared,
/// and the document facts later stages need (URL or upload name, dates from the fetch).
/// </summary>
public sealed record RawContent(ReadOnlyMemory<byte> Bytes, string? DeclaredMediaType)
{
    public Uri? Url { get; init; }

    /// <summary>Upload file name (path rules match it, processing design §7); never the title.</summary>
    public string? DisplayName { get; init; }

    /// <summary>HTTP <c>Last-Modified</c> (the last date candidate, processing design §7).</summary>
    public DateTimeOffset? HttpLastModified { get; init; }

    /// <summary>The sitemap <c>lastmod</c>, set only when the site profile marks it reliable for the host.</summary>
    public DateTimeOffset? ReliableLastmod { get; init; }
}

/// <summary>Inspect page signals (<c>contracts/parser/v1/inspect-result.schema.json</c> <c>InspectPage</c>).</summary>
public sealed record InspectPageSignals(int Page)
{
    public int? TextChars { get; init; }

    public int? BadChars { get; init; }

    public double? GarbledScore { get; init; }

    public double? ImageCoverage { get; init; }

    public int? PathObjects { get; init; }
}

/// <summary>The parser's <c>/v1/inspect</c> answer as the parse plan reads it (inspect-result.schema.json).</summary>
public sealed record InspectFacts(string Format, int? PageCount, bool Rangeable, IReadOnlyList<InspectPageSignals> Pages)
{
    /// <summary><c>none</c>, <c>owner_only</c> or <c>user_password</c>.</summary>
    public string? Encrypted { get; init; }

    /// <summary>The refusal code (<c>encrypted</c>, <c>too_many_pages</c>, <c>unsupported_format</c>, <c>format_deferred</c>, …).</summary>
    public string? Refusal { get; init; }
}

/// <summary>
/// The parser's <c>/v1/inspect</c> (parser design §6.2, own lane, 10 s). Implemented over <c>ParserClient</c> once its
/// inspect call is merged (P1a item 5); a <c>busy</c> answer is thrown as <see cref="Parsing.ParserException"/> with 503
/// and requeues the job without an attempt (engine design §7.3).
/// </summary>
public interface IDocumentInspector
{
    Task<InspectFacts> InspectAsync(ReadOnlyMemory<byte> file, string mediaType, string fileExtension, CancellationToken cancellationToken);
}

/// <summary>What <c>detect</c> adds to <c>RawContent</c> (processing design §2); it never changes the bytes.</summary>
public sealed record DetectResult(string MediaType, ParseRoute Route)
{
    public string? MediaTypeDeclared { get; init; }

    public bool MediaTypeMismatch { get; init; }

    /// <summary><c>sv</c>, <c>en</c>, <c>und</c>; null for parser-bound types (set by <c>clean</c> after parsing).</summary>
    public string? Language { get; init; }

    public InspectFacts? Inspect { get; init; }

    /// <summary>Share of inspected pages that are not clean (§3.1 rule 5) ≥ 0.5.</summary>
    public bool Scanned { get; init; }

    public int? PageCount { get; init; }

    public long Bytes { get; init; }

    /// <summary>The parser's <c>file_ext</c> for the media type.</summary>
    public string? FileExtension { get; init; }
}
