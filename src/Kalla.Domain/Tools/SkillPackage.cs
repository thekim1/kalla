using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tools;

/// <summary>A file of a skill draft as an editor sends it: a relative path and its text.</summary>
public sealed record SkillFileInput(string Path, string Content);

/// <summary>
/// A skill package's fields as the format rules check them (tools design §3.1, §3.4): the name (= <c>Skills.Slug</c>), the
/// description, the body of <c>SKILL.md</c>, the files, the number of tool links and <c>evals/evals.json</c>.
/// </summary>
public sealed record SkillPackageInput(
    string Name, string Description, string Instructions, IReadOnlyList<SkillFileInput> Files, int ToolLinks, JsonNode? TestQuestions);

/// <summary>A broken format rule: the field it is about (camelCase, as the admin API's <c>errors</c>) and the rule in words.</summary>
public sealed record SkillFormatProblem(string Field, string Rule);

/// <summary>
/// The test questions of <c>evals/evals.json</c> (tools design §3.2) as the rules count them: how many, and how many are
/// negative (<c>kalla.expect_skill: false</c>).
/// </summary>
public sealed record SkillTestQuestionCount(int Total, int Negative);

/// <summary>
/// The format and limits of a skill package (tools design §3.1, §3.4), pure: the Agent Skills name and description rules made
/// ASCII-only, the body limit, the reserved tags (§3.8) that skill text must not carry, the files' paths, types and sizes
/// (<c>scripts/</c> refused), the test questions' shape and the link count. The admin API refuses a draft that breaks one.
/// </summary>
public static partial class SkillPackage
{
    public const int MaxName = Skill.MaxSlug;
    public const int MaxDescription = SkillVersion.MaxDescription;

    /// <summary>The catalogue is paid on every progressive agent call: the editor warns above this (§3.1).</summary>
    public const int DescriptionWarning = 300;

    public const int MaxBody = 20_000;

    /// <summary>The static budget (§3.9): the editor warns above this.</summary>
    public const int BodyWarning = 12_000;

    public const int MaxFiles = 20;
    public const int MaxFileCharacters = 32_000;
    public const int MaxTotalFileCharacters = 200_000;
    public const int MaxPath = SkillVersionFile.MaxPath;
    public const int MaxTestQuestions = 100;
    public const int MinTestQuestionsToPublish = 5;
    public const int MaxToolLinks = 15;
    public const int MaxPrompt = 4_000;

    /// <summary>The name rule in words, for the refusal.</summary>
    public const string NameRule = "the name must be 1–64 lowercase ASCII letters and digits in words joined by single hyphens";

    /// <summary>Characters per estimated token (chat design §6.3).</summary>
    public const int CharactersPerToken = CostEstimate.CharactersPerToken;

    /// <summary>The text types a file may have, by extension (§3.4).</summary>
    public static IReadOnlyDictionary<string, string> MediaTypes { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [".md"] = "text/markdown", [".txt"] = "text/plain", [".csv"] = "text/csv", [".json"] = "application/json",
    };

    /// <summary>The tool hub's skill and tool tags and chat §7.2's source tags (tools design §3.8), which skill text must not carry.</summary>
    public static IReadOnlyList<string> ReservedTags { get; } =
        ["skill_content", "skill_file", "skill_resources", "skill_tools", "available_skills", "tool_result", "source", "sources"];

    /// <summary>The Agent Skills name, ASCII only (§3.1): <c>^[a-z0-9]+(-[a-z0-9]+)*$</c>, 1–64 characters.</summary>
    public static bool IsValidName(string? name) => name is { Length: > 0 and <= MaxName } && NamePattern().IsMatch(name);

    /// <summary>The estimated tokens of a text, ⌈characters ÷ 3⌉ (chat design §6.3).</summary>
    public static int EstimateTokens(string? text) => ((text?.Length ?? 0) + CharactersPerToken - 1) / CharactersPerToken;

