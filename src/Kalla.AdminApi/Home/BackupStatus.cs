using System.Globalization;

namespace Kalla.AdminApi.Home;

/// <summary>
/// Home's backup items (admin design §5.5.1's table; user, 2026-11-26, #1134), for platform admins: read from the backup
/// status <c>deploy/doctor.sh</c> reads, <c>backup.prom</c>, which <c>deploy/backup-postgres.sh --status-only</c> writes every
/// two minutes (rag-backup-status.timer). <c>compose.backup.yaml</c> mounts its directory into kalla-admin read-only and sets
/// <see cref="StatusFileKey"/>; a deployment without that overlay takes no backups on purpose (the doctor's opt-out) and
/// raises none. The rules are the doctor's: a status older than <see cref="StaleAfter"/> is not trusted and is itself the
/// item; else no stanza, the WAL archive behind the 5-minute RPO or more than <see cref="ReadySegments"/> segments waiting,
/// and no full backup, or no backup within <see cref="MaxBackupAge"/>.
/// </summary>
public static class BackupStatus
{
    /// <summary>The path of <c>backup.prom</c> as kalla-admin sees it; unset or empty: the deployment takes no backups.</summary>
    public const string StatusFileKey = "Backup:StatusFile";

    /// <summary>The age at which the status is not trusted: the doctor's ten minutes (the timer writes it every two).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);

    /// <summary>The RPO the WAL archive is held to (repo-and-deployment §7.4 rule 5).</summary>
    public static readonly TimeSpan WalArchiveRpo = TimeSpan.FromMinutes(5);

    /// <summary>The segments that may wait to be archived before the archive counts as behind (the doctor's "more than 2").</summary>
    public const int ReadySegments = 2;

    /// <summary>The age of the newest backup that raises the item (the doctor's <c>--max-backup-age</c>, the §7.4 alert).</summary>
    public static readonly TimeSpan MaxBackupAge = TimeSpan.FromHours(26);

    /// <summary>pgBackRest's stanza status: ok, and a stanza without a valid backup (the no-full-backup item says that).</summary>
    private const long StanzaOk = 0, StanzaNoBackup = 2;

