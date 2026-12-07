using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Skills;

/// <summary>An assistant serve would break, with its problems (V18).</summary>
public sealed record BrokenAssistant(Guid Id, string Name, IReadOnlyList<RuleProblem> Problems);

/// <summary>An assistant whose version links a skill, for the share list's refusal.</summary>
public sealed record LinkingAssistant(Guid Id, string Name, string DepartmentName);

/// <summary>A rule problem as the API writes it: <c>code</c>, <c>params</c>, <c>affected</c>.</summary>
public sealed record ProblemDto(string Code, IReadOnlyDictionary<string, string>? Params, IReadOnlyList<string> Affected)
{
    public static ProblemDto Of(RuleProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return new(problem.Code.Code, problem.Params, problem.Affected);
    }
}

public sealed record SkillSummary(Guid Id, string Slug, string Name, Guid? DepartmentId, string Classification, string? ServedVersion, bool HasDraft, bool Shared,
    DateTimeOffset UpdatedAt);

public sealed record SkillDraftInfo(DateTimeOffset UpdatedAt, string? UpdatedBy, string Version);

public sealed record SkillVersionSummary(string Label, string State, bool Served, string? Classification, DateTimeOffset? PublishedAt, string? PublishedBy, Guid? GateRunId)
{
    /// <summary>The publisher's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? PublishedByName { get; init; }
}

public sealed record SkillShareDto(Guid DepartmentId, string DepartmentName, string SharedBy, DateTimeOffset SharedAt)
{
    /// <summary>The sharer's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? SharedByName { get; init; }
}

/// <summary>
/// A skill: <see cref="Shared"/> when the caller sees it through a share (read only, no draft, no share list);
/// <see cref="CanEdit"/> when the caller may write it.
/// </summary>
public sealed record SkillDto(Guid Id, string Slug, string Name, Guid? DepartmentId, Guid? OwnerTeamId, string Classification, string? ServedVersion,
    SkillDraftInfo? Draft, IReadOnlyList<SkillVersionSummary> Versions, IReadOnlyList<SkillShareDto> SharedWith, bool Shared, bool CanEdit,
    DateTimeOffset UpdatedAt, string? UpdatedBy, string Version);

public sealed record SkillFileDto(string Path, string MediaType, string Content, int Bytes);

/// <summary>
/// The draft (or, with <see cref="Version"/> null, the latest version the next edit starts from): the fields, <c>kalla.json</c>,
/// <c>evals/evals.json</c>, the estimated tokens of the body, the label the editor proposes, and the cross-rules as warnings.
/// </summary>
public sealed record SkillDraftDto(string? Version, string Description, string Instructions, string? License, string Classification, JsonElement Manifest,
    JsonElement TestQuestions, IReadOnlyList<SkillFileDto> Files, IReadOnlyList<Guid> ToolIds, int Tokens, string NextLabel, IReadOnlyList<ProblemDto> Warnings,
    DateTimeOffset? UpdatedAt)
{
    /// <summary>What is worth a look but never stops a publish (#1317: kept apart from <see cref="Warnings"/>, which do).</summary>
    public IReadOnlyList<ProblemDto> Advice { get; init; } = [];
}

public sealed record SkillVersionDto(string Label, string State, string Description, string Instructions, string? License, string? Classification,
    JsonElement Manifest, JsonElement TestQuestions, IReadOnlyList<SkillFileDto> Files, IReadOnlyList<Guid> ToolIds, string? ContentHash, int Tokens,
    DateTimeOffset? PublishedAt, string? PublishedBy, Guid? GateRunId)
{
    /// <summary>The publisher's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? PublishedByName { get; init; }
}

/// <summary>Validate's answer: <see cref="Valid"/> when publish would pass the rules; the advice never blocks.</summary>
public sealed record SkillValidationDto(bool Valid, IReadOnlyList<ProblemDto> Problems, IReadOnlyList<ProblemDto> Advice, int Tokens);

public sealed record SkillAudit(Guid Id, string Slug, string Name, Guid? DepartmentId, Guid? OwnerTeamId, string Classification, Guid? ServedVersionId)
{
    public static SkillAudit Of(Skill s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.Slug, s.Name, s.DepartmentId, s.OwnerTeamId, s.Classification, s.ServedVersionId);
    }
}

/// <summary>A draft as audited: its text fields, the manifest and test questions, the files by path with size and hash, the tool links.</summary>
public sealed record SkillDraftAudit(Guid Id, string Description, string Instructions, string? License, string Manifest, string TestQuestions,
    IReadOnlyList<SkillFileAudit> Files, IReadOnlyList<Guid> ToolIds)
{
    public static SkillDraftAudit Of(SkillVersion v, IReadOnlyList<SkillFileInput> files, IReadOnlyList<Guid> toolIds)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(files);
        return new(v.Id, v.Description, v.Instructions, v.License, v.Manifest, v.TestQuestions,
            [.. files.Select(f => new SkillFileAudit(f.Path, f.Content.Length, Convert.ToHexString(SkillPackage.FileHash(f.Content)).ToLowerInvariant()))], toolIds);
    }
}

public sealed record SkillFileAudit(string Path, int Characters, string Sha256);

