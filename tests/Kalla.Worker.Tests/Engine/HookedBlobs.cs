using Kalla.Domain.Ports;

namespace Kalla.Worker.Tests.Engine;

/// <summary>A store that says what is listed and deleted before it is, or fails then.</summary>
internal sealed class HookedBlobs(IBlobStore inner) : IBlobStore
{
    public Action<string>? Listing { get; init; }

    public Func<string, Task>? Deleting { get; init; }

    public Func<string, Task>? Putting { get; init; }

    public IAsyncEnumerable<BlobInfo> ListAsync(BlobKey prefix, CancellationToken cancellationToken)
    {
        Listing?.Invoke(prefix.Value);
        return inner.ListAsync(prefix, cancellationToken);
    }

    public async Task DeleteAsync(BlobKey key, CancellationToken cancellationToken)
    {
        await (Deleting?.Invoke(key.Value) ?? Task.CompletedTask);
        await inner.DeleteAsync(key, cancellationToken);
    }

    public async Task<BlobWriteResult> PutAsync(BlobKey key, Stream content, long? length, CancellationToken cancellationToken)
    {
        await (Putting?.Invoke(key.Value) ?? Task.CompletedTask);
        return await inner.PutAsync(key, content, length, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(BlobKey key, BlobRange? range, CancellationToken cancellationToken) => inner.OpenReadAsync(key, range, cancellationToken);

    public Task<bool> ExistsAsync(BlobKey key, CancellationToken cancellationToken) => inner.ExistsAsync(key, cancellationToken);

    public Task<BlobWriteResult> PromoteAsync(BlobKey from, BlobKey to, CancellationToken cancellationToken) => inner.PromoteAsync(from, to, cancellationToken);

    public Task DeletePrefixAsync(BlobKey prefix, CancellationToken cancellationToken) => inner.DeletePrefixAsync(prefix, cancellationToken);
}
