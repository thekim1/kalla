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