    /// <summary>The media type of a file path by its extension, or null when the type is not allowed.</summary>
    public static string? MediaTypeOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return MediaTypes.GetValueOrDefault(Path.GetExtension(path).ToLowerInvariant());
    }

    /// <summary>The reserved tag <paramref name="text"/> carries first (any case, spaces allowed), or null.</summary>
    public static string? ReservedTagIn(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = ReservedTag().Match(text);
        return match.Success ? match.Groups["tag"].Value.ToLowerInvariant() : null;
    }

    /// <summary>Every broken format rule of <paramref name="input"/>; empty when it passes.</summary>
    public static IReadOnlyList<SkillFormatProblem> Check(SkillPackageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<SkillFormatProblem>();
        if (!IsValidName(input.Name))
        {
            problems.Add(new("slug", NameRule));
        }

        if (string.IsNullOrWhiteSpace(input.Description))
        {
            problems.Add(new("description", "the description is required"));
        }
        else if (input.Description.Length > MaxDescription)
        {
            problems.Add(new("description", $"the description is longer than {MaxDescription} characters"));
        }

        if (input.Instructions.Length > MaxBody)
        {
            problems.Add(new("instructions", $"the instructions are longer than {MaxBody.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("sv-SE"))} characters"));
        }

        if (ReservedTagIn(input.Instructions) is { } tag)
        {
            problems.Add(new("instructions", $"the body contains the reserved tag <{tag}>"));
        }

        problems.AddRange(CheckFiles(input.Files));
        if (input.ToolLinks > MaxToolLinks)
        {
            problems.Add(new("toolIds", $"a skill links at most {MaxToolLinks} tools"));
        }

        problems.AddRange(CheckTestQuestions(input.TestQuestions).Problems);
        return problems;
    }

    /// <summary>The files' rules (§3.4): at most 20, paths, text types, sizes; <c>scripts/</c> refused (§3.1).</summary>
    public static IEnumerable<SkillFormatProblem> CheckFiles(IReadOnlyList<SkillFileInput> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count > MaxFiles)
        {
            yield return new("files", $"a skill has at most {MaxFiles} files");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var total = 0L;
        for (var i = 0; i < files.Count; i++)
        {
            var field = $"files[{i}]";
            var file = files[i];
            if (file is null)
            {
                yield return new(field, "the file is missing");
                continue;
            }

            if (PathProblem(file.Path) is { } path)
            {
                yield return new(field + ".path", path);
            }
            else if (!seen.Add(file.Path))
            {
                yield return new(field + ".path", "the path is given twice");
            }

            var content = file.Content ?? "";
            total += content.Length;
            if (content.Length > MaxFileCharacters)
            {
                yield return new(field + ".content", $"the file is longer than {MaxFileCharacters} characters");
            }

            if (!content.IsNormalized(NormalizationForm.FormC))
            {
                yield return new(field + ".content", "the file is not in Unicode normalisation form C");
            }

            if (content.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            {
                yield return new(field + ".content", "the file is not text: it contains a control character");
            }

            if (ReservedTagIn(content) is { } tag)
            {
                yield return new(field + ".content", $"the file contains the reserved tag <{tag}>");
            }
        }

        if (total > MaxTotalFileCharacters)
        {
            yield return new("files", $"the files are longer than {MaxTotalFileCharacters} characters together");
        }
    }

    /// <summary>
    /// The path rule (§3.4): relative, <c>[a-z0-9._/-]</c>, a file directly under <c>references/</c> or <c>assets/</c> (one
    /// level), no <c>..</c>, at most 200 characters, an allowed text extension; <c>scripts/</c> refused (§3.1). Null when it passes.
    /// </summary>
    public static string? PathProblem(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "the path is required";
        }

        if (path.Length > MaxPath)
        {
            return $"the path is longer than {MaxPath} characters";
        }

        if (path.Split('/').Any(s => s is ".." or "."))
        {
            return "the path must not contain '..' or '.' segments";
        }

        if (path.StartsWith("scripts/", StringComparison.Ordinal))
        {
            return "scripts are not allowed in a skill";
        }

        if (!PathPattern().IsMatch(path))
        {
            return "the path must be references/<file> or assets/<file> of lowercase letters, digits, '.', '_' and '-'";
        }

        return MediaTypeOf(path) is null ? $"only text files are allowed ({string.Join(", ", MediaTypes.Keys)})" : null;
    }

    /// <summary>
    /// The shape of <c>evals/evals.json</c> (§3.2; the Agent Skills eval file and the <c>kalla</c> fields): an object whose
    /// <c>evals</c> is an array of at most 100 objects, each with a unique integer <c>id</c> and a <c>prompt</c>; optional
    /// <c>expected_output</c> text, <c>assertions</c> texts, and <c>kalla</c> with <c>expect_skill</c> (boolean),
    /// <c>expected_tools</c> (<c>server/tool</c> texts) and <c>expected_documents</c> (objects). Null or absent counts as none.
    /// Other members are kept for other clients.
    /// </summary>
    public static (SkillTestQuestionCount Count, IReadOnlyList<SkillFormatProblem> Problems) CheckTestQuestions(JsonNode? evals)
    {
        const string Field = "testQuestions";
        var problems = new List<SkillFormatProblem>();
        if (evals is null)
        {
            return (new(0, 0), problems);
        }

        if (evals is not JsonObject root)
        {
            return (new(0, 0), [new(Field, "evals.json must be an object")]);
        }

        if (root["skill_name"] is { } name && !(name is JsonValue n && n.GetValueKind() == JsonValueKind.String))
        {
            problems.Add(new(Field + ".skill_name", "skill_name must be a text"));
        }

        if (root["evals"] is null)
        {
            return (new(0, 0), problems);
        }

        if (root["evals"] is not JsonArray items)
        {
            problems.Add(new(Field + ".evals", "evals must be an array"));
            return (new(0, 0), problems);
        }

        if (items.Count > MaxTestQuestions)
        {
            problems.Add(new(Field + ".evals", $"at most {MaxTestQuestions} test questions"));
        }

        var ids = new HashSet<long>();
        var negative = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var field = $"{Field}.evals[{i}]";
            if (items[i] is not JsonObject item)
            {
                problems.Add(new(field, "a test question must be an object"));
                continue;
            }

            if (item["id"] is not JsonValue id || id.GetValueKind() != JsonValueKind.Number || !long.TryParse(id.ToJsonString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) || !ids.Add(value))
            {
                problems.Add(new(field + ".id", "id must be a unique integer"));
            }

            if (!IsText(item["prompt"], MaxPrompt, required: true))
            {
                problems.Add(new(field + ".prompt", $"prompt must be a text of 1–{MaxPrompt} characters"));
            }

            if (item["expected_output"] is { } output && !IsText(output, MaxPrompt, required: false))
            {
                problems.Add(new(field + ".expected_output", "expected_output must be a text"));
            }

            if (item["assertions"] is { } assertions && !(assertions is JsonArray list && list.All(a => IsText(a, MaxPrompt, required: true))))
            {
                problems.Add(new(field + ".assertions", "assertions must be an array of texts"));
            }

            if (item["kalla"] is null)
            {
                continue;
            }

            if (item["kalla"] is not JsonObject kalla)
            {
                problems.Add(new(field + ".kalla", "kalla must be an object"));
                continue;
            }

            if (kalla["expect_skill"] is { } expect)
            {
                if (expect is JsonValue e && e.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
                {
                    negative += e.GetValueKind() == JsonValueKind.False ? 1 : 0;
                }
                else
                {
                    problems.Add(new(field + ".kalla.expect_skill", "expect_skill must be true or false"));
                }
            }

            if (kalla["expected_tools"] is { } tools &&
                !(tools is JsonArray toolList && toolList.All(t => t is JsonValue v && v.GetValueKind() == JsonValueKind.String && ToolReference().IsMatch(v.GetValue<string>()))))
            {
                problems.Add(new(field + ".kalla.expected_tools", "expected_tools must be an array of server/tool names"));
            }

            if (kalla["expected_documents"] is { } documents && !(documents is JsonArray documentList && documentList.All(d => d is JsonObject)))
            {
                problems.Add(new(field + ".kalla.expected_documents", "expected_documents must be an array of objects"));
            }
        }

        return (new(items.Count, negative), problems);

        static bool IsText(JsonNode? node, int max, bool required) =>
            node is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { } s && s.Length <= max && (!required || s.Trim().Length > 0);
    }

    /// <summary>
    /// The SHA-256 of a version's content (<c>SkillVersions.ContentHash</c>): the name, description, body, license, manifest,
    /// test questions, the files by path with their SHA-256 and the linked tool ids, each length-prefixed so no two different
    /// contents share an input.
    /// </summary>
    public static byte[] ContentHash(string name, string description, string instructions, string? license, string manifest, string testQuestions,
        IEnumerable<(string Path, byte[] Sha256)> files, IEnumerable<Guid> toolIds)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(toolIds);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string? text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        Add(name);
        Add(description);
        Add(instructions);
        Add(license);
        Add(manifest);
        Add(testQuestions);
        foreach (var (path, sha) in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            Add(path);
            Add(Convert.ToHexString(sha));
        }

        foreach (var tool in toolIds.Order())
        {
            Add(tool.ToString());
        }

        return hash.GetHashAndReset();
    }

    /// <summary>The SHA-256 of a file's UTF-8 content (<c>SkillVersionFiles.Sha256</c>).</summary>
    public static byte[] FileHash(string content) => SHA256.HashData(Encoding.UTF8.GetBytes(content ?? ""));

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex("^(references|assets)/[a-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PathPattern();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*/[^/\\s]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex ToolReference();

    [GeneratedRegex(@"<\s*/?\s*(?<tag>skill_content|skill_file|skill_resources|skill_tools|available_skills|tool_result|sources?\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedTag();
}

/// <summary>
/// A skill version's label <c>MAJOR.MINOR.PATCH</c> (tools design §3.5): no pre-release or build tags, no leading zeros; a
/// new label must be greater than every existing one.
/// </summary>
public readonly partial record struct SkillVersionLabel(int Major, int Minor, int Patch) : IComparable<SkillVersionLabel>
{
    public static SkillVersionLabel First { get; } = new(1, 0, 0);

    public static bool TryParse(string? text, out SkillVersionLabel label)
    {
        label = default;
        if (text is null || text.Length > SkillVersion.MaxVersion || !Pattern().IsMatch(text))
        {
            return false;
        }

        var parts = text.Split('.');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        label = new(major, minor, patch);
        return true;
    }

    /// <summary>The next patch label after <paramref name="latest"/>, or <see cref="First"/>.</summary>
    public static SkillVersionLabel Next(SkillVersionLabel? latest) => latest is { } l ? l with { Patch = l.Patch + 1 } : First;

    public int CompareTo(SkillVersionLabel other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);

    public static bool operator <(SkillVersionLabel a, SkillVersionLabel b) => a.CompareTo(b) < 0;
    public static bool operator >(SkillVersionLabel a, SkillVersionLabel b) => a.CompareTo(b) > 0;
    public static bool operator <=(SkillVersionLabel a, SkillVersionLabel b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SkillVersionLabel a, SkillVersionLabel b) => a.CompareTo(b) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");

    [GeneratedRegex(@"^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
