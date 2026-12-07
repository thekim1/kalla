using Kalla.Domain.Admin;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Assistants;

/// <summary>A broken rule: its code and template parameters, and the objects it names.</summary>
public sealed record RuleProblem(AdminErrorCode Code, IReadOnlyDictionary<string, string>? Params, IReadOnlyList<string> Affected);

/// <summary>Rule problems as a refusal.</summary>
public static class RuleProblems
{
    /// <summary>The first problem as the refusal (its code and params), with every problem in <c>problems</c>.</summary>
    internal static void Refuse(IReadOnlyList<RuleProblem> problems)
    {
        if (problems.Count == 0)
        {
            return;
        }

        var first = problems[0];
        throw AdminFaults.Of(first.Code, first.Params, new Dictionary<string, object?> { ["problems"] = problems.Select(p => new { code = p.Code.Code, p.Params, p.Affected }).ToList(), ["affected"] = first.Affected });
    }
}
