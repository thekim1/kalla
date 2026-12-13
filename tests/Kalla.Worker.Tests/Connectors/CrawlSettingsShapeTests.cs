using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Pipelines.Crawl;
using Kalla.Worker.Connectors.Hosts;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The worker's reader of <c>Settings.Crawl</c> and the admin's save apply one rule (<see cref="CrawlSettingsRules"/>;
/// #1493): every shape the rule accepts, the reader reads, and every shape it refuses, the reader refuses with the member
/// named, so a saved value can never make the worker stop reading the section.
/// </summary>
public sealed class CrawlSettingsShapeTests
{
    public static TheoryData<string> Accepted =>
    [
        "{}",
        """{ "freshnessHours": 0, "incompleteRunsAlert": 0 }""",
        """{ "freshnessHours": 2147483647, "incompleteRunsAlert": 5 }""",
        """{ "freshnessHours": null, "incompleteRunsAlert": null, "allowedPorts": null, "blockedHosts": null, "municipalHosts": null, "hostOverrides": null }""",
        """{ "allowedPorts": [], "blockedHosts": [], "municipalHosts": [] }""",
        """{ "allowedPorts": [1, 8443, 65535], "blockedHosts": ["evil.example"], "municipalHosts": ["*.umea.se", ""] }""",
        """{ "hostOverrides": {} }""",
        """{ "maxPages": "another reader's", "freshness": "a typo is another reader's member" }""",
    ];

    public static TheoryData<string, string> Refused =>
    new()
    {
        { """{ "freshnessHours": 1.5 }""", "freshnessHours" },
        { """{ "freshnessHours": 12.0 }""", "freshnessHours" },
        { """{ "freshnessHours": "12" }""", "freshnessHours" },
        { """{ "freshnessHours": -1 }""", "freshnessHours" },
        { """{ "freshnessHours": 2147483648 }""", "freshnessHours" },
        { """{ "incompleteRunsAlert": [3] }""", "incompleteRunsAlert" },
        { """{ "allowedPorts": 443 }""", "allowedPorts" },
        { """{ "allowedPorts": [443, 1.5] }""", "allowedPorts[1]" },
        { """{ "allowedPorts": [0] }""", "allowedPorts[0]" },
        { """{ "allowedPorts": [65536] }""", "allowedPorts[0]" },
        { """{ "allowedPorts": [null] }""", "allowedPorts[0]" },
        { """{ "blockedHosts": { "evil.example": true } }""", "blockedHosts" },
        { """{ "blockedHosts": [1] }""", "blockedHosts[0]" },
        { """{ "municipalHosts": ["umea.se", null] }""", "municipalHosts[1]" },
        { """{ "FreshnessHours": 12 }""", "FreshnessHours" },
        { """{ "ALLOWEDPORTS": [443] }""", "ALLOWEDPORTS" },
        { """{ "HostOverrides": { "WWW.example.org": "x" } }""", "HostOverrides" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void A_shape_the_rule_accepts_is_read(string json)
    {
        CrawlSettingsRules.Check(JsonNode.Parse(json)!.AsObject()).ShouldBeNull();
        Should.NotThrow(() => PlatformCrawlSettings.Parse(json));
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_shape_the_rule_refuses_is_refused_by_the_reader_with_the_member_named(string json, string field)
    {
        CrawlSettingsRules.Check(JsonNode.Parse(json)!.AsObject())!.Field.ShouldBe(field);
        var refused = Should.Throw<CrawlSettingsShapeException>(() => PlatformCrawlSettings.Parse(json));
        refused.Problem.Field.ShouldBe(field);
        refused.ShouldBeAssignableTo<JsonException>();
    }
}
