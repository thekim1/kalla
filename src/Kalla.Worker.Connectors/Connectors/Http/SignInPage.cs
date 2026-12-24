using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Kalla.Pipelines.Sources;

namespace Kalla.Worker.Connectors.Http;

/// <summary>What a fetched page is to the crawler (<see cref="SignInPage.KindAsync"/>).</summary>
public enum PageKind
{
    /// <summary>A page with text of its own.</summary>
    Text,

    /// <summary>A page without text in its main part: nothing says what it is (a page built by JavaScript looks so).</summary>
    Empty,

    /// <summary>A sign-in page.</summary>
    SignIn,
}

/// <summary>
/// Whether an HTML answer is a sign-in page instead of the page that was asked for (connectors design §3.2, §5.3): one rule for
/// every fetched page, raw or rendered. A page stored by mistake replaces good content, and a page taken for a sign-in page by
/// mistake is never read, so the rule asks for all of its signs and lets a doubtful page through:
/// <list type="bullet">
/// <item>one visible password field (two are a form that changes or registers a password, so is <c>autocomplete=new-password</c>);</item>
/// <item>the field stands in the page's main part: in <c>main</c> when there is one; else outside <c>header</c>, <c>nav</c>,
/// <c>footer</c>, <c>aside</c> and an element whose class or id is <c>sidebar</c>; and never before the page's first <c>h1</c>, where a box in the page's top would be;</item>
/// <item>the main part holds fewer than <see cref="MinWords"/> words besides the labels and buttons.</item>
/// </list>
/// A form that carries a SAML request, and a page that answered at the address of a sign-in request (SAML, OpenID Connect,
/// WS-Federation), are sign-in pages by their protocol. What it misses: a page that asks for the user name first or shows
/// only buttons to other ways of signing in (an e-identification), a sign-in page
/// with much text around the form, and, without a browser, one built by JavaScript.
/// </summary>
public static partial class SignInPage
{
    public const string Reason = "http.sign_in_page";

    /// <summary>A main part with this many words is a page with a password field in it, not a sign-in page.</summary>
    public const int MinWords = 40;

    /// <summary>Not seen by a visitor, or no text of the page.</summary>
    private const string Hidden =
        "script, style, noscript, template, svg, iframe, object, nav, [role=navigation], [hidden], [aria-hidden=true], dialog, [role=dialog], [aria-modal=true]";

    private const string Chrome = "header, footer, aside, [role=banner], [role=contentinfo], [role=complementary], [class~=sidebar i], [id=sidebar i]";

    /// <summary>The form's own words.</summary>
    private const string FormText = "label, legend, button, select, textarea, option";

    /// <param name="document">The page as parsed; not changed.</param>
    /// <param name="url">The address that answered, after redirects.</param>
    public static bool Is(IHtmlDocument document, Uri url)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(url);
        if (IsSignInRequest(url))
        {
            return true;
        }

        // Most pages have neither, and cost no copy.
        if (!document.QuerySelectorAll("input").Any(i => IsPassword(i) || IsSamlRequest(i)))
        {
            return false;
        }

        if (Main(document) is not { } main || Words(main) >= MinWords)
        {
            return false;
        }

        var inputs = main.QuerySelectorAll("input").ToList();
        if (inputs.Any(IsSamlRequest))
        {
            return true;
        }

