using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Pipelines.Crawl;
using Kalla.Worker.Connectors.Hosts;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The admin's save and the worker's reader of <c>Settings.Crawl</c> (<see cref="CrawlSettingsRules"/>; #1493): every shape the
/// rule accepts, the reader reads, so a saved value can never make the worker stop reading the section; a shape the reader
/// cannot read, the rule refuses, and the reader's failure names the member by it; and what the rule refuses but the reader
/// can read (a number in a string, a member in another case) the reader still reads, as before.
/// </summary>
public sealed class CrawlSettingsShapeTests
{
    public static TheoryData<string> Accepted =>
    [
        "{}",
        """{ "freshnessHours": 0, "incompleteRunsAlert": 0 }""",
        """{ "freshnessHours": 2147483647, "incompleteRunsAlert": -1 }""",
        """{ "freshnessHours": null, "incompleteRunsAlert": null, "allowedPorts": null, "blockedHosts": null, "municipalHosts": null, "hostOverrides": null }""",
        """{ "allowedPorts": [], "blockedHosts": [], "municipalHosts": [] }""",
        """{ "allowedPorts": [1, 8443, 65535], "blockedHosts": ["evil.example"], "municipalHosts": ["*.umea.se", ""] }""",
        """{ "hostOverrides": {} }""",
        """{ "maxPages": "another reader's", "freshness": "a typo is another reader's member" }""",
    ];

    /// <summary>Shapes the typed read fails on: the rule refuses each, and names the member the read failed on.</summary>
    public static TheoryData<string, string> Unreadable =>
    new()
    {
        { """{ "freshnessHours": 1.5 }""", "freshnessHours" },
        { """{ "freshnessHours": 12.0 }""", "freshnessHours" },
        { """{ "freshnessHours": 2147483648 }""", "freshnessHours" },
        { """{ "incompleteRunsAlert": [3] }""", "incompleteRunsAlert" },
        { """{ "allowedPorts": 443 }""", "allowedPorts" },
        { """{ "allowedPorts": [443, 1.5] }""", "allowedPorts[1]" },
        { """{ "allowedPorts": [null] }""", "allowedPorts[0]" },
        { """{ "blockedHosts": { "evil.example": true } }""", "blockedHosts" },
        { """{ "blockedHosts": [1] }""", "blockedHosts[0]" },
        { """{ "HostOverrides": { "www.example.org": "x" } }""", "HostOverrides" },
    };

    /// <summary>Shapes the rule refuses on save that the reader reads all the same (as before #1493).</summary>
    public static TheoryData<string, string> RefusedButReadable =>
    new()
    {
        { """{ "freshnessHours": "12" }""", "freshnessHours" },
        { """{ "freshnessHours": -1 }""", "freshnessHours" },
        { """{ "allowedPorts": ["443"] }""", "allowedPorts[0]" },
        { """{ "allowedPorts": [0] }""", "allowedPorts[0]" },
        { """{ "allowedPorts": [65536] }""", "allowedPorts[0]" },
        { """{ "municipalHosts": ["umea.se", null] }""", "municipalHosts[1]" },
        { """{ "FreshnessHours": 12 }""", "FreshnessHours" },
        { """{ "ALLOWEDPORTS": [443] }""", "ALLOWEDPORTS" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void A_shape_the_rule_accepts_is_read(string json)
    {
        CrawlSettingsRules.Check(JsonNode.Parse(json)!.AsObject()).ShouldBeNull();
        Should.NotThrow(() => PlatformCrawlSettings.Parse(json));
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void A_shape_the_reader_cannot_read_is_refused_by_the_rule_and_the_readers_failure_names_the_member(string json, string field)
    {
        CrawlSettingsRules.Check(JsonNode.Parse(json)!.AsObject())!.Field.ShouldBe(field);
        var refused = Should.Throw<CrawlSettingsShapeException>(() => PlatformCrawlSettings.Parse(json));
        refused.Problem.Field.ShouldBe(field);
        refused.ShouldBeAssignableTo<JsonException>();
    }

    [Theory]
    [MemberData(nameof(RefusedButReadable))]
    public void A_shape_the_rule_refuses_but_the_reader_can_read_is_still_read(string json, string field)
    {
        CrawlSettingsRules.Check(JsonNode.Parse(json)!.AsObject())!.Field.ShouldBe(field);
        Should.NotThrow(() => PlatformCrawlSettings.Parse(json));
    }
}
