using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Kalla.Pipelines.SiteProfiles;

namespace Kalla.Worker.Processing.Html;

/// <summary>One fetched page of a learning sample: its final URL, path section, HTML and sitemap <c>lastmod</c>.</summary>
public sealed record SiteProfileSampleInput(Uri Url, string Section, ReadOnlyMemory<byte> Html, DateTimeOffset? SitemapLastMod);

/// <summary>
/// What learning derived: the profile (its <c>identityRule</c> still to verify, <see cref="IdentityCandidate"/>), the CMS
/// preset that seeded it, and the sample as stored with the version.
/// </summary>
public sealed record LearnedSiteProfile(SiteProfile Profile, string? PresetId, SiteProfileIdentityRule? IdentityCandidate, SiteProfileSample Sample);

/// <summary>
/// Site-profile learning (connectors design §5.6 <i>Learning</i>; P2, deterministic, no LLM): the profile of a host derived
/// field by field from a sample of its pages, as §5.6's table says.
/// <list type="bullet">
/// <item><c>cms</c>: the fingerprint carried by at least <see cref="RepeatShare"/> of the pages selects a built-in preset
/// (Sitevision), whose values seed every field.</item>
/// <item>A seeded field the sample confirms is kept (its selector matches, its date pattern finds the pages' dates); one the
/// sample does not confirm is replaced by the learned value. Learned values override the preset field by field.</item>
/// <item><c>mainRoot</c>: the landmarks (<c>main</c>, <c>article</c>, <c>[role=main]</c>) present on the pages, by how many
/// pages carry them, when one is on at least <see cref="RepeatShare"/> of them; else the densest text container's
/// <c>#id</c> or <c>tag.class</c> when the same one is on that share; else the generic landmarks (the extractor then falls
/// back to <c>body</c>).</item>
/// <item><c>linkBlocks</c>: lists of at least three links that are at least 80 % link text inside the root, under the same
/// <c>tag.class</c> on at least two pages.</item>
/// <item><c>boilerplate</c>: blocks of the extraction repeated with the same text on at least <see cref="RepeatShare"/> of
/// the pages (headings left out); a block whose class marks exactly those blocks becomes a selector, else its text a phrase.</item>
/// <item><c>breadcrumb</c>: an element labelled Brödsmulor/breadcrumb (screen-reader text is removed by the extractor), a
/// <c>BreadcrumbList</c> (no selector needed), or an element whose class names a breadcrumb.</item>
/// <item><c>datePattern</c>: the words before each page's sitemap <c>lastmod</c> day (ISO) in its visible text, the longest
/// run of them shared by <see cref="RepeatShare"/> of the dated pages.</item>
/// <item><c>identityRule</c>: only the preset's rule, and only once id-only URLs extract to the full URL's output hash
/// (<see cref="SameOutput"/>; the caller fetches them).</item>
/// <item><c>ignoreQueryParams</c>: the preset's list plus the parameters whose values differ between two fetches of one page
/// (<see cref="NoisyParameters"/>). <c>excludedTypes</c> the default; <c>lastmodReliable</c> never true.</item>
/// </list>
/// </summary>
public sealed partial class SiteProfileLearner(HtmlExtractor extractor)
{
    /// <summary>A block, landmark or fingerprint counts as the host's when at least this share of the sampled pages has it.</summary>
    public const double RepeatShare = 0.6;

    /// <summary>The sample's size: at most this many fetches (connectors design §5.6: 30–50 pages).</summary>
    public const int MaxFetches = 50;

    /// <summary>HTML pages the sample aims for; the rest of the fetches cover pages that were not HTML or failed.</summary>
    public const int TargetPages = 40;

    /// <summary>HTML pages a sample needs: a profile derived from fewer would generalise from chance (connectors design §5.6 <i>Learning</i>).</summary>
    public const int MinPages = 10;

    /// <summary>Id-only URLs that must have answered before the identity check says anything.</summary>
    public const int MinIdentityAnswers = 2;

    /// <summary>Id-only URLs fetched to verify an identity rule, at most.</summary>
    public const int IdentityChecks = 3;

    private const int MinLinks = 3;
    private const double MinLinkShare = 0.8;
    private const int MaxPhraseLength = 300;
    private const int LabelWords = 6;

