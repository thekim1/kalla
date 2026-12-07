using System.Globalization;
using Microsoft.Extensions.Configuration;
using Kalla.AdminApi.Home;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Home's backup items (admin design §5.5.1; #1134) from <c>backup.prom</c>, by <c>deploy/doctor.sh</c>'s rules: a status
/// that can't be read or is ten minutes old is the item by itself; else no stanza, the WAL archive behind (5 minutes, or
/// more than 2 segments waiting), and no full backup or none in 26 hours. The endpoint's part (platform admins only, none
/// without the overlay's key) is in <see cref="AttentionListTests"/>.
/// </summary>
public sealed class BackupStatusTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A status as backup-postgres.sh writes it, read <paramref name="readAgo"/> before <paramref name="now"/>.</summary>
    internal static string Prom(TimeSpan readAgo, long repoStatus = 0, long walAge = 0, long? ready = 0, long fullAgo = 3600, long age = 3600,
        DateTimeOffset? now = null)
    {
        var at = ((now ?? Now) - readAgo).ToUnixTimeSeconds();
        static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
        return $$"""
            # HELP rag_backup_age_seconds Seconds since the end of the newest pgBackRest backup of any type.
            # TYPE rag_backup_age_seconds gauge
            rag_backup_age_seconds {{I(age)}}
            rag_backup_last_timestamp_seconds{type="full"} {{I(fullAgo < 0 ? 0 : at - fullAgo)}}
            rag_backup_last_timestamp_seconds{type="diff"} 0
            rag_backup_last_timestamp_seconds{type="incr"} 0
            rag_backup_repo_status {{I(repoStatus)}}
            rag_backup_wal_archive_age_seconds {{I(walAge)}}
            {{(ready is null ? "" : "rag_backup_wal_ready_segments " + I(ready.Value))}}
            rag_backup_last_run_success{type="diff"} 1
            rag_backup_status_timestamp_seconds {{I(at)}}

            """;
    }

    private static string[] Kinds(string? prom) => [.. BackupStatus.Items(prom, Now).Select(i => i.Kind)];

    [Fact]
    public void A_fresh_good_status_raises_nothing()
    {
        Kinds(Prom(TimeSpan.FromMinutes(2))).ShouldBeEmpty();
        // An older script's file without the ready count, and a WAL age the server doesn't know (-1), are not items.
        Kinds(Prom(TimeSpan.FromMinutes(2), walAge: -1, ready: null)).ShouldBeEmpty();
    }

    [Fact]
    public void A_status_that_cant_be_read_or_is_ten_minutes_old_is_the_item_by_itself()
    {
        var missing = BackupStatus.Items(null, Now).ShouldHaveSingleItem();
        missing.Kind.ShouldBe(AttentionKinds.BackupStatusStale);
        missing.ObjectType.ShouldBe(AttentionObjects.Backup);
        missing.Since.ShouldBeNull();
        missing.Details.ShouldBeEmpty();
        Kinds("# not a status\nsomething else 1\n").ShouldBe([AttentionKinds.BackupStatusStale]);

        // Trusted until ten minutes (a WAL age of 0 would read as behind by then: the doctor adds the file's age to it).
        Kinds(Prom(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59), walAge: -1)).ShouldBeEmpty();
        Kinds(Prom(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59))).ShouldBe([AttentionKinds.BackupWalBehind]);
        // Stale: its values are not trusted, so a bad stanza in it raises nothing more.
        var stale = BackupStatus.Items(Prom(TimeSpan.FromMinutes(10), repoStatus: 99), Now).ShouldHaveSingleItem();
        stale.Kind.ShouldBe(AttentionKinds.BackupStatusStale);
        stale.Since.ShouldBe(Now.AddMinutes(-10));
        stale.Details["statusAt"].ShouldBe("2026-11-29T11:50:00Z");
    }

    [Fact]
    public void A_stanza_that_cant_be_read_is_an_item_and_no_valid_backup_is_the_backup_item()
    {
        var item = BackupStatus.Items(Prom(TimeSpan.Zero, repoStatus: 99), Now).ShouldHaveSingleItem();
        item.Kind.ShouldBe(AttentionKinds.BackupStanza);
        item.Details["status"].ShouldBe("99");
        Kinds(Prom(TimeSpan.Zero, repoStatus: 1)).ShouldBe([AttentionKinds.BackupStanza]);
        // Status 2: the stanza is there without a valid backup, which the no-full-backup item says.
        Kinds(Prom(TimeSpan.Zero, repoStatus: 2, fullAgo: -1)).ShouldBe([AttentionKinds.BackupOld]);
        // No status line at all: unknown, as the doctor.
        BackupStatus.Items(Prom(TimeSpan.Zero).Replace("rag_backup_repo_status 0\n", "", StringComparison.Ordinal), Now).ShouldHaveSingleItem()
            .Details["status"].ShouldBe("unknown");
    }

    [Fact]
    public void The_wal_archive_is_behind_past_five_minutes_with_the_files_age_or_with_more_than_two_segments_waiting()
    {
        Kinds(Prom(TimeSpan.Zero, walAge: 300)).ShouldBeEmpty();
        var behind = BackupStatus.Items(Prom(TimeSpan.Zero, walAge: 301), Now).ShouldHaveSingleItem();
        behind.Kind.ShouldBe(AttentionKinds.BackupWalBehind);
        behind.Details["minutes"].ShouldBe("5");
        behind.Details.ContainsKey("readySegments").ShouldBeFalse();
        behind.Since.ShouldBe(Now.AddSeconds(-301));
        // The age written plus how old the file is (the doctor's wal + stale_by).
        Kinds(Prom(TimeSpan.FromMinutes(2), walAge: 200)).ShouldBe([AttentionKinds.BackupWalBehind]);

        Kinds(Prom(TimeSpan.Zero, ready: 2)).ShouldBeEmpty();
        var waiting = BackupStatus.Items(Prom(TimeSpan.Zero, ready: 3), Now).ShouldHaveSingleItem();
        waiting.Details["readySegments"].ShouldBe("3");
        waiting.Details.ContainsKey("minutes").ShouldBeFalse();
        waiting.Since.ShouldBeNull();
    }

    [Fact]
    public void No_full_backup_or_none_in_26_hours_is_an_item()
    {
        BackupStatus.Items(Prom(TimeSpan.Zero, fullAgo: -1), Now).ShouldHaveSingleItem().Details["noFull"].ShouldBe("true");
        // A full backup six days old with a newer differential is fine: the age is the newest backup's of any type.
        Kinds(Prom(TimeSpan.Zero, fullAgo: 6 * 86400, age: 26 * 3600)).ShouldBeEmpty();
        var old = BackupStatus.Items(Prom(TimeSpan.FromMinutes(1), fullAgo: 6 * 86400, age: 26 * 3600), Now).ShouldHaveSingleItem();
        old.Kind.ShouldBe(AttentionKinds.BackupOld);
        old.Since.ShouldBe(Now.AddSeconds(-((26 * 3600) + 60)));
        old.Details["newestAt"].ShouldBe("2026-11-28T09:59:00Z");
        old.Details["hours"].ShouldBe("26");
    }

    [Fact]
    public void Parse_takes_samples_with_their_labels_and_the_last_line_wins()
    {
        var metrics = BackupStatus.Parse("# HELP x y\nx 1\nx 2\ny{type=\"full\"} -3\nbad line\nz 1.5\n\r\n");
        metrics["x"].ShouldBe(2);
        metrics["y{type=\"full\"}"].ShouldBe(-3);
        metrics.ContainsKey("z").ShouldBeFalse();
    }

    [Fact]
    public async Task Without_the_key_nothing_is_read_and_a_missing_file_is_the_stale_item()
    {
        var ct = TestContext.Current.CancellationToken;
        (await BackupStatus.ItemsAsync(Configuration(null), Now, ct)).ShouldBeEmpty();
        (await BackupStatus.ItemsAsync(Configuration(" "), Now, ct)).ShouldBeEmpty();
        var missing = Path.Combine(Path.GetTempPath(), "kalla-no-such-dir-" + Guid.NewGuid().ToString("N"), "backup.prom");
        (await BackupStatus.ItemsAsync(Configuration(missing), Now, ct)).ShouldHaveSingleItem().Kind.ShouldBe(AttentionKinds.BackupStatusStale);

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, Prom(TimeSpan.Zero, repoStatus: 99), ct);
            (await BackupStatus.ItemsAsync(Configuration(file), Now, ct)).ShouldHaveSingleItem().Kind.ShouldBe(AttentionKinds.BackupStanza);
        }
        finally
        {
            File.Delete(file);
        }

        static IConfiguration Configuration(string? path) =>
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [BackupStatus.StatusFileKey] = path }).Build();
    }
}
