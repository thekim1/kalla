using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Pipelines.Crawl;
using Kalla.Worker.Connectors.Egress;

namespace Kalla.Worker.Connectors.Hosts;

/// <summary>
/// Reads the <c>config."Settings"."Crawl"</c> <c>jsonb</c> group (data-model §2.1; connectors design §5.2, §6.3, §7): the
/// members the fetch path uses are <c>allowedPorts</c> (int[]), <c>blockedHosts</c> (string[]), <c>municipalHosts</c>
/// (string[]) and <c>hostOverrides</c> (the politeness profile by host, <see cref="HostPoliteness"/>, §6.6), and
/// <c>incompleteRunsAlert</c> (int, the alert of §5.4) and <c>freshnessHours</c> (int, the freshness window of §6.2). Other members belong to other readers and are ignored; absent
/// members keep the defaults. The profiles are clamped to the deployment's ceilings when they are resolved. The admin's save
/// refuses what this reader cannot read (<see cref="CrawlSettingsRules"/>, #1493; it is stricter than the reader, which also takes
/// a number written as a string); when a row written outside the admin fails the read, that rule names the member
/// (<see cref="CrawlSettingsShapeException"/>).
/// </summary>
internal static class PlatformCrawlSettings
{
    public static (EgressPolicy Egress, CrawlPolicy Crawl) Parse(string? json, PolitenessCeilings? ceilings = null)
    {
        ceilings ??= PolitenessCeilings.Default;
        if (string.IsNullOrWhiteSpace(json))
        {
            return (EgressPolicy.Default, CrawlPolicy.Default with { Ceilings = ceilings });
        }

        CrawlGroup group;
        try
        {
            group = JsonSerializer.Deserialize<CrawlGroup>(json, JsonSerializerOptions.Web) ?? new CrawlGroup();
        }
        catch (JsonException e) when (JsonNode.Parse(json) is JsonObject section && CrawlSettingsRules.Check(section) is { } problem)
        {
            // The save's rule names the member the typed read failed on (a row written outside the admin).
            throw new CrawlSettingsShapeException(problem, e);
        }
        var egress = new EgressPolicy(
            new HashSet<int>(group.AllowedPorts ?? []),
            new HashSet<string>(group.BlockedHosts ?? [], StringComparer.OrdinalIgnoreCase));
        var overrides = new Dictionary<string, HostPoliteness>(StringComparer.OrdinalIgnoreCase);
        foreach (var (host, value) in group.HostOverrides ?? [])
        {
            overrides[host] = value;
        }

        var crawl = new CrawlPolicy(group.MunicipalHosts ?? [], overrides) { Ceilings = ceilings };
        crawl = group.IncompleteRunsAlert is int alert and > 0 ? crawl with { IncompleteRunsAlert = alert } : crawl;
        return (egress, group.FreshnessHours is int hours and >= 0 ? crawl with { FreshnessHours = hours } : crawl);
    }

    private sealed record CrawlGroup
    {
        public int[]? AllowedPorts { get; init; }

        public string[]? BlockedHosts { get; init; }

        public string[]? MunicipalHosts { get; init; }

        public Dictionary<string, HostPoliteness>? HostOverrides { get; init; }

        public int? IncompleteRunsAlert { get; init; }

        public int? FreshnessHours { get; init; }
    }
}

/// <summary><c>Settings.Crawl</c> has a member of the wrong shape (<see cref="CrawlSettingsRules"/>): the member and what is wrong.</summary>
internal sealed class CrawlSettingsShapeException(CrawlSettingsProblem problem, Exception inner)
    : JsonException($"Settings.Crawl.{problem.Field} {problem.Problem}", inner)
{
    public CrawlSettingsProblem Problem { get; } = problem;
}
