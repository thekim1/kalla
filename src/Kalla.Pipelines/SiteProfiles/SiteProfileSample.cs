using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Kalla.Pipelines.Schemas;

namespace Kalla.Pipelines.SiteProfiles;

/// <summary>
/// <c>content."SiteProfileVersions"."Sample"</c> of a <c>learned</c> version (connectors design §5.6; data-model §2.2): the
/// pages the profile was derived from, how each extracts under it, and the identity-rule check.
/// </summary>
[Description("The sample a learned site-profile version was derived from (connectors design §5.6; SiteProfileVersions.Sample): the sampled pages with their path sections and how each extracts under the version.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SiteProfileSample
{
    [Description("Seeds the listing gave (start URL and sitemap URLs on the host).")]
    [Range(0, int.MaxValue)]
    public required int Listed { get; init; }

    [Description("HTML pages sampled.")]
    [Range(0, 50)]
    public required int Count { get; init; }

    [Description("The path sections the sample spread over (first path segment, before its first dot).")]
    [MaxLength(50)]
    [SchemaItems(MaxLength = 200)]
    public required IReadOnlyList<string> Sections { get; init; }

    [Description("Sampled pages whose main text came from body: neither the profile's root nor a landmark matched.")]
    [Range(0, 50)]
    public required int FellToBody { get; init; }

    [Description("The CMS preset whose fingerprint most sampled pages carried, if any.")]
    [RegularExpression("^[a-z][a-z0-9-]{0,49}$")]
    public string? Cms { get; init; }

    [Description("The id-only URLs fetched to verify the preset's identity rule: how many answered and how many extracted to the full URL's output hash.")]
    public SiteProfileIdentityCheck? Identity { get; init; }

    [MaxLength(50)]
    public required IReadOnlyList<SiteProfileSamplePage> Pages { get; init; }

    [Description("A re-learned version's check against the version applied when it was learned (connectors design §5.6 Applied automatically): absent for a host's first version.")]
    public SiteProfileCheck? Check { get; init; }

    [Description("Why a re-learned version was stored proposed instead of applied: check (its check failed), manual (the applied version was edited by hand), identity (it changes identityRule, ignoreQueryParams or excludedTypes, so documents would change identity or scope). Absent for a version that applied itself.")]
    [MinLength(1)]
    [MaxLength(3)]
    [SchemaItems(Pattern = "^(check|manual|identity)$")]
    public IReadOnlyList<string>? Reasons { get; init; }
}

/// <summary>Why a re-learned version waits for a platform admin (<see cref="SiteProfileSample.Reasons"/>; connectors design §5.6).</summary>
public static class SiteProfileProposalReasons
{
    /// <summary>The check failed.</summary>
    public const string Check = "check";

    /// <summary>The applied version was edited by hand: a re-learning never replaces it by itself.</summary>
    public const string Manual = "manual";

    /// <summary>The version changes the documents' identity or the crawl's scope on the host.</summary>
    public const string Identity = "identity";
}

/// <summary>
/// A re-learned version's guardrail (connectors design §5.6): on the sample, no page loses more than
/// <see cref="MaxLoss"/> of the main-text words it had under the applied version, no page that had text ends empty, and the
/// boilerplate share does not rise. A page the applied version's root did not match (its text came from a landmark or
/// <c>body</c>) has no main text to lose; it still counts for empty pages and the boilerplate share.
/// </summary>
[Description("A re-learned site-profile version's check on its sample against the applied version: words lost per page, pages that end empty, and the mean boilerplate share before and after.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SiteProfileCheck
{
    /// <summary>The most main-text words a page may lose (10 %).</summary>
    public const double MaxLoss = 0.10;

    [Description("True when the version passed: no page lost more than 10 % of its main-text words, none ended empty, and the boilerplate share did not rise.")]
    public required bool Passed { get; init; }

    [Description("SiteProfileVersions.Number of the version it was checked against (the applied one).")]
    [Range(1, int.MaxValue)]
    public required int AgainstVersion { get; init; }

    [Description("The largest share of main-text words a page lost (0-1).")]
    [Range(0.0, 1.0)]
    public required double LargestLoss { get; init; }

    [Description("Pages that had text under the applied version and have none under this one.")]
    [Range(0, 50)]
    public required int EmptyPages { get; init; }

    [Description("Mean boilerplate share of the sample under the applied version.")]
    [Range(0.0, 1.0)]
    public required double BoilerplateBefore { get; init; }

    [Description("Mean boilerplate share of the sample under this version.")]
    [Range(0.0, 1.0)]
    public required double BoilerplateAfter { get; init; }

    [MaxLength(50)]
    public required IReadOnlyList<SiteProfileCheckPage> Pages { get; init; }
}

/// <summary>One sampled page under the applied version and under the re-learned one.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SiteProfileCheckPage
{
    [MaxLength(2048)]
    public required string Url { get; init; }

    [Description("Main-text words under the applied version.")]
    [Range(0, int.MaxValue)]
    public required int WordsBefore { get; init; }

    [Description("Main-text words under this version.")]
    [Range(0, int.MaxValue)]
    public required int WordsAfter { get; init; }

    [Description("Share of WordsBefore lost (0 when none were lost, or when the applied version's root did not match the page).")]
    [Range(0.0, 1.0)]
    public required double Lost { get; init; }

    [Description("Where the applied version took the page's main text from: profile, landmark or body.")]
    [SchemaKeyword("enum", "[\"profile\", \"landmark\", \"body\"]")]
    public required string RootBefore { get; init; }
}

/// <summary>One sampled page under the learned version.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SiteProfileSamplePage
{
    [MaxLength(2048)]
    public required string Url { get; init; }

    [MaxLength(200)]
    public required string Section { get; init; }

    [Description("Where the main text came from: the profile's root, a landmark (main, article, role=main) or body.")]
    [SchemaKeyword("enum", "[\"profile\", \"landmark\", \"body\"]")]
    public required string Root { get; init; }

    [Description("Main-text words (runs of letters and digits).")]
    [Range(0, int.MaxValue)]
    public required int Words { get; init; }

    [Description("Share of the root's text the extraction removed (boilerplate, link lists, breadcrumb).")]
    [Range(0.0, 1.0)]
    public required double BoilerplateShare { get; init; }
}

/// <summary>The identity-rule verification (connectors design §5.6 <c>identityRule</c>).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SiteProfileIdentityCheck
{
    [Range(0, 50)]
    public required int Answered { get; init; }

    [Range(0, 50)]
    public required int Matched { get; init; }
}

/// <summary>Where a sampled page's main text came from.</summary>
public static class SampleRoots
{
    public const string Profile = "profile";
    public const string Landmark = "landmark";
    public const string Body = "body";
}
