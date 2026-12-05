using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Kalla.Infrastructure.Security;
using Kalla.TestKit;

namespace Kalla.IntegrationTests;

/// <summary>
/// <c>docs/security-events.md</c> lists every security event the code emits, with its id, name and level, so the SIEM
/// team's reference cannot fall behind the code (identity design §10).
/// </summary>
public sealed partial class SecurityEventsDocTests
{
    private static readonly string Doc = File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine("docs", "security-events.md")));

    /// <summary>
    /// Every <c>[LoggerMessage]</c> with a security event's id (5000–6999) in the Kalla assemblies next to the tests, not only
    /// <see cref="SecurityEvents"/>'s: 5103 is in the worker's processing, and a class of any library may add one.
    /// </summary>
    private static IEnumerable<LoggerMessageAttribute> Emitted() =>
        // The assemblies the test host lists (its deps.json), not every file in the folder: a dll left over from an earlier
        // build is no reference of this project.
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("Kalla.", StringComparison.Ordinal) && path.EndsWith(".dll", StringComparison.Ordinal))
            .Select(path => Assembly.Load(AssemblyName.GetAssemblyName(path)))
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Select(m => m.GetCustomAttribute<LoggerMessageAttribute>()).OfType<LoggerMessageAttribute>()
            .Where(a => a.EventId is >= 5000 and <= 6999).OrderBy(a => a.EventId);

    public static TheoryData<int, string, string> Events()
    {
        var data = new TheoryData<int, string, string>();
        foreach (var attribute in Emitted())
        {
            data.Add(attribute.EventId, attribute.EventName!, attribute.Level.ToString());
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Events))]
    public void Every_event_is_in_the_table_with_its_name_and_level(int id, string name, string level)
    {
        var row = Row().Matches(Doc).FirstOrDefault(m => m.Groups["id"].Value == id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        row.ShouldNotBeNull($"{id} {name} is missing from docs/security-events.md");
        row.Groups["name"].Value.ShouldBe(name);
        row.Groups["level"].Value.ShouldBe(level);
        row.Groups["status"].Value.Trim().ShouldBe("emitted", $"{id} is defined in code, so its row says emitted");
    }

    [Fact]
    public void Every_event_id_is_defined_once()
    {
        Emitted().GroupBy(a => a.EventId).Where(g => g.Count() > 1).Select(g => g.Key).ShouldBeEmpty();
    }

    [Fact]
    public void Every_event_uses_the_security_category_and_a_rag_name()
    {
        foreach (var attribute in Emitted())
        {
            attribute.EventName.ShouldStartWith("rag.");
        }

        SecurityEvents.Category.ShouldBe("Kalla.Security");
        Doc.ShouldContain("**`Kalla.Security`**");
    }

    // | 6001 | `rag.admin.change` | Information | … | emitted |
    [GeneratedRegex(@"^\| (?<id>\d{4}) \| `(?<name>[a-z._]+)` \| (?<level>\w+) \|.*\| (?<status>[^|]+) \|$", RegexOptions.Multiline)]
    private static partial Regex Row();
}
