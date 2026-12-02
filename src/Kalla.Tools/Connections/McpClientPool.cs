using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using Kalla.Domain.Tools;
using Kalla.Tools.Auth;
using Kalla.Tools.Verification;

namespace Kalla.Tools.Connections;

/// <summary>
/// One pooled <see cref="McpClient"/> per (server, config version) per process, shared by every call (tools design §4.2,
/// §4.3): Streamable HTTP only, no client capabilities, credentials added per request by <see cref="ToolAuthHandler"/>,
/// the hosted-subnet check on every connection, no redirects or cookies, and none of the service defaults' resilience
/// handlers. A client is recreated on a newer config version, after its transport closed or a session 404, and when its
/// <see cref="McpClient.Completion"/> has completed; unused clients close after <c>Tools:PooledClientIdleTimeout</c>, and
/// at most <c>Tools:MaxPooledClients</c> are kept (the least recently used goes first). Each (re)connection re-lists and
/// verifies the tools (<see cref="DefinitionVerifier"/>) before its first call. A retired client is disposed when its last
/// lease ends.
/// </summary>
public sealed partial class McpClientPool : IAsyncDisposable
{
    private static readonly string ClientVersion =
        (typeof(McpClientPool).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    private readonly IOptions<ToolsOptions> _options;
    private readonly HostedEndpointGuard _guard;
    private readonly IToolCredentialResolver _resolver;
    private readonly ToolRefusals _refusals;
    private readonly ToolDisableList _disabled;
    private readonly DefinitionVerifier _verifier;
    private readonly ILoggerFactory _loggers;
    private readonly ILoggerFactory _sdkLoggers;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<(Guid Server, long Version), Entry> _entries = [];
    private readonly ITimer _sweeper;
    private bool _disposed;

    public McpClientPool(IOptions<ToolsOptions> options, HostedEndpointGuard guard, IToolCredentialResolver resolver, ToolRefusals refusals,
        ToolDisableList disabled, DefinitionVerifier verifier, ILoggerFactory loggers, TimeProvider time)
    {
        _options = options;
        _guard = guard;
        _resolver = resolver;
        _refusals = refusals;
        _disabled = disabled;
        _verifier = verifier;
        _loggers = loggers;
        _sdkLoggers = new SdkLoggerFactory(loggers);
        _logger = loggers.CreateLogger<McpClientPool>();
        _time = time;
        _sweeper = time.CreateTimer(_ => Sweep(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The clients held now (tests and metrics).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the server's pooled client, connecting and verifying first when there is none.
    /// When the pooled client turns out stale (its transport closed, or a session 404), it is retired; with
    /// <paramref name="retryOnStaleClient"/> the action runs once more on a new connection, never more than once per call.
    /// </summary>
    public async Task<T> UseAsync<T>(ToolServerEntry server, ToolRegistrySnapshot registry, Func<McpClient, CancellationToken, Task<T>> action,
        bool retryOnStaleClient, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        for (var attempt = 0; ; attempt++)
        {
            var (entry, client, fresh) = await LeaseAsync(server, registry, cancellationToken);
            try
            {
                return await action(client, cancellationToken);
            }
            catch (Exception e) when (IsStale(e) || client.Completion.IsCompleted)
            {
                Retire(entry);
                if (!retryOnStaleClient || fresh || attempt > 0)
                {
                    throw;
                }

                LogReconnect(_logger, server.Id, e.GetType().Name);
            }
            finally
            {
                Return(entry);
            }
        }
    }

    /// <summary>A transport closed or a session 404 (the SDK throws <see cref="HttpRequestException"/> with 404 for it, §4.3).</summary>
    public static bool IsStale(Exception e) =>
        e is ClientTransportClosedException || (e is HttpRequestException { StatusCode: HttpStatusCode.NotFound });

    public async ValueTask DisposeAsync()
    {
        List<Entry> entries;
        lock (_gate)
        {
            _disposed = true;
            entries = [.. _entries.Values];
            _entries.Clear();
        }

        await _sweeper.DisposeAsync();
        foreach (var entry in entries)
        {
            entry.Retired = true;
            await entry.DisposeAsync();
        }
    }

    private async Task<(Entry Entry, McpClient Client, bool Fresh)> LeaseAsync(ToolServerEntry server, ToolRegistrySnapshot registry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(registry);
        Entry entry;
        bool created;
        var retired = new List<Entry>();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var key = (server.Id, registry.Version);
            if (_entries.TryGetValue(key, out var existing) && existing.Connection.IsCompleted
                && (existing.Connection.IsFaulted || existing.Connection.IsCanceled || existing.Connection.Result.Completion.IsCompleted))
            {
                _entries.Remove(key);
                existing.Retired = true;
                retired.Add(existing);
                existing = null;
            }

            created = existing is null;
            if (existing is null)
            {
                // Older versions of this server's client are retired: a call already on one ends on it.
                foreach (var old in _entries.Where(e => e.Key.Server == server.Id && e.Key.Version != registry.Version).ToList())
                {
                    _entries.Remove(old.Key);
                    old.Value.Retired = true;
                    retired.Add(old.Value);
                }

                while (_entries.Count >= _options.Value.MaxPooledClients)
                {
                    var lru = _entries.MinBy(e => e.Value.LastUsed);
                    _entries.Remove(lru.Key);
                    lru.Value.Retired = true;
                    retired.Add(lru.Value);
                }

                existing = new Entry();
                existing.Connection = ConnectAsync(server, registry, existing);
                _entries[key] = existing;
            }

            entry = existing;
            entry.Leases++;
            entry.LastUsed = _time.GetUtcNow();
        }

        foreach (var old in retired)
        {
            await old.ReleaseIfUnusedAsync();
        }

        try
        {
            var client = await entry.Connection.WaitAsync(cancellationToken);
            await ReverifyIfDueAsync(entry, client, server, registry, cancellationToken);
            return (entry, client, created);
        }
        catch
        {
            if (entry.Connection.IsFaulted || entry.Connection.IsCanceled)
            {
                Retire(entry);
            }

            Return(entry);
            throw;
        }
    }

    private void Return(Entry entry)
    {
        bool dispose;
        lock (_gate)
        {
            entry.Leases--;
            entry.LastUsed = _time.GetUtcNow();
            dispose = entry.Retired && entry.Leases == 0;
        }

        if (dispose)
        {
            _ = entry.DisposeAsync().AsTask();
        }
    }

    private void Retire(Entry entry)
    {
        lock (_gate)
        {
            foreach (var pair in _entries.Where(p => ReferenceEquals(p.Value, entry)).ToList())
            {
                _entries.Remove(pair.Key);
            }

            entry.Retired = true;
        }
    }

    private void Sweep()
    {
        var idle = new List<Entry>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var cutoff = _time.GetUtcNow() - _options.Value.PooledClientIdleTimeout;
            foreach (var pair in _entries.Where(p => p.Value.Leases == 0 && p.Value.LastUsed < cutoff).ToList())
            {
                _entries.Remove(pair.Key);
                pair.Value.Retired = true;
                idle.Add(pair.Value);
            }
        }

        foreach (var entry in idle)
        {
            _ = entry.DisposeAsync().AsTask();
        }
    }

    /// <summary>The connection and its verification (§4.2, §4.4); its own deadline, so one caller's cancellation does not fail the rest.</summary>
    /// <summary>
    /// A client in steady use is verified again before its next call once its last verification is older than
    /// <c>Tools:VerifyInterval</c> (tools design §4.3), so a server that changes a definition without dropping the
    /// connection is caught within that interval. One verification at a time per client; callers wait for it.
    /// </summary>
    private async Task ReverifyIfDueAsync(Entry entry, McpClient client, ToolServerEntry server, ToolRegistrySnapshot registry, CancellationToken cancellationToken)
    {
        Task due;
        lock (_gate)
        {
            if (entry.Reverifying is null)
            {
                if (_time.GetUtcNow() - entry.VerifiedAt < _options.Value.VerifyInterval)
                {
                    return;
                }

                entry.Reverifying = ReverifyAsync(entry, client, server, registry);
            }

            due = entry.Reverifying;
        }

        try
        {
            await due.WaitAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Retire(entry);
            throw;
        }
    }

    private async Task ReverifyAsync(Entry entry, McpClient client, ToolServerEntry server, ToolRegistrySnapshot registry)
    {
        await Task.Yield();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _verifier.VerifyAsync(client, server, registry, timeout.Token);
            lock (_gate)
            {
                entry.VerifiedAt = _time.GetUtcNow();
            }
        }
        catch (Exception e) when (Refusal(e) is { } refusal && !ReferenceEquals(refusal, e))
        {
            ExceptionDispatchInfo.Throw(refusal);
        }
        finally
        {
            lock (_gate)
            {
                entry.Reverifying = null;
            }
        }
    }

    private async Task<McpClient> ConnectAsync(ToolServerEntry server, ToolRegistrySnapshot registry, Entry entry)
    {
        await Task.Yield();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        if (!Uri.TryCreate(server.Url, UriKind.Absolute, out var endpoint))
        {
            throw new ToolConnectionException(ToolConnectionException.UrlRefused, "The tool server's URL is not absolute.");
        }

        _guard.CheckUrl(endpoint);
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(3),
            MaxResponseHeadersLength = 32,
            ConnectCallback = _guard.ConnectAsync,
        };
        // The response cap of a tools/call (§4.7 step 5) sees the final response; outside a call it passes everything.
        var http = new HttpClient(new Execution.ResponseCapHandler
        {
            InnerHandler = new ToolAuthHandler(server, _resolver, _refusals, _disabled, _time) { InnerHandler = sockets },
        })
        {
            // Each call has its own deadline (§4.7); the client's is only a backstop.
            Timeout = TimeSpan.FromSeconds(60),
        };
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = server.Slug,
            EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, _sdkLoggers, ownsHttpClient: true);

