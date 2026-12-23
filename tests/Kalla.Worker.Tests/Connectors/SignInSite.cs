using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>How a page of <see cref="SignInSite"/> answers once it asks for a sign-in.</summary>
public enum WallKind
{
    /// <summary>200 with the sign-in form at the page's own address.</summary>
    Form,

    /// <summary>302 to a sign-in page on the same site, within a crawl's scope.</summary>
    Inside,

    /// <summary>302 to a sign-in page on another host.</summary>
    OtherHost,

    /// <summary>200 with a <c>meta</c> refresh to the other host's sign-in page.</summary>
    MetaRefresh,

    /// <summary>301 to a sign-in page on another host.</summary>
    Permanent,

    /// <summary>301 to a sign-in page of the same site that the default excludes keep out of a crawl.</summary>
    PermanentExcluded,

    /// <summary>302 to a page of another host that its robots.txt does not allow.</summary>
    RobotsForbidden,

    /// <summary>200 with a form that sends itself to the identity provider (SAML's POST binding).</summary>
    SamlPost,

    /// <summary>403 at the page's own address.</summary>
    Forbidden,

    /// <summary>A redirect to the page itself with a cookie: a sign-on that wants a session.</summary>
    CookieLoop,

    /// <summary>A redirect to the page itself without a cookie.</summary>
    Loop,

    /// <summary>302 to an address on the organisation's own network, which the crawler may not reach.</summary>
    PrivateAddress,

    /// <summary>302 from https to a sign-in page over http, as a proxy that ends TLS gives.</summary>
    Downgrade,

    /// <summary>500: no wall, a lasting fault.</summary>
    ServerError,
}

/// <summary>
/// An invented website that starts to need a sign-in: <c>site.test</c>, whose start page links to the pages <c>/{section}/a</c> of
/// <see cref="Sections"/>, each of which leads to its <c>/{section}/c</c>, with <c>/{section}/s</c> and <c>/{section}/z</c> on their
/// own, and the sign-in host <c>secure.test</c> on the same port. Over https the site itself answers at <c>secure.test</c>. <see cref="Walls"/> says which paths ask
/// for a sign-in and how; every page sends an <c>ETag</c> and answers a request that names it with a 304.
/// </summary>
internal sealed class SignInSite(string tag) : IAsyncDisposable
{
    /// <summary>A sign-in page: a heading, a sentence of help and the form.</summary>
    public const string SignInPage = """
        <!doctype html><html lang="sv"><head><title>Logga in</title></head><body>
        <header><a href="/">Exempelnätet</a></header>
        <main><h1>Logga in</h1><p>Logga in med ditt vanliga konto. Problem att logga in? Kontakta supporten.</p>
        <form method="post" action="/konto/in"><label for="u">Användarnamn</label><input id="u" name="u">
        <label for="p">Lösenord</label><input id="p" name="p" type="password"><button>Logga in</button>
        <a href="/konto/glomt">Glömt lösenordet?</a></form></main>
        <footer>Exempelnätet</footer></body></html>
        """;

    private const string SamlPage = """
        <!doctype html><html><head><title>Vidare</title></head><body onload="document.forms[0].submit()">
        <form method="post" action="https://id.example.test/saml"><input type="hidden" name="SAMLRequest" value="PHNhbWw+">
        <input type="hidden" name="RelayState" value="x"><noscript><button>Fortsätt</button></noscript></form></body></html>
        """;

    private TestSite? _site;

    public ConcurrentDictionary<string, WallKind> Walls { get; } = new(StringComparer.Ordinal);

    /// <summary>The sections the start page links to.</summary>
    public IReadOnlyList<string> Sections { get; set; } = ["p"];