    private static readonly string[] Landmarks = ["main", "article", "[role=main]"];
    private static readonly string[] BreadcrumbLabels = ["Brödsmulor", "breadcrumb", "breadcrumbs", "Breadcrumb", "Breadcrumbs"];
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>The path section of a URL: its first path segment up to its first dot ("/" for the root).</summary>
    public static string Section(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var segment = url.AbsolutePath.TrimStart('/').Split('/')[0];
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var section = dot > 0 ? segment[..dot] : segment;
        return section.Length == 0 ? "/" : section;
    }

    /// <summary>
    /// The URLs to fetch, in order: <paramref name="listed"/> (start URL first, then sitemap order) taken round-robin over
    /// their path sections in ordinal order, at most <paramref name="count"/>.
    /// </summary>
    public static IReadOnlyList<T> Spread<T>(IReadOnlyList<T> listed, Func<T, Uri> url, int count)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(url);
        var queues = listed.GroupBy(i => Section(url(i)), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Queue<T>(g)).ToList();
        var picked = new List<T>();
        while (picked.Count < count && queues.Any(q => q.Count > 0))
        {
            foreach (var queue in queues.Where(q => q.Count > 0))
            {
                if (picked.Count == count)
                {
                    break;
                }

                picked.Add(queue.Dequeue());
            }
        }