        McpClient? client = null;
        try
        {
            client = await McpClient.CreateAsync(transport, new McpClientOptions
            {
                ClientInfo = new() { Name = "kalla-tools", Version = ClientVersion },
                DiscoverProbeTimeout = TimeSpan.FromSeconds(2),
                InitializationTimeout = TimeSpan.FromSeconds(5),
                Capabilities = new(),
            }, _sdkLoggers, timeout.Token);
            await _verifier.VerifyAsync(client, server, registry, timeout.Token);
            lock (_gate)
            {
                entry.VerifiedAt = _time.GetUtcNow();
            }

            LogConnected(_logger, server.Id, registry.Version);
            return client;
        }
        catch (Exception e)
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }
            else
            {
                await transport.DisposeAsync();
            }

            // The connect callback's and the auth handler's refusals arrive wrapped by the HTTP stack and the SDK.
            if (Refusal(e) is { } refusal && !ReferenceEquals(refusal, e))
            {
                ExceptionDispatchInfo.Throw(refusal);
            }

            throw;
        }
    }

    /// <summary>The hub's own refusal inside <paramref name="e"/>, if it carries one.</summary>
    public static Exception? Refusal(Exception e)
    {
        for (var current = e; current is not null; current = current.InnerException)
        {
            if (current is ToolConnectionException or ToolAuthException)
            {
                return current;
            }
        }

        return null;
    }

    [LoggerMessage(LogLevel.Information, "Connected to tool server {ToolServerId} at config version {ConfigVersion} and verified its tools")]
    private static partial void LogConnected(ILogger logger, Guid toolServerId, long configVersion);

    [LoggerMessage(LogLevel.Information, "The pooled client of tool server {ToolServerId} was stale ({Error}); reconnecting once")]
    private static partial void LogReconnect(ILogger logger, Guid toolServerId, string error);

    private sealed class Entry
    {
        public Task<McpClient> Connection { get; set; } = null!;

        /// <summary>When the client's tools were last listed and verified.</summary>
        public DateTimeOffset VerifiedAt { get; set; }

        /// <summary>The verification in progress, if any (<see cref="ReverifyIfDueAsync"/>).</summary>
        public Task? Reverifying { get; set; }

        public int Leases { get; set; }

        public DateTimeOffset LastUsed { get; set; }

        public bool Retired { get; set; }

        private int _disposed;

        public async Task ReleaseIfUnusedAsync()
        {
            if (Leases == 0)
            {
                await DisposeAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            try
            {
                var client = await Connection;
                await client.DisposeAsync();
            }
            catch
            {
                // A connection that failed has nothing to close.
            }
        }
    }
}

/// <summary>
/// The loggers the MCP SDK gets: Error and above only. At Debug and Trace the SDK logs every JSON-RPC message with its
/// arguments and results (<c>"sending method 'tools/call' request. Request: …"</c>); at Information and Warning it logs
/// text a server wrote (a JSON-RPC <c>error.message</c>, <c>ServerInfo</c>, a cancellation's reason), which can echo
/// arguments. None of that may reach a log (tools design §10), whatever level an operator sets; the hub logs the
/// outcomes itself.
/// </summary>
internal sealed class SdkLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => new Capped(inner.CreateLogger(categoryName));

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose()
    {
        // The inner factory belongs to the host.
    }

    private sealed class Capped(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error && inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
