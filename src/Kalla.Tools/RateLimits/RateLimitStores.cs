using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Kalla.Tools.RateLimits;

/// <summary>One counter of a rate-limit check: its key without the minute (e.g. <c>kalla:rl:tool:{toolId}</c>) and its limit a minute.</summary>
public readonly record struct RateLimitCounter(string Key, int Limit);

/// <summary>
/// The seam for rate limits (data-model §11): fixed one-minute windows, keys <c>{key}:{minute}</c> that live 120 s. In
/// memory per instance without Redis (exact with one slot); in Redis when <c>ConnectionStrings:redis</c> is configured.
/// </summary>
public interface IRateLimitStore
{
    /// <summary>
    /// Counts one hit on every counter when each is under its limit this minute; otherwise counts nothing and returns the
    /// index of the first counter at its limit. Null = allowed.
    /// </summary>
    ValueTask<int?> TryHitAsync(IReadOnlyList<RateLimitCounter> counters, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The per-instance store: the default, and the fallback while Redis is down.</summary>
public sealed class InMemoryRateLimitStore : IRateLimitStore
{
    private const int MaxTracked = 100_000;
    private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private long _minute;

    public ValueTask<int?> TryHitAsync(IReadOnlyList<RateLimitCounter> counters, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counters);
        var minute = now.ToUnixTimeSeconds() / 60;
        lock (_gate)
        {
            if (minute != _minute || _counts.Count > MaxTracked)
            {
                // A new minute: last minute's counters can no longer refuse anything.
                _counts.Clear();
                _minute = minute;
            }

            for (var i = 0; i < counters.Count; i++)
            {
                if (_counts.GetValueOrDefault(counters[i].Key) >= counters[i].Limit)
                {
                    return ValueTask.FromResult<int?>(i);
                }
            }

            foreach (var counter in counters)
            {
                _counts.AddOrUpdate(counter.Key, 1, (_, n) => n + 1);
            }
        }

        return ValueTask.FromResult<int?>(null);
    }
}

/// <summary>
/// Redis (tools design §4.9; data-model §11): every counter checked and counted in one Lua script (<c>GET</c>, then
/// <c>INCR</c> + <c>EXPIRE</c> 120 s on all when none is at its limit, the gateway's pattern). While Redis is down the
/// per-instance limits apply, logged once a minute.
/// </summary>
public sealed partial class RedisRateLimitStore(IConnectionMultiplexer redis, ILogger<RedisRateLimitStore> logger) : IRateLimitStore
{
    /// <summary>How long a minute's counter lives (<c>RateWindowSeconds</c>, as the gateway).</summary>
    public const int WindowSeconds = 120;

    /// <summary>The Redis timeouts the hub sets unless the connection string has its own (ms): the fallback must be quick.</summary>
    public const int TimeoutMs = 250;

    private const string Script = """
        for i = 1, #KEYS do
          local n = tonumber(redis.call('GET', KEYS[i]) or '0')
          if n >= tonumber(ARGV[i]) then return i end
        end
        for i = 1, #KEYS do
          redis.call('INCR', KEYS[i])
          redis.call('EXPIRE', KEYS[i], tonumber(ARGV[#ARGV]))
        end
        return 0
        """;

    private readonly InMemoryRateLimitStore _fallback = new();
    private long _lastLogged;

    public async ValueTask<int?> TryHitAsync(IReadOnlyList<RateLimitCounter> counters, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counters);
        var minute = now.ToUnixTimeSeconds() / 60;
        var keys = counters.Select(c => (RedisKey)$"{c.Key}:{minute}").ToArray();
        var args = counters.Select(c => (RedisValue)c.Limit).Append(WindowSeconds).ToArray();
        try
        {
            var result = (long)await redis.GetDatabase().ScriptEvaluateAsync(Script, keys, args);
            return result == 0 ? null : (int)result - 1;
        }
        catch (Exception e) when (e is RedisException or TimeoutException)
        {
            var last = Interlocked.Read(ref _lastLogged);
            if (now.ToUnixTimeSeconds() - last >= 60 && Interlocked.CompareExchange(ref _lastLogged, now.ToUnixTimeSeconds(), last) == last)
            {
                LogRedisDown(logger, e.GetType().Name);
            }

            return await _fallback.TryHitAsync(counters, now, cancellationToken);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Redis is unavailable for the tool rate limits ({Error}); per-instance limits apply")]
    private static partial void LogRedisDown(ILogger logger, string error);
}