        return picked;
    }

    /// <summary>Derives the profile of <paramref name="host"/> from the sampled pages (see the type's summary).</summary>
    public LearnedSiteProfile Learn(string host, IReadOnlyList<SiteProfileSampleInput> pages, int listed)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var parser = new HtmlParser();
        var documents = pages.Select(p =>
        {
            using var stream = new MemoryStream(p.Html.ToArray(), writable: false);
            return parser.ParseDocument(stream);
        }).ToList();
        try
        {
            var needed = Needed(pages.Count);
            var sitevision = documents.Count(SitevisionPreset.Recognises) >= needed && pages.Count > 0;
            var seed = sitevision ? SitevisionPreset.Profile : null;

            var mainRoot = seed is not null && Coverage(documents, seed.MainRoot) >= needed ? seed.MainRoot : LearnRoot(documents, needed);
            var breadcrumb = seed?.Breadcrumb is { } crumb && documents.Count(d => SelectAll(d, crumb).Count > 0) >= needed
                ? crumb
                : LearnBreadcrumb(documents, needed);
            var linkBlocks = seed is not null && seed.LinkBlocks.Any(s => documents.Any(d => SelectAll(d, s).Count > 0))
                ? seed.LinkBlocks
                : LearnLinkBlocks(documents, mainRoot);
            var datePattern = LearnDate(pages, documents, seed?.DatePattern);
            var profile = new SiteProfile
            {
                Cms = seed?.Cms,
                MainRoot = mainRoot,
                Boilerplate = seed?.Boilerplate ?? new SiteProfileBoilerplate(),
                LinkBlocks = linkBlocks,
                Breadcrumb = breadcrumb,
                DatePattern = datePattern,
                IgnoreQueryParams = seed?.IgnoreQueryParams ?? [],
            };
            profile = profile with { Boilerplate = LearnBoilerplate(host, documents, profile, needed) };

            var sample = Sample(host, pages, documents, profile, listed, seed?.Cms);
            return new LearnedSiteProfile(profile, seed?.Cms, seed?.IdentityRule, sample);
        }
        finally
        {
            foreach (var document in documents)
            {
                document.Dispose();
            }
        }
    }

    /// <summary>
    /// A re-learned profile with what learning cannot derive kept from the <paramref name="applied"/> one (connectors design §5.6):
    /// <c>excludedTypes</c>, <c>lastmodReliable</c>, the applied <c>ignoreQueryParams</c> (first and in their order, then the
    /// learned ones none of them covers) and, when fewer than <see cref="MinIdentityAnswers"/> id-only URLs answered, the applied
    /// <c>identityRule</c>.
    /// </summary>
    public static LearnedSiteProfile KeepFrom(SiteProfile applied, LearnedSiteProfile learned)
    {
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(learned);
        var added = learned.Profile.IgnoreQueryParams.Where(name => !applied.IgnoreQueryParams.Any(entry => Covers(entry, name)));
        return learned with
        {
            Profile = learned.Profile with
            {
                ExcludedTypes = applied.ExcludedTypes,
                LastmodReliable = applied.LastmodReliable,
                IgnoreQueryParams = [.. applied.IgnoreQueryParams.Concat(added).Take(50)],
                IdentityRule = (learned.Sample.Identity?.Answered ?? 0) < MinIdentityAnswers ? applied.IdentityRule : learned.Profile.IdentityRule,
            },
        };
    }

    /// <summary>Whether every parameter <paramref name="name"/> stands for is dropped by <paramref name="entry"/> already (case-insensitive, a trailing <c>*</c> is a prefix).</summary>
    private static bool Covers(string entry, string name) =>
        entry.EndsWith('*')
            ? name.TrimEnd('*').StartsWith(entry[..^1], StringComparison.OrdinalIgnoreCase)
            : string.Equals(name, entry, StringComparison.OrdinalIgnoreCase);

    /// <summary>The id-only path an identity rule maps a URL path to, or null when the rule does not match it.</summary>
    public static string? IdOnlyPath(SiteProfileIdentityRule rule, string path)
    {
        ArgumentNullException.ThrowIfNull(rule);
        try
        {
            var regex = new Regex(rule.Pattern, RegexOptions.CultureInvariant, RegexTimeout);
            if (!regex.IsMatch(path))
            {
                return null;
            }

            var mapped = regex.Replace(path, rule.Replacement);
            return mapped == path ? null : mapped;
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Whether two pages extract to the same output hash under <paramref name="profile"/> (connectors design §5.6 <c>identityRule</c>).</summary>
    public bool SameOutput(string host, ReadOnlyMemory<byte> full, ReadOnlyMemory<byte> idOnly, SiteProfile profile)
    {
        var version = new HtmlProfileVersion(host, 0, profile);
        return ProcessingJson.OutputHash(extractor.Extract(full, version).Document)
            .AsSpan().SequenceEqual(ProcessingJson.OutputHash(extractor.Extract(idOnly, version).Document));
    }

    /// <summary>
    /// The query parameters whose values differ between two fetches of one page (session and noise parameters, connectors
    /// design §5.6 <c>ignoreQueryParams</c>): over the same-host links of both fetches, a parameter of the same path with
    /// another value in the second fetch.
    /// </summary>
    public static IReadOnlyList<string> NoisyParameters(Uri page, ReadOnlyMemory<byte> first, ReadOnlyMemory<byte> second)
    {
        ArgumentNullException.ThrowIfNull(page);
        var a = Parameters(page, first);
        var b = Parameters(page, second);
        var noisy = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (key, values) in a)
        {
            if (b.TryGetValue(key, out var other) && !values.SetEquals(other))
            {
                noisy.Add(key.Name);
            }
        }

        return [.. noisy];
    }

    /// <summary>Main-text words of an extraction: runs of letters and digits.</summary>
    public static int Words(IEnumerable<DocBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var count = 0;
        foreach (var block in blocks)
        {
            var inWord = false;
            foreach (var c in block.Text)
            {
                var letter = char.IsLetterOrDigit(c);
                if (letter && !inWord)
                {
                    count++;
                }

                inWord = letter;
            }
        }

        return count;
    }

    /// <summary>
    /// A re-learned version's guardrail (connectors design §5.6 <i>Applied automatically</i>, <see cref="SiteProfileCheck"/>): each
    /// sampled page extracted under the <paramref name="applied"/> version (number <paramref name="appliedNumber"/>) and under the
    /// <paramref name="relearned"/> one. It passes when no page loses more than <see cref="SiteProfileCheck.MaxLoss"/> of its
    /// main-text words, no page that had text ends empty, and the mean boilerplate share does not rise. Loss counts only on
    /// pages whose main text came from the applied version's own root: where it fell back to a landmark or <c>body</c> (a
    /// redesign moved the root), that text was not the host's main text, and replacing it is what re-learning is for.
    /// </summary>
    public SiteProfileCheck Check(string host, IReadOnlyList<SiteProfileSampleInput> pages, SiteProfile applied, int appliedNumber, SiteProfile relearned)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(relearned);
        var before = new HtmlProfileVersion(host, 0, applied);
        var after = new HtmlProfileVersion(host, 0, relearned);
        var parser = new HtmlParser();
        var entries = new List<SiteProfileCheckPage>();
        var (shareBefore, shareAfter, empty) = (0.0, 0.0, 0);
        foreach (var page in pages)
        {
            using var stream = new MemoryStream(page.Html.ToArray(), writable: false);
            using var document = parser.ParseDocument(stream);
            var old = extractor.Extract(document, before).Document;
            var relearnt = extractor.Extract(document, after).Document;
            var (wordsBefore, wordsAfter) = (Words(old.Blocks), Words(relearnt.Blocks));
            var root = RootOf(document, applied);
            empty += wordsBefore > 0 && wordsAfter == 0 ? 1 : 0;
            shareBefore += old.Facts.GetValueOrDefault("quality.boilerplateShare");
            shareAfter += relearnt.Facts.GetValueOrDefault("quality.boilerplateShare");
            entries.Add(new SiteProfileCheckPage
            {
                Url = page.Url.AbsoluteUri,
                WordsBefore = wordsBefore,
                WordsAfter = wordsAfter,
                Lost = root == SampleRoots.Profile && wordsBefore > 0 && wordsAfter < wordsBefore ? Math.Round((wordsBefore - wordsAfter) / (double)wordsBefore, 4) : 0,
                RootBefore = root,
            });
        }

        var count = Math.Max(1, pages.Count);
        var (meanBefore, meanAfter) = (Math.Round(shareBefore / count, 4), Math.Round(shareAfter / count, 4));
        var largest = entries.Count == 0 ? 0 : entries.Max(e => e.Lost);
        return new SiteProfileCheck
        {
            Passed = largest <= SiteProfileCheck.MaxLoss && empty == 0 && meanAfter <= meanBefore,
            AgainstVersion = appliedNumber,
            LargestLoss = largest,
            EmptyPages = empty,
            BoilerplateBefore = meanBefore,
            BoilerplateAfter = meanAfter,
            Pages = [.. entries.Take(50)],
        };
    }

    /// <summary>Where the extraction of <paramref name="document"/> under <paramref name="profile"/> takes its main text from.</summary>
    public static string RootOf(IHtmlDocument document, SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Select(document, profile.MainRoot) is not null ? SampleRoots.Profile
            : Select(document, HtmlPresets.Generic.Profile.MainRoot) is not null ? SampleRoots.Landmark
            : SampleRoots.Body;
    }

    private SiteProfileSample Sample(string host, IReadOnlyList<SiteProfileSampleInput> pages, List<IHtmlDocument> documents, SiteProfile profile, int listed,
        string? cms)
    {
        var version = new HtmlProfileVersion(host, 0, profile);
        var entries = pages.Select((page, i) =>
        {
            var extraction = extractor.Extract(documents[i], version).Document;
            return new SiteProfileSamplePage
            {
                Url = page.Url.AbsoluteUri,
                Section = page.Section,
                Root = RootOf(documents[i], profile),
                Words = Words(extraction.Blocks),
                BoilerplateShare = extraction.Facts.TryGetValue("quality.boilerplateShare", out var share) ? share : 0,
            };
        }).ToList();
        return new SiteProfileSample
        {
            Listed = listed,
            Count = pages.Count,
            Sections = [.. pages.Select(p => p.Section).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(50)],
            FellToBody = entries.Count(e => e.Root == SampleRoots.Body),
            Cms = cms,
            Pages = entries,
        };
    }

    private static int Needed(int pages) => Math.Max(1, (int)Math.Ceiling(pages * RepeatShare));

    private static string LearnRoot(List<IHtmlDocument> documents, int needed)
    {
        var landmarks = Landmarks.Select(l => (Selector: l, Pages: documents.Count(d => Text(d.QuerySelector(l)).Length > 0)))
            .Where(l => l.Pages > 0).OrderByDescending(l => l.Pages).ToList();
        if (landmarks.Count > 0 && landmarks[0].Pages >= needed)
        {
            return string.Join(", ", landmarks.Select(l => l.Selector));
        }

        // Text density: the smallest container holding most of the page's non-link text, named by id or tag.class.
        var dense = documents.Select(Densest).Where(s => s is not null).GroupBy(s => s!, StringComparer.Ordinal)
            .Select(g => (Selector: g.Key, Pages: g.Count())).OrderByDescending(g => g.Pages).ThenBy(g => g.Selector, StringComparer.Ordinal).FirstOrDefault();
        if (dense.Selector is not null && dense.Pages >= needed)
        {
            return string.Join(", ", [dense.Selector, .. landmarks.Select(l => l.Selector)]);
        }

        return HtmlPresets.Generic.Profile.MainRoot;
    }

    /// <summary>The selector of the deepest element holding at least 60 % of the body's non-link text, when it has an id or a class.</summary>
    private static string? Densest(IHtmlDocument document)
    {
        if (document.Body is not { } body)
        {
            return null;
        }

        var total = NonLinkText(body);
        if (total == 0)
        {
            return null;
        }

        IElement? best = null;
        foreach (var element in body.QuerySelectorAll("div, section"))
        {
            if (NonLinkText(element) >= total * RepeatShare && Name(element) is not null)
            {
                best = element; // document order: a later match inside an earlier one is deeper
            }
        }

        return best is null ? null : Name(best);
    }

    private static int NonLinkText(IElement element) =>
        Text(element).Length - element.QuerySelectorAll("a").Sum(a => Text(a).Length);

    /// <summary><c>#id</c> when the id is not generated-looking, else <c>tag.class</c> by the first class, else null.</summary>
    private static string? Name(IElement element)
    {
        if (element.Id is { Length: > 0 } id && SimpleName().IsMatch(id) && !id.Any(char.IsDigit))
        {
            return "#" + id;
        }

        return element.ClassList.FirstOrDefault(c => SimpleName().IsMatch(c)) is { } first ? $"{element.LocalName}.{first}" : null;
    }

    private static string? LearnBreadcrumb(List<IHtmlDocument> documents, int needed)
    {
        var labelled = documents.Select(d => d.QuerySelectorAll("[aria-label]")
                .FirstOrDefault(e => BreadcrumbLabels.Contains(e.GetAttribute("aria-label"), StringComparer.Ordinal)))
            .Where(e => e is not null)
            .GroupBy(e => $"{e!.LocalName}[aria-label=\"{e.GetAttribute("aria-label")}\"]", StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (labelled is not null && labelled.Count() >= needed)
        {
            return labelled.Key;
        }

        if (documents.Count(d => d.QuerySelectorAll("script[type='application/ld+json']").Any(s => s.TextContent.Contains("BreadcrumbList", StringComparison.Ordinal))) >= needed)
        {
            return null; // the extractor reads the BreadcrumbList itself
        }

        var named = documents.Select(d => d.QuerySelector("[class*=breadcrumb], [class*=Breadcrumb]"))
            .Where(e => e is not null)
            .Select(e => e!.ClassList.FirstOrDefault(c => c.Contains("breadcrumb", StringComparison.OrdinalIgnoreCase) && SimpleName().IsMatch(c)) is { } c
                ? $"{e.LocalName}.{c}" : null)
            .Where(s => s is not null).GroupBy(s => s!, StringComparer.Ordinal).OrderByDescending(g => g.Count()).FirstOrDefault();
        return named is not null && named.Count() >= needed ? named.Key : null;
    }

    private static IReadOnlyList<string> LearnLinkBlocks(List<IHtmlDocument> documents, string mainRoot)
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (Select(document, mainRoot) is not { } root)
            {
                continue;
            }

            var onPage = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in root.QuerySelectorAll("ul, ol, div, section, aside"))
            {
                var links = element.QuerySelectorAll("a");
                var text = Text(element).Length;
                if (links.Length >= MinLinks && text > 0 && links.Sum(a => Text(a).Length) >= text * MinLinkShare
                    && element.ClassList.FirstOrDefault(c => SimpleName().IsMatch(c)) is { } first)
                {
                    onPage.Add($"{element.LocalName}.{first}");
                }
            }

            foreach (var selector in onPage)
            {
                found[selector] = found.GetValueOrDefault(selector) + 1;
            }
        }

        var selectors = found.Where(f => f.Value >= 2).Select(f => f.Key).Order(StringComparer.Ordinal).ToList();
        // A list inside another kept list adds nothing.
        return [.. selectors.Where(s => !documents.Any(d => Select(d, mainRoot) is { } root && root.QuerySelectorAll(s)
            .Any(e => selectors.Any(o => o != s && e.ParentElement?.Closest(o) is not null)))).Take(50)];
    }

    private SiteProfileBoilerplate LearnBoilerplate(string host, List<IHtmlDocument> documents, SiteProfile profile, int needed)
    {
        var version = new HtmlProfileVersion(host, 0, profile);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            // Headings are left out: a repeated heading ("Kontakt") names a section of each page, it is not boilerplate.
            foreach (var text in extractor.Extract(document, version).Document.Blocks.Where(b => b.Kind != BlockKinds.Heading)
                         .Select(b => HtmlExtractor.Normalize(b.Text)).Distinct(StringComparer.Ordinal))
            {
                counts[text] = counts.GetValueOrDefault(text) + 1;
            }
        }

        var repeated = counts.Where(c => c.Value >= needed && c.Key.Length is > 0 and <= MaxPhraseLength && c.Key.Any(char.IsLetter))
            .Select(c => c.Key).Order(StringComparer.Ordinal).ToList();
        if (repeated.Count == 0 || documents.Count < 2)
        {
            return profile.Boilerplate;
        }

        var selectors = new List<string>(profile.Boilerplate.Selectors);
        var phrases = new List<string>(profile.Boilerplate.Phrases);
        foreach (var text in repeated)
        {
            if (BlockSelector(documents, profile.MainRoot, text, repeated) is { } selector)
            {
                if (!selectors.Contains(selector, StringComparer.Ordinal))
                {
                    selectors.Add(selector);
                }
            }
            else if (!phrases.Contains(text, StringComparer.Ordinal))
            {
                phrases.Add(text);
            }
        }

        return new SiteProfileBoilerplate { Selectors = [.. selectors.Take(100)], Phrases = [.. phrases.Take(100)] };
    }

    /// <summary>
    /// A <c>.class</c> that marks the repeated block <paramref name="text"/> on every page that has it and, inside the root,
    /// matches nothing but repeated blocks; null when there is none (the text is then a phrase).
    /// </summary>
    private static string? BlockSelector(List<IHtmlDocument> documents, string mainRoot, string text, List<string> repeated)
    {
        HashSet<string>? common = null;
        var roots = documents.Select(d => Select(d, mainRoot)).Where(r => r is not null).Select(r => r!).ToList();
        foreach (var root in roots)
        {
            var holder = root.QuerySelectorAll("*").Where(e => HtmlExtractor.Normalize(e.TextContent) == text)
                .FirstOrDefault(e => e.ParentElement is null || HtmlExtractor.Normalize(e.ParentElement.TextContent) != text);
            if (holder is null)
            {
                continue;
            }

            var classes = holder.ClassList.Where(c => SimpleName().IsMatch(c)).ToHashSet(StringComparer.Ordinal);
            common = common is null ? classes : [.. common.Intersect(classes, StringComparer.Ordinal)];
        }

        return common?.Order(StringComparer.Ordinal).Select(c => "." + c)
            .FirstOrDefault(s => roots.All(r => r.QuerySelectorAll(s).All(e => repeated.Contains(HtmlExtractor.Normalize(e.TextContent), StringComparer.Ordinal))));
    }

    private static string? LearnDate(IReadOnlyList<SiteProfileSampleInput> pages, List<IHtmlDocument> documents, string? seed)
    {
        // The pages that show their sitemap lastmod day, and the words before it.
        var dated = new List<(string Text, DateOnly Day, string[] Before)>();
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i].SitemapLastMod is not { } lastmod || documents[i].Body is not { } body)
            {
                continue;
            }

            var day = DateOnly.FromDateTime(lastmod.DateTime);
            var iso = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var text = HtmlExtractor.Normalize(body.TextContent);
            if (!text.Contains(iso, StringComparison.Ordinal))
            {
                continue;
            }

            // The label is read in the smallest element showing the date (its parent when it shows the date alone), so
            // text of neighbouring blocks never joins it.
            var holder = body.QuerySelectorAll("*").LastOrDefault(e => Text(e).Contains(iso, StringComparison.Ordinal)
                && !e.Children.Any(c => Text(c).Contains(iso, StringComparison.Ordinal))) ?? body;
            while (Text(holder).IndexOf(iso, StringComparison.Ordinal) is var at && at <= 0 && holder.ParentElement is { } parent && holder != body)
            {
                holder = parent;
            }

            var local = Text(holder);
            var position = local.IndexOf(iso, StringComparison.Ordinal);
            if (position > 0)
            {
                dated.Add((text, day, local[..position].Split(' ', StringSplitOptions.RemoveEmptyEntries).TakeLast(LabelWords).ToArray()));
            }
        }

        var needDated = Math.Max(2, (int)Math.Ceiling(dated.Count * RepeatShare));
        if (dated.Count < 2)
        {
            return seed;
        }

        if (seed is not null && dated.Count(d => DateBy(seed, d.Text) == d.Day) >= needDated)
        {
            return seed;
        }

        // The longest word run before the date shared by enough dated pages, with a letter in it.
        for (var words = LabelWords; words >= 1; words--)
        {
            var label = dated.Where(d => d.Before.Length >= words).Select(d => string.Join(' ', d.Before[^words..]))
                .GroupBy(l => l, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .FirstOrDefault(g => g.Count() >= needDated && g.Key.Any(char.IsLetter));
            if (label is not null)
            {
                return Escape(label.Key) + @" (?<d>\d{4}-\d{2}-\d{2})";
            }
        }

        return seed;
    }

    private static DateOnly? DateBy(string pattern, string text)
    {
        try
        {
            var match = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout).Match(text);
            return match.Success && DateOnly.TryParseExact(match.Groups["d"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : null;
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary><see cref="Regex.Escape"/> that keeps spaces as they are, so a label reads as written ("Sidan uppdaterades").</summary>
    private static string Escape(string label)
    {
        var escaped = new StringBuilder();
        foreach (var part in label.Split(' '))
        {
            if (escaped.Length > 0)
            {
                escaped.Append(' ');
            }

            escaped.Append(Regex.Escape(part));
        }

        return escaped.ToString();
    }

    private static Dictionary<(string Path, string Name), HashSet<string>> Parameters(Uri page, ReadOnlyMemory<byte> html)
    {
        using var stream = new MemoryStream(html.ToArray(), writable: false);
        using var document = new HtmlParser().ParseDocument(stream);
        var found = new Dictionary<(string, string), HashSet<string>>();
        foreach (var href in document.QuerySelectorAll("a[href], form[action]").Select(e => e.GetAttribute("href") ?? e.GetAttribute("action")))
        {
            if (href is null || !Uri.TryCreate(page, href, out var url) || !string.Equals(url.IdnHost, page.IdnHost, StringComparison.OrdinalIgnoreCase)
                || url.Query.Length < 2)
            {
                continue;
            }

            foreach (var pair in url.Query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=', StringComparison.Ordinal);
                var name = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
                if (name.Length == 0 || name.Any(char.IsWhiteSpace))
                {
                    continue;
                }

                var key = (url.AbsolutePath, name);
                if (!found.TryGetValue(key, out var values))
                {
                    found[key] = values = new HashSet<string>(StringComparer.Ordinal);
                }

                values.Add(eq < 0 ? string.Empty : pair[(eq + 1)..]);
            }
        }

        return found;
    }

    private static int Coverage(List<IHtmlDocument> documents, string selector) => documents.Count(d => Select(d, selector) is not null);

    private static IElement? Select(IHtmlDocument document, string selector)
    {
        try
        {
            return HtmlExtractor.Alternatives(selector).Select(document.QuerySelector).FirstOrDefault(e => e is not null);
        }
        catch (DomException)
        {
            return null;
        }
    }

    private static List<IElement> SelectAll(IHtmlDocument document, string selector)
    {
        try
        {
            return [.. document.QuerySelectorAll(selector)];
        }
        catch (DomException)
        {
            return [];
        }
    }

    private static string Text(IElement? element) => element is null ? string.Empty : HtmlExtractor.Normalize(element.TextContent);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_-]{0,80}$")]
    private static partial Regex SimpleName();
}