    /// <summary>The items for the configured status file, read now; none when the deployment takes no backups.</summary>
    public static async Task<IReadOnlyList<AttentionItem>> ItemsAsync(IConfiguration configuration, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var path = configuration[StatusFileKey];
        if (string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        string? text;
        try
        {
            text = await File.ReadAllTextAsync(path.Trim(), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            text = null;
        }

        return Items(text, now);
    }

    /// <summary>The items <paramref name="prom"/> (the file's text, null when it can't be read) raises at <paramref name="now"/>.</summary>
    public static IReadOnlyList<AttentionItem> Items(string? prom, DateTimeOffset now)
    {
        var metrics = Parse(prom);
        if (!metrics.TryGetValue("rag_backup_status_timestamp_seconds", out var readAtSeconds))
        {
            // No file, or none the status script wrote: the doctor's "the backup status could not be read".
            return [Item(AttentionKinds.BackupStatusStale, null, [])];
        }

        var readAt = DateTimeOffset.FromUnixTimeSeconds(readAtSeconds);
        var staleBy = Math.Max(0, (long)(now - readAt).TotalSeconds);
        if (now - readAt >= StaleAfter)
        {
            // A status the timer no longer refreshes is not trusted: its values are not read (a dead timer hid the VM's backlog).
            return [Item(AttentionKinds.BackupStatusStale, readAt, [("statusAt", Iso(readAt))])];
        }

        List<AttentionItem> items = [];
        var stanza = metrics.TryGetValue("rag_backup_repo_status", out var code) ? code : (long?)null;
        if (stanza is not (StanzaOk or StanzaNoBackup))
        {
            items.Add(Item(AttentionKinds.BackupStanza, null, [("status", stanza?.ToString(CultureInfo.InvariantCulture) ?? "unknown")]));
        }

        // As the doctor: an age is the one written plus how old the file is. A WAL age of -1: nothing archived yet, or a
        // standby (the doctor warns only). The ready count is absent from an older script's file.
        var walAge = metrics.TryGetValue("rag_backup_wal_archive_age_seconds", out var wal) && wal >= 0 ? wal + staleBy : -1;
        var ready = metrics.TryGetValue("rag_backup_wal_ready_segments", out var r) ? r : 0;
        var walBehind = walAge > WalArchiveRpo.TotalSeconds;
        if (walBehind || ready > ReadySegments)
        {
            items.Add(Item(AttentionKinds.BackupWalBehind, walBehind ? now.AddSeconds(-walAge) : null,
            [
                ("minutes", walBehind ? (walAge / 60).ToString(CultureInfo.InvariantCulture) : null),
                ("readySegments", ready > ReadySegments ? ready.ToString(CultureInfo.InvariantCulture) : null),
            ]));
        }

        var full = metrics.TryGetValue("rag_backup_last_timestamp_seconds{type=\"full\"}", out var f) ? f : 0;
        var age = (metrics.TryGetValue("rag_backup_age_seconds", out var a) ? a : 0) + staleBy;
        if (full <= 0)
        {
            items.Add(Item(AttentionKinds.BackupOld, null, [("noFull", "true")]));
        }
        else if (age > MaxBackupAge.TotalSeconds)
        {
            var newest = now.AddSeconds(-age);
            items.Add(Item(AttentionKinds.BackupOld, newest, [("newestAt", Iso(newest)), ("hours", ((int)MaxBackupAge.TotalHours).ToString(CultureInfo.InvariantCulture))]));
        }

        return items;
    }

    /// <summary>
    /// The backup's gauges (Decisions "Monitoring"; repo-and-deployment §9) from <paramref name="prom"/> at <paramref name="now"/>, by
    /// the same rules as <see cref="Items"/>: null when there is no status; a status <see cref="StaleAfter"/> old or older gives
    /// only its own age (its values are not trusted); else each age as written plus how old the status is, and no WAL age while
    /// the file says -1 (nothing archived yet, or a standby).
    /// </summary>
    public static BackupGauges? Gauges(string? prom, DateTimeOffset now)
    {
        var metrics = Parse(prom);
        if (!metrics.TryGetValue("rag_backup_status_timestamp_seconds", out var readAtSeconds))
        {
            return null;
        }

        var statusAge = Math.Max(0, (long)(now - DateTimeOffset.FromUnixTimeSeconds(readAtSeconds)).TotalSeconds);
        if (statusAge >= StaleAfter.TotalSeconds)
        {
            return new BackupGauges(statusAge, null, null);
        }

        long? age = metrics.TryGetValue("rag_backup_age_seconds", out var a) ? a + statusAge : null;
        long? wal = metrics.TryGetValue("rag_backup_wal_archive_age_seconds", out var w) && w >= 0 ? w + statusAge : null;
        return new BackupGauges(statusAge, age, wal);
    }

    /// <summary>The Prometheus text format's samples, by name with labels as written; a later line wins (the doctor's <c>tail -n 1</c>).</summary>
    public static Dictionary<string, long> Parse(string? prom)
    {
        Dictionary<string, long> metrics = new(StringComparer.Ordinal);
        foreach (var line in (prom ?? "").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            var space = trimmed.LastIndexOf(' ');
            if (space > 0 && long.TryParse(trimmed[(space + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            {
                metrics[trimmed[..space].TrimEnd()] = value;
            }
        }

        return metrics;
    }

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static AttentionItem Item(string kind, DateTimeOffset? since, (string Key, string? Value)[] details) =>
        new(kind, AttentionObjects.Backup, null, "ragdb", null, since,
            details.Where(d => d.Value is not null).ToDictionary(d => d.Key, d => d.Value!, StringComparer.Ordinal));
}

/// <summary>
/// The backup's gauges in seconds: <c>rag.backup.status_age</c> (how old <c>backup.prom</c> is), and while the status is trusted
/// <c>rag.backup.age</c> and <c>rag.backup.wal_archive_age</c> (null when not emitted).
/// </summary>
public sealed record BackupGauges(long StatusAge, long? Age, long? WalArchiveAge);