public sealed record SkillCreateRequest : AdminRequest, IValidatableObject
{
    /// <summary>The Agent Skills name; from <see cref="Name"/> when empty (å, ä → a, ö → o).</summary>
    [StringLength(Skill.MaxSlug)]
    public string? Slug { get; init; }

    [Required, StringLength(Skill.MaxName, MinimumLength = 1)]
    public string Name { get; init; } = "";

    /// <summary>The owning department; none for a platform skill (platform admins only).</summary>
    public Guid? DepartmentId { get; init; }

    public Guid? OwnerTeamId { get; init; }

    [Required]
    public string Classification { get; init; } = "";

    [StringLength(SkillVersion.MaxDescription)]
    public string? Description { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Classification))
        {
            yield return new ValidationResult("The level must be public, internal or sensitive.", [nameof(Classification)]);
        }
    }
}

public sealed record SkillUpdateRequest : AdminRequest
{
    [Required, StringLength(Skill.MaxName, MinimumLength = 1)]
    public string Name { get; init; } = "";

    public Guid? OwnerTeamId { get; init; }

    [Required]
    public string? Version { get; init; }
}

/// <summary>
/// The draft (tools design §3.2, §3.6): description, body (<c>SKILL.md</c> without frontmatter), license, level, files, tool links,
/// test questions (<c>evals/evals.json</c>) and the editor's <c>kalla.json</c>, which is checked against the manifest schema and
/// of which the platform keeps <c>language</c>; <c>classification</c>, <c>owner</c>, <c>tools</c> and <c>version</c> come from the skill.
/// <see cref="Version"/> is the draft's token, null when there is no draft yet.
/// </summary>
public sealed record SkillDraftRequest : AdminRequest, IValidatableObject
{
    public string? Version { get; init; }

    public string Description { get; init; } = "";

    public string Instructions { get; init; } = "";

    [StringLength(SkillVersion.MaxLicense)]
    public string? License { get; init; }

    [Required]
    public string Classification { get; init; } = "";

    public IReadOnlyList<SkillFileRequest>? Files { get; init; } = [];

    public IReadOnlyList<Guid>? ToolIds { get; init; } = [];

    public JsonObject? TestQuestions { get; init; }

    public JsonObject? Manifest { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Classification))
        {
            yield return new ValidationResult("The level must be public, internal or sensitive.", [nameof(Classification)]);
        }
    }
}

/// <summary>A file of the draft: a path under <c>references/</c> or <c>assets/</c> and its text.</summary>
public sealed record SkillFileRequest
{
    public string Path { get; init; } = "";

    public string Content { get; init; } = "";
}

public sealed record SkillPublishRequest : AdminRequest
{
    /// <summary><c>MAJOR.MINOR.PATCH</c>, greater than every existing label.</summary>
    [Required]
    public string? VersionLabel { get; init; }

    /// <summary>The draft's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillServeRequest : AdminRequest
{
    [Required]
    public string? VersionLabel { get; init; }

    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillVersionRequest : AdminRequest
{
    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillSharesRequest : AdminRequest
{
    [MaxLength(500)]
    public IReadOnlyList<Guid> DepartmentIds { get; init; } = [];

    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

/// <summary>A measure on one model: how many questions have it, its value, and the compared run's on the same model.</summary>
public sealed record SkillGateMeasureDto(int Questions, decimal? Value, decimal? Compared);

/// <summary>Retrieval on one model: recall@10 and MRR with counts; <see cref="TooFew"/> below five questions (§3.7).</summary>
public sealed record SkillGateRetrievalDto(int Questions, bool TooFew, decimal? RecallAt10, decimal? Mrr, decimal? ComparedRecallAt10, decimal? ComparedMrr);

/// <summary>One model's report (tools design §3.7).</summary>
public sealed record SkillGateModelDto(string Model, SkillGateRetrievalDto Retrieval, SkillGateMeasureDto ToolUse, SkillGateMeasureDto Restraint);

/// <summary>A question that got worse on a model against the compared run, in one measure.</summary>
public sealed record SkillGateChangeDto(string Question, string Model, string Measure);

/// <summary>
/// The gate report of a version (tools design §3.7, admin design §7.2): the run's state, the version it is compared with,
/// each model's measures, and the questions that got worse.
/// </summary>
public sealed record SkillGateReportDto(Guid RunId, string State, int Questions, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? ComparedVersion,
    IReadOnlyList<SkillGateModelDto> Models, IReadOnlyList<SkillGateChangeDto> Worse);

/// <summary>
/// What publishing a draft costs in gate runs (tools design §3.7): its questions, the models they run on, the steps per
/// question and the estimated total in USD (null when a model's price is unknown; zero without a model).
/// </summary>
public sealed record SkillGateEstimateDto(int Questions, IReadOnlyList<string> Models, int StepsPerQuestion, decimal? EstimatedUsd)
{
    /// <summary>The input tokens a step is estimated at: the skill and the question with retrieved passages.</summary>
    public const int InputTokensPerStep = 4_000;

    /// <summary>The output tokens a step is estimated at.</summary>
    public const int OutputTokensPerStep = 500;
}