    /// <summary>Pages that answer 404 (gone) or 301 to an ordinary page of another host (moved).</summary>
    public ConcurrentDictionary<string, bool> Gone { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, bool> Moved { get; } = new(StringComparer.Ordinal);

    /// <summary>The paths <c>/sitemap.xml</c> lists; null for no sitemap.</summary>
    public IReadOnlyList<string>? Sitemap { get; set; }

    /// <summary>What <c>site.test</c> answers for robots.txt (HTML); null for a 404.</summary>
    public string? RobotsHtml { get; set; }

    /// <summary>Where <c>/start</c> and <c>/start2</c> redirect to while it has no wall; null for a 404.</summary>
    public string? Alias { get; set; }

    /// <summary>Every request as <c>host path if-none-match</c>.</summary>
    public ConcurrentQueue<string> Hits { get; } = new();

    public TestSite Site => _site ?? throw new InvalidOperationException("Not started.");

    public Uri Url(string path) => Site.Url(path);

    public static async Task<SignInSite> StartAsync()
    {
        var site = new SignInSite(Guid.NewGuid().ToString("N"));
        site._site = await TestSite.StartAsync(app => app.MapFallback("{*path}", (HttpContext context) => site.Answer(context)));
        return site;
    }

    public async ValueTask DisposeAsync()
    {
        if (_site is not null)
        {
            await _site.DisposeAsync();
        }
    }

    /// <summary>The links of an existing page; null for a path that has none.</summary>
    private string? Links(string path)
    {
        if (path == "/")
        {
            return string.Concat(Sections.Select(s => $"<a href=\"/{s}/a\">{s}</a> "));
        }

        return path.Trim('/').Split('/') is not [var section, var page] || !Sections.Contains(section) ? null
            : page == "a" ? $"<a href=\"/{section}/c\">C</a>"
            : page is "c" or "s" or "z" ? string.Empty
            : null;
    }

    private IResult Answer(HttpContext context)
    {
        var path = context.Request.Path.Value!;
        var sent = context.Request.Headers.IfNoneMatch.ToString();
        Hits.Enqueue($"{context.Request.Host.Host} {path} {sent}".TrimEnd());
        if (context.Request.Host.Host != TestSite.Host && !context.Request.IsHttps)
        {
            return path switch
            {
                "/robots.txt" => Results.Text("User-agent: *\nDisallow: /stangt/"),
                "/ny" => EngineKit.Html(EngineKit.Page("flyttad " + tag)),
                _ => EngineKit.Html(SignInPage),
            };
        }

        var other = $"http://{TestSite.SecureHost}:{Site.Port}";
        if (path == "/robots.txt")
        {
            return RobotsHtml is { } html ? EngineKit.Html(html) : Results.NotFound();
        }

        if (path == "/sitemap.xml" && Sitemap is { } listed)
        {
            return Results.Text("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">"
                + string.Concat(listed.Select(p => $"<url><loc>{Url(p).AbsoluteUri}</loc><lastmod>2026-01-02</lastmod></url>")) + "</urlset>", "application/xml");
        }

        if (path is "/konto/in" or "/login")
        {
            return EngineKit.Html(SignInPage);
        }

        var links = path is "/start" or "/start2" && Alias is not null ? string.Empty : Links(path);
        if (Gone.ContainsKey(path) || links is null)
        {
            return Results.NotFound();
        }

        if (Moved.ContainsKey(path))
        {
            return Results.Redirect(other + "/ny", permanent: true);
        }

        if (Walls.TryGetValue(path, out var wall))
        {
            if (wall == WallKind.CookieLoop)
            {
                context.Response.Headers.SetCookie = "session=1; Path=/";
            }

            return wall switch
            {
                WallKind.CookieLoop or WallKind.Loop => Results.Redirect(path),
                WallKind.PrivateAddress => Results.Redirect("http://10.0.0.9/in"),
                WallKind.Downgrade => Results.Redirect(other + "/in"),
                WallKind.ServerError => Results.StatusCode(StatusCodes.Status500InternalServerError),
                WallKind.Form => EngineKit.Html(SignInPage),
                WallKind.Inside => Results.Redirect("/konto/in"),
                WallKind.OtherHost => Results.Redirect(other + "/in?back=" + Uri.EscapeDataString(path)),
                WallKind.RobotsForbidden => Results.Redirect(other + "/stangt/in"),
                WallKind.MetaRefresh => EngineKit.Html($"<html><head><meta http-equiv=\"refresh\" content=\"0;url={other}/in\"></head><body></body></html>"),
                WallKind.Permanent => Results.Redirect(other + "/in", permanent: true),
                WallKind.PermanentExcluded => Results.Redirect("/login", permanent: true),
                WallKind.SamlPost => EngineKit.Html(SamlPage),
                WallKind.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
                _ => throw new InvalidOperationException(wall.ToString()),
            };
        }

        if (path is "/start" or "/start2")
        {
            return Results.Redirect(Alias!);
        }

        var etag = $"\"{tag}{path}\"";
        if (sent == etag)
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        context.Response.Headers.ETag = etag;
        return EngineKit.Html(EngineKit.Page($"sidan {path} {tag}", links));
    }
}
