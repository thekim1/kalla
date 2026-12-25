using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors;
using Kalla.Worker.Jobs;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>The document of a file (an upload slot, or an e-mail's attachment) as its source's level finds it.</summary>
/// <param name="Row">The document, live and with a content; null when the file has none.</param>
/// <param name="Behind">It, its answering copy, or one of its attachments is at another level than the source, or in the other part of the raw content.</param>
/// <param name="Answering">The content of its answering copy.</param>
internal sealed record FileDocument(DocumentRow? Row, bool Behind, byte[]? Answering)
{
    /// <summary>Whether the document's content is <paramref name="sha256"/>.</summary>
    public bool Has(byte[] sha256) => Row?.ContentHash is { } content && content.AsSpan().SequenceEqual(sha256);

    /// <summary>Whether it answers with <paramref name="sha256"/>.</summary>
    public bool AnswersWith(byte[] sha256) => Answering is { } content && content.AsSpan().SequenceEqual(sha256);
}

/// <summary>How the bytes of a file are read by their SHA-256.</summary>
/// <param name="StoreAsync">
/// Stored at the source's level and nothing more: neither scanned nor refused, of the given media type or, without one, the sniffed type.
/// </param>
/// <param name="FetchAsync">As any file: scanned and its type checked, and stored at the level.</param>
internal sealed record FileBytes(Func<byte[], string?, Task<FetchOutcome>> StoreAsync, Func<byte[], Task<FetchOutcome>> FetchAsync);

/// <summary>
/// A source's new level and the documents of its files (engine design §15). The level changes how a file is stored and not what it is, so a
/// document that is not at the level moves whatever comes of the bytes its file has now: with them when they become its content, else with
/// the version it has, and else with the one it answers with. A version that answers has been taken in before and is not scanned again; one
/// that never did is, like any file. A document without a copy that answers, of bytes that are none, takes the level as it is.
/// </summary>
internal sealed class FileLevels(DocumentIngest ingest, JobDatabase database)
{
    private const string OfSql = $"""
        SELECT EXISTS ({SourceLevels.BehindTree}),
               (SELECT s."ContentHash" FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" WHERE d."Id" = $1)
        """;

    private const string EmptySql = """
        UPDATE content."Documents" SET "Classification" = $2, "Partitioned" = $3
         WHERE "Id" = $1 AND "LiveChunkSetId" IS NULL AND ("Classification" <> $2 OR "Partitioned" <> $3)
        """;

    public async Task<FileDocument> OfAsync(DocumentRow? document, string level, bool partitioned, CancellationToken cancellationToken)
    {
        if (document is not { DeletedAt: null, ContentHash: not null })
        {
            return new FileDocument(null, false, null);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OfSql, connection) { Parameters = { Db.P(document.Id), Db.P(level), Db.P(partitioned) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new FileDocument(document, reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1));
    }

    /// <summary>
    /// The end of a file's <c>fetch</c>: <paramref name="outcome"/>, or with <paramref name="finding"/> the malware found in the bytes
    /// before (that reason, and no new finding), and then the document's own version when the file's bytes don't become its content.
    /// </summary>
    public async Task<JobResult> HandleAsync(FetchCase fetch, FetchOutcome outcome, string? finding, FileDocument document, FileBytes bytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(bytes);
        var ends = finding is not null || outcome is not FetchOutcome.Content;
        var versions = document.Behind && ends ? Versions(document, fetch.ContentHash!) : [];
        if (versions.Count == 0 && document.Behind && ends)
        {
            await EmptyAsync(fetch, document, outcome, cancellationToken);
        }

        var first = fetch with { CompletesJob = versions.Count == 0 };
        var result = finding is not null
            ? await ingest.TerminalAsync(first, document.Row, Outcome.Malware, finding, null, cancellationToken)
            : await ingest.HandleAsync(first, outcome, cancellationToken);
        for (var i = 0; i < versions.Count && result is not JobResult.TransientError; i++)
        {
            var version = versions[i];
            var mediaType = document.Has(version) ? document.Row!.MediaType : null;
            var stored = document.AnswersWith(version) ? await bytes.StoreAsync(version, mediaType) : await bytes.FetchAsync(version);
            var last = stored is FetchOutcome.Content || i == versions.Count - 1;
            if (last && stored is not FetchOutcome.Content)
            {
                await EmptyAsync(fetch, document, stored, cancellationToken);
            }

            result = await ingest.HandleAsync(fetch with { DisplayName = null, ContentHash = version, CompletesJob = last }, stored, cancellationToken);
            if (last)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>The versions of the file the document has, but not its bytes now: its content, then what it answers with.</summary>
    private static List<byte[]> Versions(FileDocument document, byte[] now)
    {
        var versions = new List<byte[]>();
        foreach (var version in new[] { document.Row!.ContentHash!, document.Answering })
        {
            if (version is not null && !version.AsSpan().SequenceEqual(now) && !versions.Exists(v => v.AsSpan().SequenceEqual(version)))
            {
                versions.Add(version);
            }
        }

        return versions;
    }

    /// <summary>A document that never got a copy that answers has nothing to store again; one whose bytes are still waited for keeps its level.</summary>
    private async Task EmptyAsync(FetchCase fetch, FileDocument document, FetchOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome is FetchOutcome.Transient || document.Answering is not null)
        {
            return;
        }

        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        var source = fetch.Source;
        await using (var command = new NpgsqlCommand(EmptySql, commit.Connection, commit.Transaction)
        {
            Parameters = { Db.P(document.Row!.Id), Db.P(source.Classification), Db.P(fetch.Partitioned) },
        })
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await SourceLevels.HoldAsync(commit.Connection, commit.Transaction, source.SourceId, source.Classification, cancellationToken);
        await commit.CommitAsync(cancellationToken);
    }
}
