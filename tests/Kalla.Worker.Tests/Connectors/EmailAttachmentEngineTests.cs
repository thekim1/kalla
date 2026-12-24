using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Parsing;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Engine;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// Connectors design §10 through the engine on the test database: an uploaded <c>.eml</c> and <c>.msg</c> (the parser
/// fixture <c>tests/fixtures/parser/mail.msg</c>, sniffed by its Outlook CLSID) become a parent with child documents
/// (<c>attachment</c>, <c>&lt;parent&gt;#att/&lt;n&gt;</c>, depth, display name), each with its own live set; an e-mail attached to
/// an e-mail gives its attachments as depth-2 children and a third level ends <c>skipped</c> <c>attachment.depth</c>; a
/// reference ends <c>skipped</c> <c>attachment.reference</c>; an attached zip ends <c>unsupported</c> <c>upload.archive</c>
/// and EICAR <c>malware</c> (quarantined, run degraded) while the e-mail is indexed; an e-mail over the parser's limits
/// (<c>limit_exceeded</c>) has no children; replacing the e-mail without an attachment soft-deletes that child; deleting
/// the e-mail soft-deletes every descendant. The parser is a fake that answers from the messages the test registers and
/// streams their attachment parts as the real one does (its contract is proved in Kalla.ContractTests).
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class EmailAttachmentEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");

    [Fact]
    public async Task An_uploaded_email_and_msg_give_parents_and_children_with_depth_type_malware_replace_and_delete_rules()
    {
        var marker = Guid.NewGuid().ToString("N")[..12];
        var parser = new MailConverter();
        var (p1, p2, p3, p4, pm) = (Pdf("protokoll" + marker), Pdf("yttrande" + marker), Pdf("karta" + marker), Pdf("taxa" + marker), Pdf("msgbilaga" + marker));
        var inner = parser.Mail("Underlag " + marker, "Kartan bifogas.", [("karta.pdf", "file", p3)]);
        var forwarded = parser.Mail("Yttrande " + marker, "Yttrandet bifogas.", [("yttrande.pdf", "file", p2), ("underlag.eml", "message", inner)]);
        var attachments = new List<(string Name, string Kind, byte[]? Bytes)>
        {
            ("Protokoll.pdf", "file", p1), ("Vidarebefordrat.eml", "message", forwarded), ("handling.pdf", "file", null),
            ("arkiv.zip", "file", Zip()), ("virus.pdf", "file", Eicar), ("taxa.pdf", "file", p4),
        };
        var mail = parser.Mail("Kallelse " + marker, "Härmed kallas ledamöterna till sammanträde.", attachments);
        var msg = File.ReadAllBytes(Path.Combine(FixturesRoot, "mail.msg"));
        parser.Register(msg, "Kallelse msg " + marker, "Härmed kallas ledamöterna.", [("Bilaga.pdf", "file", pm)]);
        var many = parser.Mail("Många " + marker, "För många bilagor.", []);
        parser.Refuse(many, "limit_exceeded");

        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        await using var site = await EngineKit.SiteAsync((_, _) => Task.FromResult(EngineKit.Html(EngineKit.Page("unused"))));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
        {
            services.AddSingleton<IParserConverter>(parser);
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:mail"));
            services.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        });
        try
        {
            var (slotMail, slotMsg, slotMany) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var run = await UploadKit.CommitAsync(database, BlobRoot, seed,
                (UploadOperation.Add, slotMail, "kallelse.eml", mail), (UploadOperation.Add, slotMsg, "kallelse.msg", msg), (UploadOperation.Add, slotMany, "många.eml", many));

            (await EngineKit.WaitForRunAsync(database, run)).State.ShouldBe(RunStates.Degraded, "the EICAR attachment ends malware");
            var parent = UploadConnector.IdentityOf(slotMail);
            var items = await ItemsAsync(run);
            items[parent].ShouldBe("added|");
            items[parent + "#att/1"].ShouldBe("added|");
            items[parent + "#att/2"].ShouldBe("added|");
            items[parent + "#att/2#att/1"].ShouldBe("added|");
            items[parent + "#att/2#att/2"].ShouldBe("added|", "an e-mail attached to an attached e-mail is a depth-2 document");
            items[parent + "#att/2#att/2#att/1"].ShouldBe("skipped|attachment.depth", "its attachments would be at depth 3");
            items[parent + "#att/3"].ShouldBe("skipped|attachment.reference");
            items[parent + "#att/4"].ShouldBe("unsupported|upload.archive");
            items[parent + "#att/5"].ShouldStartWith("malware|");
            items[parent + "#att/6"].ShouldBe("added|");
            items[UploadConnector.IdentityOf(slotMsg)].ShouldBe("added|");
            items[UploadConnector.IdentityOf(slotMsg) + "#att/1"].ShouldBe("added|");
            items[UploadConnector.IdentityOf(slotMany)].ShouldBe("failed|parser.limit_exceeded");
            items.Keys.ShouldNotContain(UploadConnector.IdentityOf(slotMany) + "#att/1");

            // The rows: kind, parent, ordinal, depth, display name, the parent's title from the subject; each child live on its own.
            (await RowAsync(parent)).ShouldBe($"upload|||0||Kallelse {marker}|live");
            (await RowAsync(parent + "#att/1")).ShouldBe($"attachment|{parent}|1|1|Protokoll.pdf||live");
            (await RowAsync(parent + "#att/2")).ShouldBe($"attachment|{parent}|2|1|Vidarebefordrat.eml|Yttrande {marker}|live");
            (await RowAsync(parent + "#att/2#att/2")).ShouldBe($"attachment|{parent}#att/2|2|2|underlag.eml|Underlag {marker}|live");
            (await RowAsync(parent + "#att/4")).ShouldBe($"attachment|{parent}|4|1|arkiv.zip||none");
            (await LiveTextAsync("protokoll" + marker)).ShouldBe(1);
            (await LiveTextAsync("msgbilaga" + marker)).ShouldBe(1);
            (await LiveTextAsync("karta" + marker)).ShouldBe(0, "a depth-3 attachment is no document");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."QuarantinedFiles" WHERE "SourceId" = $1 AND "Name" = 'virus.pdf'
                """, seed.SourceId)).ShouldBe(1);
            // The sender and the recipients are in no chunk (only the subject and date are in the header block).
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId"
                WHERE d."SourceId" = $1 AND c."Text" LIKE '%@example.org%'
                """, seed.SourceId)).ShouldBe(0);
            (await SlotStateAsync(slotMail)).ShouldBe(UploadStates.Indexed, "the slot is the e-mail's, whatever its children ended");

            // Replace the e-mail without its last attachment: that child is soft-deleted, the others stay.
            attachments.RemoveAt(attachments.Count - 1);
            var replaced = parser.Mail("Kallelse " + marker, "Härmed kallas ledamöterna till sammanträde. Ny tid.", attachments);
            var second = await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Replace, slotMail, "kallelse.eml", replaced));
            await EngineKit.WaitForRunAsync(database, second);
            (await ItemsAsync(second))[parent + "#att/6"].ShouldBe("deleted|attachment.removed");
            (await RowAsync(parent + "#att/6")).ShouldEndWith("|deleted");
            (await RowAsync(parent + "#att/1")).ShouldEndWith("|live");
            (await LiveTextAsync("taxa" + marker)).ShouldBe(0);

            // Delete the e-mail: every descendant follows it.
            var third = await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Delete, slotMail, null, null));
            await EngineKit.WaitForRunAsync(database, third);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE $2 AND "DeletedAt" IS NULL
                """, seed.SourceId, parent + "%")).ShouldBe(0);
            (await LiveTextAsync("protokoll" + marker)).ShouldBe(0);
            (await LiveTextAsync("msgbilaga" + marker)).ShouldBe(1, "the other e-mail's child is untouched");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private static string FixturesRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "tests", "fixtures", "parser")))
            {
                directory = directory.Parent;
            }

            return Path.Combine(directory!.FullName, "tests", "fixtures", "parser");
        }
    }

    private static byte[] Pdf(string marker) => Encoding.ASCII.GetBytes($"%PDF-1.7\n% {marker}\n%%EOF\n");

    private static byte[] Zip()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = new StreamWriter(archive.CreateEntry("fil.txt").Open());
            entry.Write("Innehåll i arkivet.");
        }

        return buffer.ToArray();
    }

    /// <summary>Each run item of the run as <c>identity → outcome|reason</c> (the latest per identity).</summary>
    private async Task<Dictionary<string, string>> ItemsAsync(Guid run)
    {
        var rows = await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce(string_agg("Identity" || '=' || "Outcome" || '|' || coalesce("Reason", ''), E'\n' ORDER BY "Id"), '')
            FROM content."RunItems" WHERE "RunId" = $1
            """, run);
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = line.IndexOf('=', StringComparison.Ordinal);
            items[line[..at]] = line[(at + 1)..];
        }

        return items;
    }

    /// <summary>A document as <c>kind|parent identity|ordinal|depth|display name (children)|title (e-mails)|live/none/deleted</c>.</summary>
    private Task<string> RowAsync(string identity) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT d."IdentityKind" || '|' || coalesce(p."CanonicalIdentity", '') || '|' || coalesce(d."AttachmentOrdinal"::text, '') || '|' || d."Depth"
                   || '|' || CASE WHEN d."IdentityKind" = 'attachment' THEN coalesce(d."DisplayName", '') ELSE '' END
                   || '|' || CASE WHEN d."MediaType" IN ('message/rfc822', 'application/vnd.ms-outlook') THEN coalesce(d."Title", '') ELSE '' END
                   || '|' || CASE WHEN d."DeletedAt" IS NOT NULL THEN 'deleted' WHEN d."LiveChunkSetId" IS NOT NULL THEN 'live' ELSE 'none' END
            FROM content."Documents" d LEFT JOIN content."Documents" p ON p."Id" = d."ParentDocumentId"
            WHERE d."CanonicalIdentity" = $1
            """, identity);

    private Task<long> LiveTextAsync(string marker) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(DISTINCT d."Id") FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId"
            WHERE d."DeletedAt" IS NULL AND c."DeletedAt" IS NULL AND c."Text" LIKE '%' || $1 || '%'
            """, marker);

    private Task<string> SlotStateAsync(Guid slot) =>
        Sql.ScalarAsync<string>(database.Connection(null), """SELECT "State" FROM content."Uploads" WHERE "Id" = $1""", slot);
}

