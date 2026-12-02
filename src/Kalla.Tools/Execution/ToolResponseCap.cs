using System.Net;

namespace Kalla.Tools.Execution;

/// <summary>
/// The response cap of one <c>tools/call</c> (tools design §4.7 step 5): set around the SDK's call so the HTTP handler
/// below it counts that call's response bytes and aborts the response past <see cref="MaxBytes"/>. It flows with the
/// call's async context, which the Streamable HTTP transport keeps while it sends and reads the POST.
/// </summary>
public sealed class ToolCallScope
{
    private static readonly AsyncLocal<ToolCallScope?> CurrentScope = new();
    private long _bytes;
    private int _tooLarge;
    private int _connectFailed;
    private int _capping;

    public ToolCallScope(int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        MaxBytes = maxBytes;
    }

    public static ToolCallScope? Current => CurrentScope.Value;

    public int MaxBytes { get; }

    /// <summary>Response bytes read so far (bodies of every response in the scope).</summary>
    public int Bytes => (int)Math.Min(int.MaxValue, Interlocked.Read(ref _bytes));

    /// <summary>Whether a response went past <see cref="MaxBytes"/> and was aborted.</summary>
    public bool TooLarge => Volatile.Read(ref _tooLarge) == 1;

    /// <summary>A connection the hub's guard could not make within this scope: no request reached the server over it.</summary>
    public bool ConnectFailed => Volatile.Read(ref _connectFailed) == 1;

    /// <summary>Whether responses are counted against the cap now (the <c>tools/call</c> only, not the connection's listing).</summary>
    public bool Capping => Volatile.Read(ref _capping) == 1;

    /// <summary>Marks the current scope's connection as failed (<see cref="ResponseCapHandler"/>).</summary>
    public static void MarkConnectFailed()
    {
        if (CurrentScope.Value is { } scope)
        {
            Volatile.Write(ref scope._connectFailed, 1);
        }
    }

    public void ResetConnectFailure() => Volatile.Write(ref _connectFailed, 0);

    /// <summary>Counts responses against the cap until the returned value is disposed.</summary>
    public IDisposable Cap()
    {
        Volatile.Write(ref _capping, 1);
        return new Uncap(this);
    }

    /// <summary>Makes this the current scope until the returned value is disposed.</summary>
    public IDisposable Enter()
    {
        var previous = CurrentScope.Value;
        CurrentScope.Value = this;
        return new Exit(previous);
    }

    /// <summary>Counts <paramref name="count"/> bytes; false (and marked too large) past the cap.</summary>
    internal bool Add(long count)
    {
        if (Interlocked.Add(ref _bytes, count) <= MaxBytes)
        {
            return true;
        }

        Volatile.Write(ref _tooLarge, 1);
        return false;
    }

    internal void MarkTooLarge(long declared)
    {
        Interlocked.Exchange(ref _bytes, declared);
        Volatile.Write(ref _tooLarge, 1);
    }

    private sealed class Uncap(ToolCallScope scope) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref scope._capping, 0);
    }

    private sealed class Exit(ToolCallScope? previous) : IDisposable
    {
        public void Dispose() => CurrentScope.Value = previous;
    }
}

/// <summary>The response went past the call's cap; the hub reports <c>too_large</c> (+ 5015).</summary>
public sealed class ToolResponseTooLargeException(int maxBytes) : IOException($"The tool server's response is larger than {maxBytes} bytes.");

/// <summary>
/// In the pooled client's handler chain (tools design §4.7 steps 5 and 6): a request that could not connect is marked on
/// the current <see cref="ToolCallScope"/>; inside a <see cref="ToolCallScope"/> a response whose
/// declared length is over the cap is refused at once, and any other body is counted as it is read and aborted past the
/// cap. Outside a scope (initialisation, <c>tools/list</c>) responses pass unchanged.
/// </summary>
public sealed class ResponseCapHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
        {
            // The request never reached the server. The SDK may report this only as an initialisation timeout, so the
            // call's scope keeps the fact (tools design §4.7 step 6's retry). The connection itself is made off this flow.
            ToolCallScope.MarkConnectFailed();
            throw;
        }


        if (ToolCallScope.Current is not { Capping: true } scope || response.Content is null)
        {
            return response;
        }

        if (response.Content.Headers.ContentLength is { } length && length > scope.MaxBytes)
        {
            scope.MarkTooLarge(length);
            response.Dispose();
            throw new ToolResponseTooLargeException(scope.MaxBytes);
        }

        response.Content = new CappedContent(response.Content, scope);
        return response;
    }

    private sealed class CappedContent : HttpContent
    {
        private readonly HttpContent _inner;
        private readonly ToolCallScope _scope;

        public CappedContent(HttpContent inner, ToolCallScope scope)
        {
            _inner = inner;
            _scope = scope;
            foreach (var header in inner.Headers)
            {
                Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            new CappedStream(await _inner.ReadAsStreamAsync(cancellationToken), _scope);

        protected override Task<Stream> CreateContentReadStreamAsync() => CreateContentReadStreamAsync(CancellationToken.None);

        protected override Stream CreateContentReadStream(CancellationToken cancellationToken) =>
            new CappedStream(_inner.ReadAsStream(cancellationToken), _scope);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await using var capped = await CreateContentReadStreamAsync(cancellationToken);
            await capped.CopyToAsync(stream, cancellationToken);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class CappedStream(Stream inner, ToolCallScope scope) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Count(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Count(int read)
        {
            if (read > 0 && !scope.Add(read))
            {
                throw new ToolResponseTooLargeException(scope.MaxBytes);
            }

            return read;
        }
    }
}
