using Npgsql;
using Kalla.Domain.Tools;

namespace Kalla.Infrastructure.Access;

/// <summary>
/// Reads a served skill version's file for <c>read_skill_file</c> (tools design §3.3, §3.8): one primary-key <c>SELECT</c> on
/// <c>config."SkillVersionFiles"</c>, the one SQL statement an agent turn may run, behind an in-process LRU keyed by the
/// file's SHA-256 (<c>Agent:SkillFileCacheBytes</c>, 32 MB). Versions are immutable, so a cached file never goes stale.
/// </summary>
public interface ISkillFileReader
{
    /// <summary>The file's text, or null when the version has no such file.</summary>
    Task<string?> ReadAsync(Guid skillVersionId, SkillFileEntry file, CancellationToken ct);
}

/// <inheritdoc cref="ISkillFileReader"/>
public sealed class SkillFileReader(NpgsqlDataSource dataSource) : ISkillFileReader
{
    /// <summary><c>Agent:SkillFileCacheBytes</c>' default (tools design §3.3).</summary>
    public const long DefaultCacheBytes = 32L * 1024 * 1024;

    private readonly SkillFileCache _cache = new(DefaultCacheBytes);

    public async Task<string?> ReadAsync(Guid skillVersionId, SkillFileEntry file, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_cache.TryGet(file.Sha256, out var cached))
        {
            return cached;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT "Content" FROM config."SkillVersionFiles" WHERE "SkillVersionId" = $1 AND "Path" = $2
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = skillVersionId });
        command.Parameters.Add(new NpgsqlParameter { Value = file.Path });
        if (await command.ExecuteScalarAsync(ct) is not string content)
        {
            return null;
        }

        _cache.Add(file.Sha256, content);
        return content;
    }
}

/// <summary>A least-recently-used cache of skill files by hash, bounded by the UTF-16 bytes of the texts it holds.</summary>
public sealed class SkillFileCache(long capacityBytes)
{
    private readonly Lock _lock = new();
    private readonly LinkedList<(string Key, string Text)> _order = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, string Text)>> _entries = new(StringComparer.Ordinal);
    private long _bytes;

    /// <summary>The bytes the cached texts take.</summary>
    public long Bytes
    {
        get
        {
            lock (_lock)
            {
                return _bytes;
            }
        }
    }

    public bool TryGet(string key, out string text)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                text = node.Value.Text;
                return true;
            }
        }

        text = "";
        return false;
    }

    /// <summary>Adds a text, evicting the least recently used until it fits; a text larger than the whole cache is not kept.</summary>
    public void Add(string key, string text)
    {
        var size = (long)text.Length * sizeof(char);
        if (size > capacityBytes)
        {
            return;
        }

        lock (_lock)
        {
            if (_entries.ContainsKey(key))
            {
                return;
            }

            while (_bytes + size > capacityBytes && _order.Last is { } last)
            {
                _order.RemoveLast();
                _entries.Remove(last.Value.Key);
                _bytes -= (long)last.Value.Text.Length * sizeof(char);
            }

            _entries[key] = _order.AddFirst((key, text));
            _bytes += size;
        }
    }
}
