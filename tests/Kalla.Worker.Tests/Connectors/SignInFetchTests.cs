using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Robots;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// A sign-in in the way of the crawler's own requests (connectors design §5.1, §8.3): a robots.txt answered with a
/// sign-in page counts as unreachable, any other web page as no rules, and one with rules is read whatever its type; and what the browser sent for one
/// host, its cookies, keys and body, never follows a redirect to another.
/// </summary>
public sealed class SignInFetchTests
{
    /// <summary>The one page of a site built by JavaScript.</summary>
    private const string CatchAll = "<!doctype html><html><head><title>Appen</title></head><body><div id=\"app\"></div></body></html>";

    private const string Rules = "User-agent: *\nDisallow: /privat/\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> SignInAtRobots => new()
    {
        { "the form at its own address", "" },
        { "the form, sent as text/plain", "" },
        { "a redirect to the form", "/in" },
        { "a redirect to another host's page", "other" },
        { "a redirect to a sign-in request", "/authorize?client_id=a&response_type=code&redirect_uri=x" },
    };

    [Theory]
    [MemberData(nameof(SignInAtRobots))]
    public async Task A_robots_txt_that_is_a_sign_in_page_is_unreachable_and_never_a_robots_disallow(string how, string redirect)
    {
        TestSite? self = null;
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/robots.txt", () => redirect.Length == 0 ? Results.Text(SignInSite.SignInPage, how.EndsWith("plain", StringComparison.Ordinal) ? "text/plain" : "text/html")
                : Results.Redirect(redirect == "other" ? $"http://{TestSite.SecureHost}:{self!.Port}/app" : redirect));
            app.MapGet("/in", () => Results.Text(SignInSite.SignInPage, "text/html"));
            app.MapGet("/authorize", () => Results.Text(CatchAll, "text/html"));
            app.MapGet("/app", () => Results.Text(CatchAll, "text/html"));
        });
        self = site;
        await using var path = site.Fetch();

        var entry = await path.Robots.GetAsync(site.Url("/"), Asker.NoSource, Ct);

        entry.Status.ShouldBe(RobotsStatus.Unreachable, how);
        entry.Rules.IsAllowed(site.Url("/")).ShouldBeFalse();
        // robots.disallow would propose a listed page for deletion.
        (await path.Robots.CheckAsync(site.Url("/"), Asker.NoSource, Ct)).ShouldBe("robots.unreachable");
    }

    [Theory]
    [InlineData(TestSite.Host, "www." + TestSite.Host)]
    [InlineData(TestSite.Host, TestSite.Host)]
    public async Task A_site_that_answers_every_address_with_one_page_has_no_rules(string asked, string answers)
    {
        TestSite? self = null;
        await using var site = await TestSite.StartAsync(app => app.MapFallback("{*path}", (HttpContext context) =>
            context.Request.Host.Host != answers ? Results.Redirect($"http://{answers}:{self!.Port}{context.Request.Path}") : Results.Text(CatchAll, "text/html")));
        self = site;
        await using var path = site.Fetch(dns: site.Resolver().Add(answers, "127.0.0.1"), render: RenderTestKit.Options());
        var url = new Uri($"http://{asked}:{site.Port}/data");

        (await path.Robots.GetAsync(url, Asker.NoSource, Ct)).Status.ShouldBe(RobotsStatus.Ok);
        (await path.Robots.CheckAsync(url, Asker.NoSource, Ct)).ShouldBeNull();
        // A rendered page's request for data from such a host is let through.
        (await Page(site, path).FetchAsync(new RenderSubrequest("GET", url, [], null, "fetch"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
    }

    [Theory]
    [InlineData(Rules, "text/html", false)]
    [InlineData("<html><body>\n" + Rules + "</body></html>", "text/html", false)]
    [InlineData("# <b>inga regler</b>\n", "text/html", true)]
    [InlineData("", "text/html", true)]
    public async Task A_robots_txt_sent_as_html_that_holds_rules_or_nothing_is_read_as_before(string body, string type, bool allowed)
    {
        await using var site = await TestSite.StartAsync(app => app.MapGet("/robots.txt", () => Results.Text(body, type)));
        await using var path = site.Fetch();

        (await path.Robots.GetAsync(site.Url("/"), Asker.NoSource, Ct)).Status.ShouldBe(RobotsStatus.Ok);
        (await path.Robots.CheckAsync(site.Url("/privat/x"), Asker.NoSource, Ct)).ShouldBe(allowed ? null : "robots.disallow");
        (await path.Robots.CheckAsync(site.Url("/x"), Asker.NoSource, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task What_belongs_to_a_host_does_not_follow_a_rendered_pages_request_to_another_host()
    {
        await using var site = await StartAsync();
        await using var path = site.Fetch(render: RenderTestKit.Options());
        var page = Page(site, path);
        KeyValuePair<string, string>[] headers =
        [
            new("cookie", "session=1"), new("authorization", "Bearer x"), new("x-api-key", "k"), new("x-csrf-token", "t"), new("if-none-match", "\"v1\""),
            new("referer", site.Url("/sida?nyckel=1").AbsoluteUri), new("accept", "application/json"), new("accept-language", "sv"), new("origin", "http://site.test"),
        ];

        var other = await page.FetchAsync(new RenderSubrequest("GET", site.Url("/till-annan"), headers, null, "fetch"), Ct);
        (other.Kind, Encoding.UTF8.GetString(other.Body)).ShouldBe((RenderResponseKind.Fetched, "data"));
        site.Requests["/till-annan"].Cookie.ToString().ShouldBe("session=1");
        var sent = site.Requests["/data?p=1"];
        foreach (var name in new[] { "cookie", "authorization", "x-api-key", "x-csrf-token", "if-none-match", "referer" })
        {
            sent.ContainsKey(name).ShouldBeFalse(name);
        }

        (sent.Accept.ToString(), sent.AcceptLanguage.ToString(), sent.Origin.ToString()).ShouldBe(("application/json", "sv", "http://site.test"));
        other.Headers.ShouldNotContainKey("set-cookie", "the other host's cookie would be kept for the first");

        // Back at the first host they stay dropped; a redirect on the same host keeps them.
        (await page.FetchAsync(new RenderSubrequest("GET", site.Url("/runt"), headers, null, "fetch"), Ct)).Status.ShouldBe(200);
        site.Requests["/data?p=2"].ContainsKey("cookie").ShouldBeFalse();
        var same = await page.FetchAsync(new RenderSubrequest("GET", site.Url("/till-samma"), headers, null, "fetch"), Ct);
        site.Requests["/data?p=3"].Cookie.ToString().ShouldBe("session=1");
        same.Headers["set-cookie"].ShouldStartWith("other=1");
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_body_is_never_sent_on_to_another_host(int status)
    {
        await using var site = await StartAsync();
        await using var path = site.Fetch(render: RenderTestKit.Options());
        var page = Page(site, path);

        var posted = await page.FetchAsync(new RenderSubrequest("POST", site.Url($"/post/{status}/annan"), [], "losenord=1"u8.ToArray(), "fetch"), Ct);

        posted.Kind.ShouldBe(RenderResponseKind.Refused);
        site.Requests.Keys.ShouldNotContain("/data?p=4");
        // On the same host it is.
        var kept = await page.FetchAsync(new RenderSubrequest("POST", site.Url($"/post/{status}/samma"), [], "losenord=1"u8.ToArray(), "fetch"), Ct);
        Encoding.UTF8.GetString(kept.Body).ShouldBe("losenord=1");
    }

    private static Task<TestSite> StartAsync()
    {
        TestSite? site = null;
        string Other(string path) => $"http://{TestSite.SecureHost}:{site!.Port}{path}";
        return Started();

        async Task<TestSite> Started() => site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/till-annan", () => Results.Redirect(Other("/data?p=1")));
            app.MapGet("/runt", () => Results.Redirect(Other("/tillbaka")));
            app.MapGet("/tillbaka", () => Results.Redirect(site!.Url("/data?p=2").AbsoluteUri));
            app.MapGet("/till-samma", () => Results.Redirect("/data?p=3"));
            app.MapMethods("/post/{status:int}/{host}", ["POST"], (int status, string host) =>
                Results.Redirect(host == "samma" ? "/data?p=5" : Other("/data?p=4"), permanent: status == 308, preserveMethod: true));
            app.MapMethods("/data", ["GET", "POST"], async (HttpContext context) =>
            {
                context.Response.Headers.SetCookie = "other=1; Path=/";
                var body = await new StreamReader(context.Request.Body).ReadToEndAsync(context.RequestAborted);
                return Results.Text(body.Length == 0 ? "data" : body);
            });
        });
    }

    private static RenderFetcher Page(TestSite site, FetchPath path) =>
        path.RenderFetchers.For(new RenderPage(site.Url("/"), Asker.NoSource, "public", Guid.NewGuid(), path.Robots.For(Asker.NoSource), RenderTestKit.Options().Limits())
        {
            LeasedHost = site.Url("/").Authority,
        });
}
