using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Engine;

/// <summary>
/// The run report's site-profile section and the re-learning it sets off (connectors design §5.6 <i>Re-learning</i>). When a
/// crawl's <c>sync</c> or <c>continue</c> run finishes, the HTML parses it made on each host with an applied profile at its
/// level (<c>ParseObservations</c> of the source's documents since the run started) are compared with the host's baseline:
/// the parses of the host at that level under the applied version (since it was applied, at most <see cref="BaselineDays"/>
/// days back) before the run. A <b>quality drop</b> is one of: the empty-root rate (pages whose profile root matched nothing)
/// rose by at least <see cref="EmptyRootRise"/>, the mean boilerplate share rose by at least <see cref="BoilerplateRise"/>, or
/// the median text yield (characters of main text per page) moved by at least <see cref="YieldMove"/> of the baseline's. Both
/// sides need <see cref="MinPages"/> pages. A host with a drop gets a <c>preview</c> <c>site-profile</c> re-learning (dedup
/// <see cref="JobDedupKeys.SiteProfileLearn"/>): at once when its <c>NextLearnAfter</c> has passed, else delayed until then
/// (at most weekly per host; the drop is remembered by the queued job, so later runs' parses, which join the baseline, cannot
/// talk it away). Each compared host is one entry of the report's <c>siteProfiles</c> array, with its numbers, the drop's
/// reasons and what was done (<c>relearn</c>: <c>enqueued</c>, <c>scheduled</c> with its earliest time in <c>relearnAfter</c>, or
/// <c>none</c>); the re-learning adds its <c>outcome</c> and <c>version</c>
/// when it finishes (<see cref="Commands.LearnedSiteProfiles"/>). The thresholds are tuned on the umea.se fixture corpus and a
/// redesign of it (to-verify #159).
/// </summary>
internal static class SiteProfileRelearnTriggers
{
    /// <summary>Pages each side of a comparison needs.</summary>
    public const int MinPages = 5;

    /// <summary>The empty-root rate rising by this much (absolute) is a drop.</summary>
    public const double EmptyRootRise = 0.25;

    /// <summary>The mean boilerplate share rising by this much (absolute) is a drop.</summary>
    public const double BoilerplateRise = 0.15;

    /// <summary>The median text yield moving by this share of the baseline's, either way, is a drop.</summary>
    public const double YieldMove = 0.5;

    /// <summary>How far back the baseline reaches at most.</summary>
    public const int BaselineDays = 90;

    public const string ReportSection = "siteProfiles";

    // The run's own HTML parses first (by ObservedAt, IX_ParseObservations_ObservedAt), grouped by host; the baseline only for
    // those hosts with an applied profile (IX_ParseObservations_Classification_Domain_ObservedAt). The writer's Domain is the
    // URL's IdnHost, the same key as SiteProfileHost.
    private const string QualitySql = $"""
        WITH r AS (SELECT "StartedAt" FROM content."Runs" WHERE "Id" = $1),
        cur AS (
            SELECT o."Domain" AS host, count(*) AS n, avg(coalesce((o."Metrics" ->> 'emptyRoot')::float8, 0)) AS empty_root,
                   avg(coalesce((o."Metrics" ->> 'boilerplateShare')::float8, 0)) AS boilerplate,
                   percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce((o."Metrics" ->> 'chars')::float8, 0)) AS chars
            FROM content."ParseObservations" o JOIN content."Documents" d ON d."Id" = o."DocumentId" CROSS JOIN r
            WHERE o."ObservedAt" >= r."StartedAt" AND o."Classification" = $3 AND d."SourceId" = $2
              AND o."DocumentType" IN ('{ProcessingMediaTypes.Html}', '{ProcessingMediaTypes.Xhtml}')
            GROUP BY o."Domain")
        SELECT p."Host", p."NextLearnAfter", cur.n, cur.empty_root, cur.boilerplate, cur.chars,
               base.n, base.empty_root, base.boilerplate, base.chars
        FROM cur
        JOIN content."SiteProfiles" p ON p."Classification" = $3 AND p."Host" = cur.host
        JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
        CROSS JOIN r
        CROSS JOIN LATERAL (
            SELECT count(*) AS n, avg(coalesce((o."Metrics" ->> 'emptyRoot')::float8, 0)) AS empty_root,
                   avg(coalesce((o."Metrics" ->> 'boilerplateShare')::float8, 0)) AS boilerplate,
                   percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce((o."Metrics" ->> 'chars')::float8, 0)) AS chars
            FROM content."ParseObservations" o
            WHERE o."Classification" = $3 AND o."Domain" = p."Host"
              AND o."ObservedAt" < r."StartedAt" AND o."ObservedAt" >= greatest(coalesce(v."AppliedAt", v."CreatedAt"), r."StartedAt" - make_interval(days => $4))
              AND o."DocumentType" IN ('{ProcessingMediaTypes.Html}', '{ProcessingMediaTypes.Xhtml}')) base
        ORDER BY p."Host"
        """;

    private const string SettingsSql = """SELECT "Settings"::text FROM config."Sources" WHERE "Id" = $1""";

    private const string ReportSql = """
        UPDATE content."Runs" SET "Report" = coalesce("Report", '{}'::jsonb) || jsonb_build_object('siteProfiles', $2::jsonb) WHERE "Id" = $1
        """;

    // The entries whose re-learning has finished: a run that is finished again (its deletions confirmed) keeps them.
    private const string FinishedSql = """
        SELECT e ->> 'host', e::text FROM content."Runs" r, jsonb_path_query(r."Report", '$.siteProfiles[*] ? (exists (@.outcome))') AS e WHERE r."Id" = $1
        """;

