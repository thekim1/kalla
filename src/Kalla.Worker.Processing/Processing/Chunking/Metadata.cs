using Kalla.Pipelines.Processing;

namespace Kalla.Worker.Processing.Chunking;

/// <summary>What <c>Metadata</c> knows about the document (processing design §7).</summary>
public sealed record MetadataInput(string MediaType)
{
    public Uri? Url { get; init; }

    public string? DisplayName { get; init; }

    public string? Title { get; init; }

    public DateOnly? VisibleDate { get; init; }

    public DateOnly? DocumentDate { get; init; }

    public DateTimeOffset? ReliableLastmod { get; init; }

    public DateTimeOffset? HttpLastModified { get; init; }

    /// <summary>
    /// A handbook file's Help address, <c>/help/&lt;bundle path without .md&gt;</c> (admin design §19.3, §19.4); null for every other
    /// document.
    /// </summary>
    public string? HelpPage { get; init; }

    /// <summary>A handbook file's front matter (admin design §19.2); null for every other document.</summary>
    public Text.FrontMatter? FrontMatter { get; init; }
}

/// <summary>
/// The metadata every chunk of the set carries; <see cref="Page"/> is a handbook file's chunk metadata, whose route each chunk completes
/// with its heading's anchor, and <see cref="Also"/> its front matter's synonyms, which every chunk's keyword text carries. Both are null
/// outside the handbook, so the metadata of any other document reads as before.
/// </summary>
public sealed record DocumentMetadata(IReadOnlyList<string> Tags, string DocumentType, DateOnly? SourceModifiedAt)
{
    public ChunkMetadata? Page { get; init; }

    public IReadOnlyList<string>? Also { get; init; }
}

/// <summary>
/// <c>Metadata</c> (processing design §7, part of <c>chunk</c>): every path rule that matches (<see cref="PathRules"/>,
/// shared with the admin's Topics tab) adds its tags, the first match sets <c>documentType</c> and <c>date</c>; tags are
/// lower case, NFC, <c>[\p{L}\p{N}-]{1,50}</c>, at most 20. The date is the first of: the visible date, a path-rule date,
/// a reliable sitemap <c>lastmod</c>, the document's own date, HTTP <c>Last-Modified</c>. A handbook file (admin design §19.2) adds its
/// front matter's <c>topics</c> to the tags, carries <c>kind</c>, <c>policy</c> and its admin <c>route</c> as chunk metadata (a file of
/// <c>operations/</c> has no front matter: its kind is <c>operations</c>) and passes <c>also</c> on to the chunks' keyword text.
/// </summary>
public static class Metadata
{
    public static DocumentMetadata Apply(IReadOnlyList<PathRule> rules, MetadataInput input)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(input);
        var subject = new PathRuleSubject(input.MediaType) { Url = input.Url, DisplayName = input.DisplayName, Title = input.Title };
        var tags = new List<string>();
        PathRuleMatch? first = null;
        foreach (var rule in rules)
        {
            if (PathRules.Match(rule, subject) is not { } match)
            {
                continue;
            }

            first ??= match;
            foreach (var tag in match.Tags)
            {
                if (!tags.Contains(tag, StringComparer.Ordinal) && tags.Count < PathRules.MaxTags)
                {
                    tags.Add(tag);
                }
            }
        }

        foreach (var topic in input.HelpPage is null ? [] : input.FrontMatter?.Topics ?? [])
        {
            if (Domain.Entities.TopicTags.IsValid(topic) && !tags.Contains(topic, StringComparer.Ordinal) && tags.Count < PathRules.MaxTags)
            {
                tags.Add(topic);
            }
        }

        var when = input.VisibleDate ?? first?.Date
            ?? (input.ReliableLastmod is { } lastmod ? DateOnly.FromDateTime(lastmod.UtcDateTime) : (DateOnly?)null)
            ?? input.DocumentDate
            ?? (input.HttpLastModified is { } modified ? DateOnly.FromDateTime(modified.UtcDateTime) : (DateOnly?)null);
        return new DocumentMetadata(tags, first?.DocumentType ?? DefaultDocumentType(input.MediaType), when)
        {
            Page = Page(input),
            Also = input.HelpPage is not null && input.FrontMatter?.Also is { Count: > 0 } also ? also : null,
        };
    }

    /// <summary>The bundle folder of the operations pages, which have no front matter (<c>handbook/README.md</c>).</summary>
    private const string OperationsPrefix = "/help/operations/";

    private static ChunkMetadata? Page(MetadataInput input) => input.HelpPage is not { } page ? null : new ChunkMetadata(page)
    {
        Kind = input.FrontMatter?.Kind ?? (page.StartsWith(OperationsPrefix, StringComparison.Ordinal) ? "operations" : null),
        Policy = input.FrontMatter?.Policy,
        AdminRoute = input.FrontMatter?.Route,
    };

    /// <summary>The default <c>DocumentType</c> from the media type (processing design §6.5).</summary>
    public static string DefaultDocumentType(string mediaType) => mediaType switch
    {
        ProcessingMediaTypes.Html or ProcessingMediaTypes.Xhtml => "page",
        ProcessingMediaTypes.Pdf => "pdf",
        ProcessingMediaTypes.Docx or ProcessingMediaTypes.Odt or ProcessingMediaTypes.Doc or ProcessingMediaTypes.Rtf => "word",
        ProcessingMediaTypes.Pptx or ProcessingMediaTypes.Odp or ProcessingMediaTypes.Ppt => "presentation",
        ProcessingMediaTypes.Xlsx or ProcessingMediaTypes.Ods or ProcessingMediaTypes.Xls or ProcessingMediaTypes.Csv => "spreadsheet",
        ProcessingMediaTypes.Png or ProcessingMediaTypes.Jpeg or ProcessingMediaTypes.Tiff => "image",
        _ => "text",
    };
}
