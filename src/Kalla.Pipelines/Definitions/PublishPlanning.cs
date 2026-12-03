using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Domain.Json;

namespace Kalla.Pipelines.Definitions;

/// <summary>
/// The re-processing plan by effect tags (engine design §12.2, P2): for a document on a route, the first stage whose key
/// a change of pipeline version changes. That is the earliest <c>stage</c> tag (§3.2) among the parameters whose resolved
/// values differ between the two versions and that apply to the route, and the earliest stage whose code version differs
/// between the two template versions; none means the document's live set is only re-keyed. A <c>reprocess</c> run starts
/// from stored content, so <c>fetch</c> and <c>scan</c> (which no stage key reads, §3.3) never count. A new site-profile
/// version uses the same plan with <c>parse</c> for the host's HTML documents (<see cref="SiteProfileStage"/>).
/// </summary>
public static class PublishPlanning
{
    /// <summary>The stages a <c>reprocess</c> run can start from: the keyed stages, <c>detect</c> on (engine design §3.3).</summary>
    public static IReadOnlyList<string> KeyedStages { get; } = [.. StageNames.Order.SkipWhile(s => s != StageNames.Detect)];

    /// <summary>
    /// The first affected stage of a document on <paramref name="route"/> (<see cref="ParseRoutes"/>; null for a document
    /// with no parse route, which only route-free parameters touch) when <paramref name="candidate"/> replaces
    /// <paramref name="published"/>; null when only a re-key is needed.
    /// </summary>
    public static string? FirstAffectedStage(ResolvedPipeline published, ResolvedPipeline candidate, string? route)
    {
        ArgumentNullException.ThrowIfNull(published);
        ArgumentNullException.ThrowIfNull(candidate);
        return Earliest(AffectedStages(published, candidate, route));
    }

    /// <summary>The first affected stage of a document on <paramref name="route"/> for a new site-profile version (engine design §12.2): <c>parse</c> for HTML.</summary>
    public static string? SiteProfileStage(string? route) =>
        string.Equals(route, ParseRoutes.Html, StringComparison.Ordinal) ? StageNames.Parse : null;

    /// <summary>The earliest of <paramref name="stages"/> in the fixed stage order; null when none is a keyed stage.</summary>
    public static string? Earliest(IEnumerable<string> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        var set = stages.ToHashSet(StringComparer.Ordinal);
        return KeyedStages.FirstOrDefault(set.Contains);
    }

    private static IEnumerable<string> AffectedStages(ResolvedPipeline published, ResolvedPipeline candidate, string? route)
    {
        var (from, to) = (published.Template.Template, candidate.Template.Template);
        foreach (var stage in from.Stages.Keys.Union(to.Stages.Keys, StringComparer.Ordinal))
        {
            if (!from.Stages.TryGetValue(stage, out var before) || !to.Stages.TryGetValue(stage, out var after) || before != after)
            {
                yield return stage;
            }
        }

        foreach (var name in from.Parameters.Keys.Union(to.Parameters.Keys, StringComparer.Ordinal))
        {
            // A parameter on one side only (another template) is a difference; its tag is the candidate's, else the published one's.
            var parameter = to.Parameters.GetValueOrDefault(name) ?? from.Parameters[name];
            if (Applies(from.Parameters.GetValueOrDefault(name), route) || Applies(to.Parameters.GetValueOrDefault(name), route))
            {
                if (!SameValue(published.Params[name], candidate.Params[name]))
                {
                    yield return parameter.Stage;
                    if (from.Parameters.GetValueOrDefault(name) is { } old && old.Stage != parameter.Stage)
                    {
                        yield return old.Stage;
                    }
                }
            }
        }
    }

    // A parameter narrowed by appliesTo touches only those routes (§3.3: it is in the settings hash of those routes only).
    private static bool Applies(TemplateParameter? parameter, string? route) =>
        parameter is not null && (parameter.AppliesTo is not { } routes || (route is not null && routes.Contains(route, StringComparer.Ordinal)));

    // Compared as the stage keys hash them: RFC 8785 canonical JSON, so member order and number spelling do not count.
    private static bool SameValue(JsonNode? a, JsonNode? b) =>
        (a is null && b is null) ||
        (a is not null && b is not null && CanonicalJson.Serialize(JsonSerializer.SerializeToElement(a)).AsSpan()
            .SequenceEqual(CanonicalJson.Serialize(JsonSerializer.SerializeToElement(b))));
}