    /// <summary>One host's comparison.</summary>
    internal sealed record HostQuality(string Host, DateTimeOffset? NextLearnAfter, Side Run, Side Baseline)
    {
        /// <summary>The reasons this is a drop; empty when it is none (or either side has too few pages).</summary>
        public IReadOnlyList<string> Drop()
        {
            if (Run.Pages < MinPages || Baseline.Pages < MinPages)
            {
                return [];
            }

            var reasons = new List<string>();
            if (Run.EmptyRoot - Baseline.EmptyRoot >= EmptyRootRise)
            {
                reasons.Add("emptyRoot");
            }

            if (Run.Boilerplate - Baseline.Boilerplate >= BoilerplateRise)
            {
                reasons.Add("boilerplateShare");
            }

            if (Math.Abs(Run.Chars - Baseline.Chars) >= YieldMove * Math.Max(1, Baseline.Chars))
            {
                reasons.Add("textYield");
            }

            return reasons;
        }
    }

    /// <summary>The parses of one side: how many, the empty-root rate, the mean boilerplate share and the median characters.</summary>
    internal sealed record Side(long Pages, double EmptyRoot, double Boilerplate, double Chars);

    /// <summary>
    /// For a crawl source's finished <c>sync</c> or <c>continue</c> run: writes the report section (when a host was compared) in
    /// the run's finish transaction and returns the re-learnings to enqueue with it. A run is finished a second time when its
    /// waiting deletions are confirmed; a host whose re-learning has written its outcome by then keeps its entry and is not
    /// re-learned for the same run again.
    /// </summary>
    public static async Task<IReadOnlyList<JobRequest>> AfterRunAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid runId, Guid sourceId,
        string classification, Guid? departmentId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var hosts = new List<HostQuality>();
        await using (var command = new NpgsqlCommand(QualitySql, connection, transaction)
        {
            Parameters = { Db.P(runId), Db.P(sourceId), Db.P(classification), Db.P(BaselineDays) },
        })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                hosts.Add(new HostQuality(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1), SideOf(reader, 2), SideOf(reader, 6)));
            }
        }

        if (hosts.Count == 0)
        {
            return [];
        }

        var finished = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(FinishedSql, connection, transaction) { Parameters = { Db.P(runId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                finished[reader.GetString(0)] = reader.GetString(1);
            }
        }

        CrawlSettings? settings = null;
        var jobs = new List<JobRequest>();
        var section = new JsonArray();
        foreach (var host in hosts)
        {
            if (finished.TryGetValue(host.Host, out var entry))
            {
                section.Add(JsonNode.Parse(entry));
                continue;
            }

            var drop = host.Drop();
            var wait = host.NextLearnAfter is { } next && next > now ? next - now : TimeSpan.Zero;
            var relearn = drop.Count == 0 ? "none" : wait == TimeSpan.Zero ? "enqueued" : "scheduled";
            if (drop.Count > 0)
            {
                settings ??= await SettingsAsync(connection, transaction, sourceId, cancellationToken);
                var url = settings?.StartUrls.FirstOrDefault(u => SiteProfileHost.Of(u) == host.Host) ?? $"https://{host.Host}/";
                jobs.Add(new JobRequest(JobClasses.Preview, departmentId, classification, ContractJson.Serialize(new SiteProfileLearnPayload
                {
                    Url = url,
                    Sitemaps = [.. (settings?.Sitemaps ?? []).Where(m => SiteProfileHost.Of(m) == host.Host).Take(20)],
                    SourceId = sourceId,
                    RunId = runId,
                    Relearn = true,
                }))
                {
                    DedupKey = JobDedupKeys.SiteProfileLearn(classification, host.Host),
                    Delay = wait,
                });
            }

            var compared = new JsonObject
            {
                ["host"] = host.Host,
                ["pages"] = host.Run.Pages,
                ["baselinePages"] = host.Baseline.Pages,
                ["emptyRootRate"] = Pair(host.Baseline.EmptyRoot, host.Run.EmptyRoot),
                ["boilerplateShare"] = Pair(host.Baseline.Boilerplate, host.Run.Boilerplate),
                ["textYield"] = Pair(host.Baseline.Chars, host.Run.Chars),
                ["drop"] = new JsonArray([.. drop.Select(r => (JsonNode)r)]),
                ["relearn"] = relearn,
            };
            if (relearn == "scheduled")
            {
                compared["relearnAfter"] = host.NextLearnAfter!.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }

            section.Add(compared);
        }

        await using (var report = new NpgsqlCommand(ReportSql, connection, transaction) { Parameters = { Db.P(runId), Db.P(section.ToJsonString()) } })
        {
            await report.ExecuteNonQueryAsync(cancellationToken);
        }

        return jobs;
    }

    private static Side SideOf(NpgsqlDataReader reader, int first) =>
        new(reader.GetInt64(first), Number(reader, first + 1), Number(reader, first + 2), Number(reader, first + 3));

    private static double Number(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? 0 : Math.Round(reader.GetDouble(ordinal), 4);

    private static JsonObject Pair(double before, double after) => new() { ["baseline"] = before, ["run"] = after };

    private static async Task<CrawlSettings?> SettingsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid sourceId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(SettingsSql, connection, transaction) { Parameters = { Db.P(sourceId) } };
        if (await command.ExecuteScalarAsync(cancellationToken) is not string json)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return ContractJson.Deserialize<CrawlSettings>(document.RootElement);
    }
}