        return inputs.Where(IsPassword).ToList() is [var password]
            && !string.Equals(password.GetAttribute("autocomplete")?.Trim(), "new-password", StringComparison.OrdinalIgnoreCase)
            && !(main.QuerySelector("h1") is { } heading && password.CompareDocumentPosition(heading).HasFlag(DocumentPositions.Following));
    }

    /// <summary>
    /// As above, with the addresses <paramref name="redirects"/> that led to <paramref name="url"/>, the first the page asked for:
    /// a sign-in request among them, too, when they ended at another host than the page's. Back at the page's own host, the page decides.
    /// </summary>
    public static bool Is(IHtmlDocument document, Uri url, IReadOnlyList<Uri> redirects)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(redirects);
        return Is(document, url)
            || (redirects.Count > 0 && !string.Equals(redirects[0].IdnHost, url.IdnHost, StringComparison.OrdinalIgnoreCase) && redirects.Any(IsSignInRequest));
    }

    /// <summary>
    /// What a fetched HTML page is; <paramref name="before"/> is the page that led to it by a redirect outside the fetch, null for none.
    /// </summary>
    public static async Task<PageKind> KindAsync(HttpFetchResult.Ok page, Uri? before, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        await using var stream = page.Body.OpenRead();
        using var document = await new HtmlParser().ParseDocumentAsync(stream, cancellationToken);
        return Is(document, page.FinalUrl, before is null ? page.Redirects : [before, .. page.Redirects]) ? PageKind.SignIn
            : Main(document) is not { } main || Words(main) == 0 ? PageKind.Empty
            : PageKind.Text;
    }

    /// <summary>An address that is itself a request to sign in: SAML's redirect binding, OpenID Connect's authorization request or WS-Federation's.</summary>
    public static bool IsSignInRequest(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = pair.Split('=', 2);
            query[name[0]] = name.Length == 2 ? name[1] : string.Empty;
        }

        return query.ContainsKey("SAMLRequest")
            || (query.ContainsKey("client_id") && query.ContainsKey("response_type") && query.ContainsKey("redirect_uri"))
            || (query.TryGetValue("wa", out var action) && action.Equals("wsignin1.0", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A copy of the page's main part as the extraction keeps it: every <c>main</c> when the page has one, else the body without
    /// the page's own header, footer and sidebars; what a visitor does not see is gone from it.
    /// </summary>
    private static IElement? Main(IHtmlDocument document)
    {
        if (document.Body?.Clone(deep: true) is not IElement body)
        {
            return null;
        }

        Remove(body, Hidden);
        foreach (var element in body.QuerySelectorAll("[style]").Where(e => HiddenByStyle().IsMatch(e.GetAttribute("style")!)).ToList())
        {
            element.Remove();
        }

        var mains = body.QuerySelectorAll("main, [role=main]");
        if (mains.Length == 1)
        {
            return mains[0];
        }

        if (mains.Length == 0)
        {
            // An article's own header is part of its text.
            foreach (var element in body.QuerySelectorAll(Chrome).Where(e => e.Closest("article, section") is null).ToList())
            {
                element.Remove();
            }
        }

        return body;
    }

    /// <summary>Runs of letters and digits in the element's text, the form's labels and buttons left out.</summary>
    private static int Words(IElement main)
    {
        var text = (IElement)main.Clone(deep: true);
        Remove(text, FormText);
        // Text of neighbouring elements is not one word.
        return text.Descendants<IText>().Sum(t => Word().Count(t.Data));
    }

    private static void Remove(IElement root, string selector)
    {
        foreach (var element in root.QuerySelectorAll(selector).ToList())
        {
            element.Remove();
        }
    }

    private static bool IsPassword(IElement input) => string.Equals(input.GetAttribute("type")?.Trim(), "password", StringComparison.OrdinalIgnoreCase);

    private static bool IsSamlRequest(IElement input) => string.Equals(input.GetAttribute("name"), "SAMLRequest", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"(?:^|;)\s*(?:display\s*:\s*none|visibility\s*:\s*hidden)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HiddenByStyle();
}

/// <summary>
/// The outcomes that say a site asks for a sign-in, or may (connectors design §3.2, §5.4): a sign-in page, 401 or 403, a
/// temporary redirect out of the scope, a sign-on that ends in a loop (it wants a cookie), a redirect from https to http, and a
/// page the crawler may not ask for: robots.txt of a redirect's target, the egress guard, or a host reserved for another source
/// (<see cref="HostRefusals"/>). The page is neither gone nor
/// seen: its document is kept, its last good links lead on, and the failure counts towards <c>persistent-failure</c>, but not a reserved host's,
/// which says nothing of the page (<see cref="Counts"/>).
/// </summary>
public static class SignInWall
{
    public const string OutOfScope = "redirect.out_of_scope";

    /// <summary>
    /// The one list: a run item's outcome and reason, separated by <c>|</c>, a trailing <c>%</c> for any end. The reconcile
    /// reads it as SQL <c>LIKE</c> patterns. A URL its own robots.txt refuses is <c>skipped</c>, not <c>blocked</c>, and no wall.
    /// </summary>
    public const string Items = "failed " + SignInPage.Reason + "|failed http.401|failed http.403|failed " + HttpFetcher.RedirectCookieRequired
        + "|failed " + HttpFetcher.RedirectLimit + "|skipped " + OutOfScope + "|blocked " + HttpFetcher.RedirectDowngrade + "|blocked robots.%|blocked egress.%|skipped host.%";

    /// <summary>The items of <see cref="Items"/> that count towards no deletion, as an SQL <c>LIKE</c> pattern of the reason.</summary>
    public const string NotCounted = "host.%";

    private static readonly string[] Patterns = Items.Split('|');

    /// <summary>Whether <paramref name="outcome"/> is a wall that counts as one more failure of the page.</summary>
    public static bool Counts(FetchOutcome outcome) => Is(outcome) && !(outcome is FetchOutcome.Skipped { Reason: var reason } && HostRefusals.Is(reason));

    public static bool Is(FetchOutcome outcome)
    {
        var item = outcome switch
        {
            FetchOutcome.Failed failed => "failed " + failed.Reason,
            FetchOutcome.Skipped skipped => "skipped " + skipped.Reason,
            FetchOutcome.Refused { Outcome: RunItemOutcome.Blocked } refused => "blocked " + refused.Reason,
            _ => null,
        };
        return item is not null && Patterns.Any(p => p.EndsWith('%') ? item.StartsWith(p[..^1], StringComparison.Ordinal) : string.Equals(item, p, StringComparison.Ordinal));
    }
}
