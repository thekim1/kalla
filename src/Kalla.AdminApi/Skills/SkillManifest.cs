using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Tools;
using Kalla.Pipelines.Json;
using Kalla.ServiceDefaults;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Skills;

/// <summary>
/// A skill's <c>kalla.json</c> (tools design §3.2) and its checks: the manifest the platform writes from the skill, the schema
/// check of the editor's manifest (<c>contracts/skill/v1/manifest.schema.json</c>), the level it names, and the
/// <c>skill_format</c> fault a format problem becomes.
/// </summary>
public static class SkillManifest
{
    /// <summary>The <c>kalla.json</c> <c>schema</c> value (tools design §3.2).</summary>
    public const string ManifestSchema = "kalla-skill/1";

    private static readonly Lazy<SchemaValidator> Manifests = new(() =>
    {
        using var stream = typeof(SkillManifest).Assembly.GetManifestResourceStream("Kalla.AdminApi.Contracts.skill.v1.manifest.schema.json")
            ?? throw new InvalidOperationException("The skill manifest schema is not embedded.");
        using var schema = JsonDocument.Parse(stream);
        return SchemaValidator.Compile(schema.RootElement.Clone());
    });

    /// <summary>
    /// <c>kalla.json</c> (tools design §3.2): the editor's manifest (its <c>language</c>; it was checked against the schema) with
    /// the members the platform owns written from the skill: <c>schema</c>, <c>classification</c>, <c>owner</c> (the department's
    /// code; none for a platform skill) and <c>tools</c> from the links. <c>version</c> is written at publish.
    /// </summary>
    public static JsonObject Build(JsonObject? given, string classification, string? department, IReadOnlyList<(Guid Id, string Server, string Tool)> tools)
    {
        var manifest = new JsonObject { ["schema"] = ManifestSchema, ["classification"] = classification };
        if (department is not null)
        {
            manifest["owner"] = new JsonObject { ["department"] = department };
        }

        if (given?["language"] is JsonValue language)
        {
            manifest["language"] = language.DeepClone();
        }

        manifest["tools"] = new JsonArray([.. tools.OrderBy(t => t.Server, StringComparer.Ordinal).ThenBy(t => t.Tool, StringComparer.Ordinal)
            .Select(t => (JsonNode?)new JsonObject { ["server"] = t.Server, ["tool"] = t.Tool })]);
        return manifest;
    }

    public static JsonObject Ordered(JsonObject manifest)
    {
        string[] order = ["schema", "version", "classification", "owner", "language", "tools"];
        var ordered = new JsonObject();
        foreach (var key in order.Where(manifest.ContainsKey))
        {
            ordered[key] = manifest[key]!.DeepClone();
        }

        return ordered;
    }

    /// <summary><c>evals/evals.json</c> as stored: the editor's file with <c>skill_name</c> the skill's name; none is an empty list.</summary>
    public static JsonObject TestQuestions(JsonObject? given, string slug)
    {
        var evals = given?.DeepClone().AsObject() ?? new JsonObject { ["evals"] = new JsonArray() };
        evals["skill_name"] = slug;
        return evals;
    }

    /// <summary>The manifest schema's violations as format problems on <c>manifest</c> (a <c>collections</c> member among them).</summary>
    public static IEnumerable<SkillFormatProblem> Problems(JsonObject? manifest)
    {
        if (manifest is null)
        {
            yield break;
        }

        using var document = JsonDocument.Parse(manifest.ToJsonString());
        foreach (var error in Manifests.Value.Validate(document.RootElement).Take(5))
        {
            var at = string.IsNullOrEmpty(error.InstanceLocation) ? "the manifest" : error.InstanceLocation;
            yield return new("manifest", $"kalla.json does not match {ManifestSchema} ({error.Keyword} at {at})");
        }
    }

    /// <summary>A 400 with every format problem as a field error with the code <c>skill_format</c> (admin design §4.2).</summary>
    public static ApiFaultException FormatFault(IReadOnlyList<SkillFormatProblem> problems)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var codes = new Dictionary<string, ErrorCodeEntry[]>(StringComparer.Ordinal);
        foreach (var group in problems.GroupBy(p => p.Field))
        {
            errors[group.Key] = [.. group.Select(p => $"The skill breaks a format rule: {p.Rule}.")];
            codes[group.Key] = [.. group.Select(p => new ErrorCodeEntry(AdminErrorCodes.SkillFormat.Code, new Dictionary<string, string> { ["rule"] = p.Rule }))];
        }

        return new ApiFaultException(400, ApiFaultException.ValidationTitle, new Dictionary<string, object?> { ["errors"] = errors, ["errorCodes"] = codes });
    }

    public static string? ClassificationOf(string manifest) =>
        JsonNode.Parse(manifest)?["classification"] is JsonValue v && v.TryGetValue<string>(out var level) && Classification.IsValid(level) ? level : null;
}
