using System.Globalization;
using System.Text.Json;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Definitions;
using Kalla.Worker.Parsing;
using Kalla.Worker.Processing.Parse;

namespace Kalla.Worker.Engine;

/// <summary>
/// The per-range parser results of one parse output (engine design §8; data-model §9): write-once blobs under the parse
/// key's prefix, <c>parse/{level}/{key}/ranges/{from}-{to}.{strategy}.result.json</c>, each the parser's
/// <c>result.json</c> of that range. The strategy is part of the name because the post-conversion checks request the same
/// pages again with another strategy. <paramref name="first"/> is told the output's prefix before the first range is stored.
/// </summary>
internal sealed class BlobParseRanges(IBlobStore blobs, string classification, byte[] parseKey, Func<string, CancellationToken, Task>? first = null) : IParseRangeStore
{
    private static readonly JsonSerializerOptions Json = ParserJson.Create();

    private readonly string _output = $"parse/{classification}/{StageKeys.ToHex(parseKey)}";
    private readonly string _prefix = $"parse/{classification}/{StageKeys.ToHex(parseKey)}/ranges";
    private bool _stored;

    public async Task<ParserConvertResult?> GetAsync(ParseRange range, CancellationToken cancellationToken)
    {
        await using var stream = await blobs.OpenReadAsync(Key(range), null, cancellationToken);
        return stream is null ? null : await JsonSerializer.DeserializeAsync<ParserConvertResult>(stream, Json, cancellationToken);
    }

    public async Task PutAsync(ParseRange range, ParserConvertResult result, CancellationToken cancellationToken)
    {
        if (!_stored && first is not null)
        {
            await first(_output, cancellationToken);
            _stored = true;
        }

        using var buffer = new MemoryStream();
        await JsonSerializer.SerializeAsync(buffer, result, Json, cancellationToken);
        buffer.Position = 0;
        await blobs.PutAsync(Key(range), buffer, buffer.Length, cancellationToken);
    }

    private BlobKey Key(ParseRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return new BlobKey(string.Create(CultureInfo.InvariantCulture, $"{_prefix}/{range.From}-{range.To}.{range.Strategy.Replace('@', '-')}.result.json"));
    }
}

/// <summary>
/// An e-mail's attachment parts as raw blobs (connectors §10 step 1): <c>raw/{level}/{sha256}</c>, write-once like every
/// raw blob, so an attachment that was stored before (the same file in another e-mail, a re-run) is not written again.
/// <paramref name="reclaim"/> takes its tombstone first, when it waited for the purge.
/// A part is at most the parser's 90 MB attachment total and is held in memory once while it is hashed.
/// </summary>
internal sealed class RawAttachmentBlobs(IBlobStore blobs, string classification, Func<BlobKey, CancellationToken, Task>? reclaim = null) : IAttachmentBlobs
{
    public async Task<string> PutAsync(Stream body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var buffer = new MemoryStream();
        await body.CopyToAsync(buffer, cancellationToken);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
        buffer.Position = 0;
        await (reclaim?.Invoke(Key(classification, sha), cancellationToken) ?? Task.CompletedTask);
        await blobs.PutAsync(Key(classification, sha), buffer, buffer.Length, cancellationToken);
        return sha;
    }

    public static BlobKey Key(string classification, string sha256) => new($"raw/{classification}/{sha256}");
}
