using AngleSharp.Html.Parser;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// What counts as a sign-in page (connectors design §3.2, §5.3): <see cref="SignInPage"/> on invented pages, and on every web
/// page saved in the repository, where it must find none.
/// </summary>
public sealed class SignInPageTests
{
    private static readonly Uri Address = new("https://www.example.test/sida");

    private const string Form = """<form><label>Användarnamn <input name="u"></label><label>Lösenord <input type="password" name="p"></label><button>Logga in</button></form>""";

    public static TheoryData<string, string> SignInPages => new()
    {
        { "with main", SignInSite.SignInPage },
        { "without landmarks", $"<h1>Logga in</h1>{Form}<a href=\"/glomt\">Glömt lösenordet?</a>" },
        { "the form's heading below the logo", $"<div><a href=\"/\">Exempelnätet</a></div><div><h2>Välkommen</h2>{Form}</div>" },
        { "a long menu and footer around it", $"<header>{Words(60)}</header><nav>{Words(60)}</nav><div><h1>Logga in</h1>{Form}</div><footer>{Words(60)}</footer>" },
        { "one form around the whole page", $"<form id=\"aspnetForm\"><main><h1>Logga in</h1><input type=\"text\"><input type=\"Password\"></main></form>" },
        { "a script notice and a hidden dialog", $"<main><noscript>{Words(60)}</noscript><div hidden>{Words(60)}</div><h1>Sign in</h1>{Form}</main>" },
        { "a form that carries a SAML request", """<form method="post" action="https://id.example.test/"><input type="hidden" name="SAMLRequest" value="x"></form>""" },
    };

    public static TheoryData<string, string> OtherPages => new()
    {
        { "a sign-in box in the header", $"<header>{Form}</header><main><h1>Öppettider</h1><p>Vardagar 8 till 16.</p></main>" },
        { "a sign-in box in the top of a page without landmarks", $"<div class=\"top\">{Form}</div><h1>Öppettider</h1><p>Vardagar 8 till 16.</p>" },
        { "a sign-in box in a sidebar", $"<h1>Öppettider</h1><p>Vardagar 8 till 16.</p><aside>{Form}</aside>" },
        { "a sign-in box in a sidebar by its class", $"<h1>Öppettider</h1><p>Vardagar 8 till 16.</p><div class=\"col Sidebar\">{Form}</div>" },
        { "a sign-in box in a sidebar by its id", $"<h1>Öppettider</h1><p>Vardagar 8 till 16.</p><div id=\"sidebar\">{Form}</div>" },
        { "a sign-in box beside main", $"<main><h1>Öppettider</h1><p>Vardagar 8 till 16.</p></main><div>{Form}</div>" },
        { "a hidden sign-in dialog", $"<main><h1>Öppettider</h1><p>Vardagar 8 till 16.</p><div aria-hidden=\"true\">{Form}</div><dialog>{Form}</dialog><div style=\"color:red; display: none\">{Form}</div></main>" },
        { "one form around a whole page with a box in its header", $"<form id=\"aspnetForm\"><header><input type=\"password\"></header><div><h1>Öppettider</h1><p>Vardagar 8 till 16.</p></div></form>" },
        { "an article about signing in", $"<main><h1>Så loggar du in</h1><p>Ange användarnamn och lösenord och välj Logga in. {Words(60)}</p></main>" },
        { "a short article about signing in", "<main><h1>Så loggar du in</h1><p>Ange ditt lösenord och välj Logga in.</p></main>" },
        { "a short page with a search form", """<main><h1>Sök</h1><form action="/sok"><input type="search" name="q"><button>Sök</button></form></main>""" },
        { "a short page with a newsletter form", """<main><h1>Nyhetsbrev</h1><form><input type="email" name="e"><button>Prenumerera</button></form></main>""" },
        { "a page that helps to change the password", """<main><h1>Byt lösenord</h1><p>Välj ett nytt.</p><form><input type="password" name="old"><input type="password" name="new"></form></main>""" },
        { "a page to choose a new password", """<main><h1>Nytt lösenord</h1><form><input type="password" autocomplete="new-password"></form></main>""" },
        { "a booking page with a password field beside its text", $"<main><h1>Boka lokal</h1><p>{Words(40)}</p>{Form}</main>" },
        { "an empty shell", "<main id=\"app\"></main>" },
        { "no body text at all", "" },
    };

