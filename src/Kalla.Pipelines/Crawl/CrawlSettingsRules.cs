using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kalla.Pipelines.Crawl;

/// <param name="Field">The member, e.g. <c>freshnessHours</c> or <c>allowedPorts[2]</c>.</param>
/// <param name="Problem">What is wrong, in English.</param>
public sealed record CrawlSettingsProblem(string Field, string Problem);

/// <summary>
/// The shape of the members of <c>Settings.Crawl</c> the worker reads into a typed record (connectors design §5.4, §6.2,
/// §7; #1493): <c>allowedPorts</c> whole numbers 1–65535, <c>blockedHosts</c> and <c>municipalHosts</c> strings,
/// <c>freshnessHours</c> a whole number of 0 or more, <c>incompleteRunsAlert</c> a whole number, each written in exactly that
/// case (the worker reads names case-insensitively, so <c>FreshnessHours</c> would reach it unchecked). <c>hostOverrides</c>
/// is <see cref="HostPolitenessRules"/>'s. Null is the default; other members belong to other readers and are left alone.
/// The admin refuses a save that breaks it. It is stricter than the worker's reader (which also takes <c>"12"</c>, a
/// negative window or a member in another case), so every value the admin saves, the worker reads; when the worker's read
/// of a row written outside the admin fails, it names the member by this rule.
/// </summary>
public static class CrawlSettingsRules
{
    public const string AllowedPorts = "allowedPorts";
    public const string BlockedHosts = "blockedHosts";
    public const string MunicipalHosts = "municipalHosts";
    public const string IncompleteRunsAlert = "incompleteRunsAlert";
    public const string FreshnessHours = "freshnessHours";
    public const string HostOverrides = "hostOverrides";

    /// <summary>Every member the worker's reader binds, in the case it must be written.</summary>
    public static IReadOnlyList<string> Members { get; } = [AllowedPorts, BlockedHosts, MunicipalHosts, IncompleteRunsAlert, FreshnessHours, HostOverrides];

    /// <summary>The first problem of the section's typed members (<c>hostOverrides</c>' profiles excepted), or null.</summary>
    public static CrawlSettingsProblem? Check(JsonObject crawl)
    {
        ArgumentNullException.ThrowIfNull(crawl);
        foreach (var (name, value) in crawl)
        {
            var member = Members.FirstOrDefault(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));
            if (member is null || value is null)
            {
                continue;
            }

            if (member != name)
            {
                return new CrawlSettingsProblem(name, $"must be written {member}");
            }

            var problem = member switch
            {
                AllowedPorts => Array(member, value, item => WholeNumber(item) is >= 1 and <= 65535, "a whole number from 1 to 65535"),
                BlockedHosts or MunicipalHosts => Array(member, value, item => item.GetValueKind() == JsonValueKind.String, "a host name in quotes"),
                FreshnessHours => WholeNumber(value) is >= 0 ? null : new CrawlSettingsProblem(member, "must be a whole number of 0 or more"),
                // 0 or less is the default (admin design §5.5.1), so any whole number.
                IncompleteRunsAlert => WholeNumber(value) is not null ? null : new CrawlSettingsProblem(member, "must be a whole number"),
                _ => null,
            };
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static CrawlSettingsProblem? Array(string member, JsonNode value, Func<JsonNode, bool> valid, string expected)
    {
        if (value is not JsonArray items)
        {
            return new CrawlSettingsProblem(member, $"must be a list, each item {expected}");
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not { } item || !valid(item))
            {
                return new CrawlSettingsProblem($"{member}[{i}]", $"must be {expected}");
            }
        }

        return null;
    }

    /// <summary>The value as a 32-bit whole number, as the worker's reader takes it (not 1.5, 1.0, "12" or 3e9), or null.</summary>
    private static int? WholeNumber(JsonNode node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var whole) ? whole : null;
}