/// <summary>
/// A parser for the e-mail tests: an e-mail registered by its bytes answers with an <c>email_header</c> block, its body, the
/// <c>email</c> metadata and <c>attachments[]</c>, and streams each attachment's bytes as an <c>att-&lt;n&gt;</c> part; a
/// refused one answers the parser error; a PDF answers one paragraph per page with the marker on its comment line.
/// </summary>
internal sealed class MailConverter : IParserConverter
{
    private readonly ConcurrentDictionary<string, (string Subject, string Body, IReadOnlyList<(string Name, string Kind, byte[]? Bytes)> Attachments)> _mails = new();
    private readonly ConcurrentDictionary<string, string> _refused = new();

    /// <summary>An RFC 5322 message (so the worker sniffs it as e-mail) registered with what the parser would find in it.</summary>
    public byte[] Mail(string subject, string body, IReadOnlyList<(string Name, string Kind, byte[]? Bytes)> attachments)
    {
        var bytes = Encoding.UTF8.GetBytes(
            $"From: registrator@example.org\r\nTo: namnd@example.org\r\nSubject: {subject}\r\nMIME-Version: 1.0\r\n" +
            $"Content-Type: text/plain; charset=utf-8\r\n\r\n{body}\r\n{Guid.NewGuid():N}\r\n");
        Register(bytes, subject, body, attachments);
        return bytes;
    }