    [Theory]
    [MemberData(nameof(SignInPages))]
    public void A_page_with_a_password_field_and_little_else_is_a_sign_in_page(string name, string html) => Is(html).ShouldBeTrue(name);

    [Theory]
    [MemberData(nameof(OtherPages))]
    public void A_page_with_content_is_none(string name, string html) => Is(html).ShouldBeFalse(name);

    [Fact]
    public void The_limit_is_the_words_of_the_main_part()
    {
        Is($"<main><p>{Words(SignInPage.MinWords - 1)}</p>{Form}</main>").ShouldBeTrue();
        Is($"<main><p>{Words(SignInPage.MinWords)}</p>{Form}</main>").ShouldBeFalse();
    }

    [Theory]
    [InlineData("https://id.example.test/sso?SAMLRequest=abc&RelayState=x", true)]
    [InlineData("https://id.example.test/authorize?client_id=a&response_type=code&redirect_uri=https%3A%2F%2Fwww.example.test%2F", true)]
    [InlineData("https://id.example.test/ls/?wa=wsignin1.0&wtrealm=urn:x", true)]
    [InlineData("https://www.example.test/login", false)]
    [InlineData("https://www.example.test/sok?q=SAMLRequest&client_id=1", false)]
    public void An_address_that_is_a_sign_in_request_answers_with_a_sign_in_page(string url, bool expected)
    {
        using var document = new HtmlParser().ParseDocument("<main id=\"app\"></main>");

        SignInPage.Is(document, new Uri(url)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://id.example.test/ui/start", true)]
    [InlineData("https://www.example.test/ui/start", false)]
    public void A_page_of_another_host_reached_by_a_sign_in_request_is_a_sign_in_page(string final, bool expected)
    {
        using var document = new HtmlParser().ParseDocument("<main id=\"app\"></main>");
        Uri[] hops = [Address, new("https://id.example.test/sso?SAMLRequest=abc")];

        // Back at the page's own host, the page that answers decides.
        SignInPage.Is(document, new Uri(final), hops).ShouldBe(expected);
    }

    [Fact]
    public void No_saved_page_of_the_repository_is_taken_for_a_sign_in_page()
    {
        string[] roots = [Path.Combine(Fixtures.Root, "tests", "fixtures"), Path.Combine(Fixtures.Root, "tests", "e2e", "fixture-site"),
            Path.Combine(Fixtures.Root, "tests", "Kalla.Mcp.Evenemang.Tests", "Fixtures"), Path.Combine(Fixtures.Root, "tests", "spikes")];
        var files = roots.SelectMany(r => Directory.EnumerateFiles(r, "*.html", SearchOption.AllDirectories)).ToList();
        files.Count(f => f.StartsWith(Fixtures.Umea, StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(20);
        files.Count.ShouldBeGreaterThanOrEqualTo(45);

        files.Where(f => Is(File.ReadAllText(f))).ShouldBeEmpty();
    }

    [Fact]
    public void A_saved_page_with_a_sign_in_box_put_in_its_header_is_still_its_content()
    {
        var pages = Directory.GetFiles(Path.Combine(Fixtures.Umea, "pages"), "*.html");
        foreach (var page in pages)
        {
            using var document = new HtmlParser().ParseDocument(File.ReadAllText(page));
            var top = document.CreateElement("div");
            top.InnerHtml = Form;
            document.Body!.Prepend(top);

            SignInPage.Is(document, Address).ShouldBeFalse(Path.GetFileName(page));
        }
    }

    private static bool Is(string html)
    {
        using var document = new HtmlParser().ParseDocument(html);
        return SignInPage.Is(document, Address);
    }

    private static string Words(int count) => string.Join(' ', Enumerable.Repeat("ord", count));
}