    public void Register(byte[] bytes, string subject, string body, IReadOnlyList<(string Name, string Kind, byte[]? Bytes)> attachments) =>
        _mails[Sha(bytes)] = (subject, body, attachments);

    public void Refuse(byte[] bytes, string code) => _refused[Sha(bytes)] = code;

    public void Accept(byte[] bytes) => _refused.TryRemove(Sha(bytes), out _);

    public Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken) =>
        ConvertAsync(file, options, null, cancellationToken);

    public async Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options,
        Func<string, Stream, CancellationToken, Task>? attachmentPart, CancellationToken cancellationToken)
    {
        var sha = Sha(file.Span);
        if (_refused.TryGetValue(sha, out var code))
        {
            throw FakeConverter.Error(code);
        }

        if (options.FileExt is ".pdf")
        {
            var marker = Encoding.ASCII.GetString(file.Span).Split('\n')[1].TrimStart('%', ' ');
            var pages = FakeConverter.Pages(options.Pages!.From, options.Pages.To);
            return pages with
            {
                Blocks = [.. pages.Blocks.Select(b => b with { Md = $"Bilagan {marker} beskriver avgifter och handläggning för ärendet." })],
            };
        }

        var (subject, body, attachments) = _mails[sha];
        var listed = new List<ParserEmailAttachment>();
        for (var i = 0; i < attachments.Count; i++)
        {
            var (name, kind, bytes) = attachments[i];
            var index = i + 1;
            if (bytes is null)
            {
                listed.Add(new ParserEmailAttachment(index, name, "application/pdf", null, null, null, kind, null, "reference"));
                continue;
            }

            var part = $"att-{index}";
            listed.Add(new ParserEmailAttachment(index, name, kind == "message" ? "message/rfc822" : "application/octet-stream", null, bytes.Length, Sha(bytes),
                kind, part, null));
            if (attachmentPart is not null)
            {
                using var stream = new MemoryStream(bytes, writable: false);
                await attachmentPart(part, stream, cancellationToken);
            }
        }

        var signals = FakeConverter.Signals(body.Length);
        var format = options.FileExt.TrimStart('.');
        return new ParserConvertResult("parser/v1", options.RequestId, "success",
            new ParserInput(format, format == "msg" ? "application/vnd.ms-outlook" : "message/rfc822", sha, file.Length, null, null, null, "docling"),
            [new ParserPage(null, null, null, null, signals)],
            [
                new ParserBlock("b0", "email_header", null, null, null, null, null, "body", $"{subject}\n2026-10-30 08:00", null, null),
                new ParserBlock("b1", BlockKinds.Paragraph, null, null, null, null, null, "body",
                    $"{body} Ärendet gäller bygglov och marklov i kommunen och handläggs av nämnden under hösten.", null, null),
            ],
            [], [], [], new ParserTimings(1, 0, 1, 0, 0), new ParserBuild("1", "2", "h"), null,
            new ParserEmail(subject, "2026-10-30T08:00:00+01:00", "registrator@example.org", ["namnd@example.org"], [], null, null),
            listed);
    }

    private static string Sha(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
