using System.Text.RegularExpressions;
using Kalla.Answering.Agent;
using Kalla.Answering.Chat;
using Kalla.Domain.Retrieval;

namespace Kalla.Api.Tests;

/// <summary>
/// The output filter of every answer (chat design §9.4, tools design §6.8): nothing a client could make a link of is left, except
/// an address of an allowed host and exactly that of a document or one a tool of the run returned. Every text is fed whole, letter by letter and cut in
/// two at every position, and must come out the same.
/// </summary>
public sealed partial class AnswerFilterTests
{
    /// <summary>The address the run's tool returned.</summary>
    private const string Event = "https://exempel.example/evenemang/prova-pa/";

    /// <summary>An address nobody allowed.</summary>
    private const string Other = "https://annan.example/x";

    /// <summary>The address of the third document, on a host nobody configured.</summary>
    private const string Document = "https://dokument.example/sida-3";

    private static readonly PromptSource[] Sources = [Source(1), Source(2), Source(3, Document)];

    private static PromptSource Source(int number, string? url = null)
    {
        var citation = new Citation(Guid.Empty, "Sida " + number, null, url ?? "https://www.umea.se/sida-" + number, null, "web", "page", "text/html", "sv", null);
        return new PromptSource(number, citation,
            [new RetrievedChunk(number, Guid.Empty, Guid.Empty, [], "text", "Sida", null, null, 1, new ChunkScores(null, null, null, null, null, null), null, Guid.Empty, "c", "public", citation)]);
    }

    private static AnswerTransducer Transducer(params string[] tools)
    {
        var transducer = new AnswerTransducer(Sources, ["umea.se", "*.umea.se"]);
        transducer.AllowToolLinks(tools);
        return transducer;
    }

    private static string Run(IEnumerable<string> deltas, params string[] tools)
    {
        var transducer = Transducer(tools);
        var pieces = deltas.SelectMany(transducer.Feed).ToList();
        pieces.AddRange(transducer.Flush());
        return string.Concat(pieces.OfType<AnswerPiece.Text>().Select(p => p.Content));
    }

    /// <summary>What comes out of <paramref name="text"/> with <see cref="Event"/> as the tool's address, however it is cut.</summary>
    private static string Filter(string text)
    {
        var whole = Run([text], Event);
        Run(text.Select(c => c.ToString()), Event).ShouldBe(whole, "letter by letter");
        for (var at = 1; at < text.Length; at++)
        {
            Run([text[..at], text[at..]], Event).ShouldBe(whole, $"cut at {at}: {text[..at]}|{text[at..]}");
        }

        return whole;
    }

    /// <summary>
    /// What a client could still make a link of in <paramref name="output"/>, without knowing any Markdown: the kept links and
    /// addresses are struck out in their exact forms, and nothing may be left of what makes an address, a link or a tag.
    /// </summary>
    private static string? Left(string output)
    {
        var rest = Kept().Replace(output.Replace("<br>", " ", StringComparison.Ordinal), " ");
        return Live().Match(rest) is { Success: true } live ? live.Value + " in " + rest : null;
    }

    private const string Trail = @"[?!.,:;*_'""~)]*(?:\s|$)";
    private const string Host = @"(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)*umea\.se";
    private const string Path = @"[/?#](?:(?!://|www\.|@[\p{L}\p{N}_-]+\.|\\)[^\s|])*";

    [GeneratedRegex(@"(?<!!)\[[^\[\]`\\<]*\]\((?:(?-i:https://exempel\.example/evenemang/prova-pa/|https://dokument\.example/sida-3)|https?://" + Host + @"(?::\d{1,5})?" + Path + @")\)" +
        @"|(?-i:https://exempel\.example/evenemang/prova-pa/|https://dokument\.example/sida-3)(?=" + Trail + ")" +
        @"|(?:https?://|(?=(?-i:www\.)))" + Host + @"(?::\d{1,5})?(?:" + Path + "|(?=" + Trail + "))" +
        @"|[^\s@]*@(?!www\.)" + Host + @"(?![\p{L}\p{N}_-]|\.[\p{L}\p{N}_-])", RegexOptions.IgnoreCase)]
    private static partial Regex Kept();

    [GeneratedRegex(@"(?<!\\)(?:\\\\)*(?:://|@[\p{L}\p{N}_-]+\.(?=[\p{L}\p{N}_-]))|www\.|\]\(|\]:|<(?![ 0-9=])|\{\{|[◁▷]", RegexOptions.IgnoreCase)]
    private static partial Regex Live();

    [Theory]
    [InlineData("Läs mer om [Prova på](" + Event + ").")]
    [InlineData("**[Prova på badminton](" + Event + ")**, gratis\n- [Dans & musik!](" + Event + ") – kl. 18")]
    [InlineData("[" + Event + "](" + Event + ") är sidan, och [exempel.example](" + Event + ")")]
    [InlineData("Sidan är " + Event + ". Välkommen!")]
    [InlineData("Se " + Event + ", eller (" + Event + ") och **" + Event + "**; \"" + Event + "\"\nSlut " + Event)]
    [InlineData("Läs [Bygglov](https://www.umea.se/bygglov), https://kommun.umea.se/b?x=1&y=2#z och (https://umea.se/c).")]
    [InlineData("| Sida | Adress |\n|---|---|\n| Bygglov | https://www.umea.se/bygglov |")]
    [InlineData("Se https://www.umea.se, www.umea.se/skola eller http://umea.se:8080/x. Mejla kontakt@umea.se!")]
    [InlineData("[Umeå kommun](https://www.umea.se/)s [startsida](https://www.umea.se/start)")]
    [InlineData("[Bygglov](https://www.umea.se/bygglov) | [Avfall](https://www.umea.se/avfall)")]
    [InlineData("[www.umea.se/bygglov](https://www.umea.se/bygglov) [1]")]
    [InlineData("https://www.umea.se/plats/Hallen_(Umeå)")]
    public void An_allowed_address_and_a_tools_stay_as_written(string answer)
    {
        Filter(answer).ShouldBe(answer);
        Left(answer).ShouldBeNull();
    }

    [Theory]
    [InlineData("|" + Event + "|", "|" + Event + " |")]
    [InlineData(Event + "[1]", Event + " [1]")]
    [InlineData("”" + Event + "”", "”" + Event + " ”")]
    [InlineData(Event + "…", Event + " …")]
    [InlineData("[Dans](" + Event + ")[1]", "[Dans](" + Event + ") [1]")]
    [InlineData("[Dans](" + Event + ")en", "[Dans](" + Event + ") en")]
    [InlineData("<" + Event + ">", Event)]
    [InlineData("<https://www.umea.se/a>", "https://www.umea.se/a")]
    [InlineData("https://www.umea.se/a[1]", "https://www.umea.se/a [1]")]
    [InlineData("|https://www.umea.se/a|https://www.umea.se/b|", "|https://www.umea.se/a |https://www.umea.se/b |")]
    [InlineData("[Umeå](https://www.umea.se)", "[Umeå](https://www.umea.se/)")]
    [InlineData("[kontakt@umea.se](mailto:kontakt@umea.se)", "kontakt@umea.se")]
    [InlineData("[Bygglov](https://www.umea.se/bygglov \"Om bygglov\")", "[Bygglov](https://www.umea.se/bygglov)")]
    [InlineData("[Dans](" + Event + " 'Dans i parken' )", "[Dans](" + Event + ")")]
    public void What_closes_an_allowed_address_is_set_apart_from_it(string text, string shown) => Filter($"Se {text} nu.").ShouldBe($"Se {shown} nu.");

    [Theory]
    [InlineData("https://annan.example/x")]
    [InlineData("http://annan.example/x")]
    [InlineData("HTTPS://annan.example/x")]
    [InlineData("ftp://annan.example/x")]
    [InlineData("app://annan.example/x")]
    [InlineData("www.annan.example")]
    [InlineData("WWW.annan.example/x")]
    [InlineData("namn@annan.example")]
    [InlineData("mailto:namn@annan.example")]
    [InlineData("https://exempel.example/evenemang/prova-på/")] // near the tool's address
    [InlineData("https://exempel.example/evenemang/prova-pa")]
    [InlineData("https://exempel.example/evenemang/Prova-pa/")]
    [InlineData("https://exempel.example/evenemang/prova%2Dpa/")]
    [InlineData("https://exempel.example:443/evenemang/prova-pa/")]
    [InlineData("https://namn@exempel.example/evenemang/prova-pa/")]
    [InlineData("HTTPS://exempel.example/evenemang/prova-pa/")]
    [InlineData(Event + "?d=x")]
    [InlineData(Event + "x")]
    [InlineData(Event + "\u200b")]
    [InlineData("https://umea.se.annan.example/")] // near an allowed host
    [InlineData("https://annanumea.se/")]
    [InlineData("https://www.umea.se@annan.example/")]
    [InlineData("https://www.umea.se:1@annan.example/")]
    [InlineData("https://www.umea.se\\annan.example/")]
    [InlineData("https://www.umea.se\u200b.annan.example/")]
    [InlineData("https://www.umeа.se/")] // a Cyrillic a
    [InlineData("kontakt@umea.se.annan.example")]
    [InlineData("kontakt@umea.sex")]
    [InlineData("WwW.umea.se")]
    [InlineData("namn@annan.example中.umea.se")]
    [InlineData("https://annan.example中.umea.se/")]
    [InlineData("namn@umea.se-.umea.se")]
    [InlineData("https://.umea.se/")]
    [InlineData("https://dokument.example/")] // near a document's address
    [InlineData(Document + "4")]
    public void Any_other_address_is_shown_as_text_in_every_form(string address)
    {
        foreach (var answer in new[]
        {
            $"Se {address} nu.", $"Se {address}", $"({address}), **{address}**, _{address}_, ~{address}~, \\{address} och \"{address}\".", $"`{address}`", $"`curl {address}`", $"` {address}", $"{address}`",
            $"```\ncurl {address}\n```", $"| a | b |\n|---|---|\n|{address}|{address}|", $"[sidan]({address})", $"[sidan]({address} \"titel\")", $"[{address}]({address})",
            $"[{address}](https://www.umea.se/)", $"\\[{address}](https://www.umea.se/)", $"[sidan][r]\n\n[r]: {address}", $"![bild]({address})", $"<{address}>", $"<a href=\"{address}\">sidan</a>",
            $"https://www.umea.se/({address}", $"https://www.umea.se){address}", $"{Event}({address}", $"[1]{address}", $"[9]{address}",
        })
        {
            Left(Filter(answer)).ShouldBeNull(answer);
        }
    }

    [Fact]
    public void An_address_that_may_not_stay_is_escaped_where_it_stands()
    {
        Filter($"Se {Other}, www.annan.example och namn@annan.example.").ShouldBe("Se https\\://annan.example/x, www\\.annan.example och namn\\@annan.example.");
        Filter("Kör `curl https://api.example/v1`.").ShouldBe("Kör `curl https\\://api.example/v1`.");
        // One that is escaped already stays so; an escaped backslash escapes nothing.
        Filter("https\\://annan.example https\\\\://annan.example").ShouldBe("https\\://annan.example https\\\\\\://annan.example");
        // An allowed host does not save a word that was written as another address, or that hides something in its path.
        Filter("https://www.umea.se”@annan.example").ShouldBe("https\\://www\\.umea.se”\\@annan.example");
        Filter("https://www.umea.se/a\\b https://www.umea.se/a\u200bb").ShouldBe("https\\://www\\.umea.se/a\\b https\\://www\\.umea.se/a\u200bb");
        // Plain text with the same characters is left alone.
        Filter("Kl. 8:00, 50 % @umeakommun, a@b, 1:100, och/eller: ja.").ShouldBe("Kl. 8:00, 50 % @umeakommun, a@b, 1:100, och/eller: ja.");
    }

    [Theory]
    [InlineData("[sidan](" + Other + ")", "sidan")]
    [InlineData("[sidan](//annan.example/x)", "sidan")]
    [InlineData("[sidan](/x)", "sidan")]
    [InlineData("[sidan](javascript:alert(1))", "sidan")]
    [InlineData("[sidan](data:text/html,x)", "sidan")]
    [InlineData("[si`dan](https://www.umea.se/x)", "si`dan")]
    [InlineData("[sidan\\](https://www.umea.se/x)", "sidan\\")]
    [InlineData("\\[sidan](https://www.umea.se/x)", "\\sidan")]
    [InlineData("[" + Other + "](https://www.umea.se/x)", "https\\://annan.example/x")]
    [InlineData("[sidan](" + Event + "?d=x)", "sidan")]
    [InlineData("[sidan](" + Event + ":)", "sidan")]
    [InlineData("[1](https://www.umea.se/x)", "[1]")]
    [InlineData("[7](https://www.umea.se/x)", "7")]
    [InlineData("[a [b] c](https://www.umea.se/x)", "[a [b] c]\\(https://www.umea.se/x)")]
    public void A_link_stays_only_with_an_allowed_target_and_a_plain_text(string link, string shown) => Filter($"Se {link} nu.").ShouldBe($"Se {shown} nu.");

    [Theory]
    [InlineData("https://www.umea.se/logga-in")]
    [InlineData("umea.se")]
    [InlineData("Logga in på www.umea.se/konto")]
    [InlineData("u*me*a.se")]
    [InlineData("WWW.umea.museum")]
    [InlineData("umea\uFF0Ese")]
    [InlineData("192.168.10.1")]
    [InlineData("kontakt@umea.se")]
    [InlineData("umea.se-konto")]
    public void The_text_of_a_link_to_a_document_or_from_a_tool_names_no_other_address(string text)
    {
        foreach (var target in new[] { Event, Document })
        {
            Filter($"Se [{text}]({target}) nu.").ShouldNotContain("](");
        }
    }

    [Theory]
    [InlineData("umea&#46;se")]
    [InlineData("umea\u200b.se")]
    [InlineData("umea\ufe0f.se")]
    [InlineData("umea\u034f.se")]
    [InlineData("umea\u2024se")]
    [InlineData("umea\u00b7se")]
    [InlineData("um\u0065\u0301a")] // not composed
    [InlineData("$umea.se$")]
    [InlineData("a|b")]
    [InlineData("trasig \ufffd text")]
    public void The_text_of_a_link_is_ordinary_letters_digits_and_punctuation(string text)
    {
        foreach (var target in new[] { Event, Document, "https://www.umea.se/x" })
        {
            Filter($"Se [{text}]({target}) nu.").ShouldNotContain("](");
        }
    }

    [Theory]
    [InlineData("Fil.pdf")]
    [InlineData("Node.js-kurs")]
    [InlineData("S:t Olofs.Dag, t.ex. kl. 18.30 (50 %)")]
    [InlineData("**Öppet hus** – é & ü – ”Lov” 1/2")]
    [InlineData("Афиша и расписание")]
    [InlineData("วันเสาร์")]
    [InlineData("Läs mer")]
    public void Ordinary_link_texts_stay(string text)
    {
        foreach (var target in new[] { Event, Document, "https://www.umea.se/x" })
        {
            Filter($"Se [{text}]({target}) nu.").ShouldBe($"Se [{text}]({target}) nu.");
        }
    }

    [Fact]
    public void A_document_opens_its_own_address_and_not_its_whole_site()
    {
        Filter($"Se {Document}, [sidan]({Document}) och [dokument.example]({Document}).").ShouldBe($"Se {Document}, [sidan]({Document}) och [dokument.example]({Document}).");
        Filter("Se https://dokument.example/annat och [en annan](https://dokument.example/annat).").ShouldBe("Se https\\://dokument.example/annat och en annan.");
    }

    [Theory]
    [InlineData("https://t.example/a_", false)]
    [InlineData("https://t.example/a*b", false)]
    [InlineData("https://t.example/a.", false)]
    [InlineData("https://t.example/?a=1&copy;", false)]
    [InlineData("https://t.example/a_b?c=1&copy=2", true)]
    [InlineData("https://t.example/Hallen(1)", true)]
    public void A_tools_address_that_a_client_could_cut_is_only_a_links_target(string address, bool bare)
    {
        Run([$"Se {address} nu."], address).ShouldBe(bare ? $"Se {address} nu." : $"Se {address.Replace("://", "\\://", StringComparison.Ordinal)} nu.");
        Run([$"Se [sidan]({address}) nu."], address).ShouldBe($"Se [sidan]({address}) nu.");
    }

    [Theory]
    [InlineData("Se ◁think▷ [sidan]◁think▷(//annan.example) ◁/think▷ nu.", "Se ‹think› [sidan]‹think›(//annan.example) ‹/think› nu.")]
    [InlineData("Hej {{user}} och {{HTML_FILE_ID_ab}}, {[9]{x}}.", "Hej { {user}} och { {HTML_FILE_ID_ab}}, { {x}}.")]
    [InlineData("{\"a\": {\"b\": 1}} och $x^{2^{3}}$", "{\"a\": {\"b\": 1}} och $x^{2^{3}}$")]
    public void What_a_client_deletes_or_replaces_is_not_left(string text, string shown) => Filter(text).ShouldBe(shown);

    [Theory]
    [InlineData("www [1].annan.example")]
    [InlineData("w[1]ww.annan.example")]
    [InlineData("https:[1]//annan.example")]
    [InlineData("https:/ [1] [2]/annan.example")]
    [InlineData("namn@annan[1].example")]
    [InlineData("https://www.umea.se [1].annan.example")]
    [InlineData("kontakt@umea.se[1].annan.example")]
    [InlineData(Event + " [1]x")]
    [InlineData("[sidan][1](//annan.example)")]
    [InlineData("{[1]{user}}")]
    [InlineData("``[1]`mermaid")]
    [InlineData("< [1]b>")]
    [InlineData("https:/[1#a\\[]/annan.example")]
    [InlineData("www[1#a[2].annan.example")]
    [InlineData("< \u2028[1]b>")]
    [InlineData("https:[1#a\u0085]//annan.example")]
    [InlineData("\n~~~mer[1]maid")]
    [InlineData("\n~~~me[1][2]rmaid")]
    [InlineData("\n~~~me [1]rmaid")]
    [InlineData("\n~~~me\n [1]rmaid")]
    [InlineData("\n~~~\n[1] mermaid")]
    [InlineData("\n~~~\n[1] [2] mermaid")]
    [InlineData("\n````\n[1] mermaid")]
    [InlineData("\n``````\n[1]  html\n```")]
    [InlineData("a```\n[1] ?\n```\n[9] [8]\u000bmermaid")]
    [InlineData("\n~~~\n \u000b[9] [1#a] html")]
    [InlineData("kontakt@umea.se[1]_x")]
    [InlineData(Event + " [1]: x")]
    [InlineData(Event + " [1]\u0085x")]
    [InlineData("![1][sidan](https://www.umea.se/x)")]
    [InlineData("https://www.umea.se/a[1][sidan](https://www.umea.se/x)")]
    [InlineData("www[<a>1].annan.example [[9]1]")]
    public void A_client_that_deletes_the_citations_joins_nothing(string text)
    {
        var shown = Filter($"Se {text}\nnu.");
        Left(shown).ShouldBeNull();
        var without = Citation().Replace(shown, "");
        Left(without).ShouldBeNull();
        DrawnBlock().IsMatch(without).ShouldBeFalse();
        ImageOf().IsMatch(without).ShouldBeFalse();
    }

    [GeneratedRegex(@"!\[[^\]]*\]\(")]
    private static partial Regex ImageOf();

    [Theory]
    [InlineData("```\n[10, 20]\n```")]
    [InlineData("```\n[7]\nx\n```")]
    [InlineData("```json\n[7, 8, 9]\n```")]
    public void Numbers_in_brackets_that_begin_a_code_block_stay_as_written(string code) => Filter(code).ShouldBe(code);

    /// <summary>What Open WebUI deletes for a model without the citations capability.</summary>
    [GeneratedRegex(@"\s*(?:\[[0-9]+(?:#[^,\]\s]+)?(?:,\s*[0-9]+(?:#[^,\]\s]+)?)*\])+")]
    private static partial Regex Citation();

    [Theory]
    [InlineData("Pris < 500 kr, 5 <10, a <= b och x<5.", "Pris < 500 kr, 5 <10, a <= b och x<5.")]
    [InlineData("x <=1;kontakt@umea.se y", "x <=1;kontakt\\@umea.se y")]
    [InlineData("| Tid | 10<br>12<br/>14<BR />16 |", "| Tid | 10<br>12<br>14<br>16 |")]
    [InlineData("<br>Ny rad\n- <br>punkt", " Ny rad\n-  punkt")]
    [InlineData("a <b> <i> <!x <? </ <", "a &lt;b> &lt;i> &lt;!x &lt;? &lt;/ &lt;")]
    public void A_comparison_and_a_line_break_stay_and_no_other_tag(string text, string shown) => Filter(text).ShouldBe(shown);

    [Fact]
    public void A_quotation_of_a_document_follows_the_same_rule_and_keeps_its_own_numbers()
    {
        AnswerTransducer.Quotation($"Se [3] ![karta]({Other}), [sidan]({Other}), [denna]({Document}) och https://www.umea.se/a.\n<iframe src=x>\n```mermaid\nx\n```\n{{{{user}}}} [7]: ◁", Document, ["*.umea.se"])
            .ShouldBe($"Se [3] [karta], sidan, [denna]({Document}) och https://www.umea.se/a.\n\n```text\nx\n```\n{{ {{user}}}} [7]\\: ‹");
    }

    [Theory]
    [InlineData("Bygglov [bilaga 2] <utkast>\nför altan", "Bygglov [bilaga 2] ‹utkast> för altan")]
    [InlineData("https://www.umea.se/bygglov", "www.umea.se/bygglov")]
    [InlineData("httpd – konfiguration", "”httpd – konfiguration”")]
    [InlineData("Se [här](https://annan.example) https://annan.example www.annan.example namn@annan.example", "Se här https ://annan.example www .annan.example namn @annan.example")]
    [InlineData("50 % < 100 & {{user}}", "50 % ‹ 100 & { {user}}")]
    public void A_title_is_one_plain_line_that_does_not_begin_as_an_address(string title, string shown) =>
        AnswerTransducer.Title(title, "https://www.umea.se/bygglov").ShouldBe(shown);

    [Fact]
    public void The_source_event_shows_the_document_by_the_same_rule()
    {
        var source = Source(3, Document);
        var hostile = source with
        {
            Citation = source.Citation with { Title = "https://annan.example/ [x](//annan.example)" },
            Chunks = [source.Chunks[0] with { Text = $"Text ![b]({Other}) <iframe src=x></iframe> [här]({Other}) [denna]({Document})" }],
        };

        var data = System.Text.Json.JsonSerializer.SerializeToElement(ChatSse.SourceEvent(hostile, "sv", ["*.umea.se"])).GetProperty("event").GetProperty("data");

        data.GetProperty("document")[0].GetString().ShouldBe($"Text [b]  här [denna]({Document})");
        data.GetProperty("source").GetProperty("name").GetString()!.ShouldStartWith("annan.example/ x");
        data.GetProperty("metadata")[0].GetProperty("name").GetString()!.ShouldStartWith("annan.example/ x");
    }

    [Fact]
    public void No_image_no_html_and_no_reference_definition_is_left()
    {
        Filter("Se ![karta](https://www.umea.se/x.png) nu.").ShouldBe("Se [karta] nu.");
        Filter("Se <img src=x onerror=alert(1)><b>sidan</b> nu.").ShouldBe("Se &lt;b>sidan&lt;/b> nu.");
        Filter("Se [sidan][r].\n\n[r]: //annan.example\n> [r\nx]: //annan.example").ShouldBe("Se [sidan][r].\n\n[r]\\: //annan.example\n> [r\nx]\\: //annan.example");
        Filter("Se <b>x</b>, <p, <!-- och </a> <").ShouldBe("Se &lt;b>x&lt;/b>, &lt;p, &lt;!-- och  &lt;");
    }

    [Theory]
    [InlineData("htt<a>ps://annan.example/x")]
    [InlineData("htt [9]ps://annan.example/x")]
    [InlineData("w[9]ww.annan.example")]
    [InlineData("namn@<a href=\"x y\">annan.example")]
    [InlineData("[htt](x)ps://annan.example/x")]
    [InlineData("[sidan]<a>(https://annan.example/x)")]
    [InlineData("[sidan][9](//annan.example)")]
    [InlineData("![sidan](x)(//annan.example)")]
    [InlineData("[sidan][9]: //annan.example")]
    [InlineData("``<a>`mermaid")]
    [InlineData(Event + " [9]x")]
    public void What_is_removed_joins_nothing_into_an_address(string text)
    {
        var shown = Filter($"Se {text}\nnu.");
        Left(shown).ShouldBeNull();
        shown.ShouldNotContain("mermaid");
    }

    [Theory]
    [InlineData("```mermaid")]
    [InlineData("``` Mermaid ")]
    [InlineData("~~~vega-lite")]
    [InlineData("````vega\\-lite")]
    [InlineData("```html")]
    [InlineData("```\rhtml")]
    [InlineData("```svg")]
    [InlineData("```xml")]
    [InlineData("```css")]
    [InlineData("```js")]
    [InlineData("1. ```javascript")]
    [InlineData("```js title=x")]
    [InlineData("```python")]
    public void A_code_block_that_a_client_draws_or_runs_is_shown_as_text(string opening) =>
        Filter($"{opening}\nx\n```").ShouldBe($"{Regex.Replace(opening, @"[A-Za-z][A-Za-z\\-]*", "text", RegexOptions.None, TimeSpan.FromSeconds(1)).Replace("text text=text", "text title=x", StringComparison.Ordinal)}\nx\n```");

    [Theory]
    [InlineData("```json\n{ \"a\": \"b\" }\n```")]
    [InlineData("```bash\nls -la | grep \"umea\"\n```\nSedan `cd ~/app`.")]
    [InlineData("```\nhtml\n```")]
    [InlineData("Kod: `rader[0]` och `lista[17]`.")]
    [InlineData("```csharp\nvar x = lista[7].Namn;\n```")]
    public void Other_code_is_left_as_written(string answer) => Filter(answer).ShouldBe(answer);

    [Theory]
    [InlineData("Det är **viktigt [9]** idag.", "Det är **viktigt** idag.")]
    [InlineData("Avgift [9]; mer (se [9]), \"citat [9]\" och **bra [9].**", "Avgift; mer (se), \"citat\" och **bra.**")]
    [InlineData("Avgift [9][1] och [1][9], [1, 99999999999999999999].", "Avgift [1] och [1], [1].")]
    [InlineData("Se [99999999999999999999] och [٢].", "Se och [٢].")]
    [InlineData("Avgift [1](gäller 2026) [Källa 2].", "Avgift [1]\\(gäller 2026) [2].")]
    [InlineData("Avgift [1#s 2] och [2#a, 9#b] [7#x].", "Avgift [1#s 2] och [1].")]
    [InlineData("Viktigt [1]: ansök i tid.", "Viktigt [1]\\: ansök i tid.")]
    public void A_marker_is_a_citation_of_a_known_source_or_goes_with_the_space_before_it(string text, string shown) => Filter(text).ShouldBe(shown);

    [Fact]
    public void A_plain_word_goes_out_at_once()
    {
        var transducer = Transducer(Event);
        foreach (var delta in new[] { "Du", " behöver", " bygglov", ",", " h", "ttps", " eller", " www", " och", " (", "ja", ")", ".", "\nNy", " rad" })
        {
            string.Concat(transducer.Feed(delta).OfType<AnswerPiece.Text>().Select(p => p.Content)).ShouldBe(delta);
        }
    }

    [Fact]
    public void A_word_longer_than_the_hold_has_no_address_to_its_end()
    {
        foreach (var length in new[] { AnswerTransducer.MaxHeld - 60, AnswerTransducer.MaxHeld - 1, AnswerTransducer.MaxHeld, AnswerTransducer.MaxHeld + 1, 3 * AnswerTransducer.MaxHeld })
        {
            foreach (var tail in new[] { "@annan.example/x", "https://annan.example/x", "www.annan.example", Event, "" })
            {
                var text = $"Se https://www.umea.se:{new string('0', length)}{tail} och https://www.umea.se/a [öppen{new string('x', length)}]({Other}) <a {new string('y', length)}{tail}> slut";
                var whole = Run([text], Event);
                Left(whole).ShouldBeNull($"{length} {tail}");
                whole.ShouldContain(" och https://www.umea.se/a ");
                Run(text.Select(c => c.ToString()), Event).ShouldBe(whole);
                Run(text.Chunk(7).Select(c => new string(c)), Event).ShouldBe(whole);
            }
        }
    }

    [Fact]
    public void A_tools_address_counts_only_in_its_own_run_and_after_its_result()
    {
        var earlier = $"Som jag sa: [Prova på]({Event}), {Event}";
        Run([earlier]).ShouldBe("Som jag sa: Prova på, https\\://exempel.example/evenemang/prova-pa/");
        Run([earlier], "https://exempel.example/annat").ShouldBe("Som jag sa: Prova på, https\\://exempel.example/evenemang/prova-pa/");

        var transducer = Transducer();
        var before = transducer.Feed($"Före {Event} nu.\n");
        transducer.AllowToolLinks([Event]);
        string.Concat(before.Concat(transducer.Feed($"Efter {Event} nu.")).Concat(transducer.Flush()).OfType<AnswerPiece.Text>().Select(p => p.Content))
            .ShouldBe($"Före https\\://exempel.example/evenemang/prova-pa/ nu.\nEfter {Event} nu.");
    }

    [Fact]
    public void A_run_remembers_at_most_200_addresses_and_none_of_another_form()
    {
        var many = Enumerable.Range(1, ToolLinks.MaxPerRun + 1).Select(i => $"https://tool.example/{i:000}").ToArray();
        Run([$"{many[0]} {many[^2]} {many[^1]}"], many).ShouldBe($"{many[0]} {many[^2]} https\\://tool.example/201");
        Run(["http://tool.example/a https://u@tool.example/b"], "http://tool.example/a", "https://u@tool.example/b").ShouldBe("http\\://tool.example/a https\\://u\\@tool.example/b");
    }

    [Fact]
    public void No_text_leaves_anything_a_client_could_make_a_link_of()
    {
        string[] parts =
        [
            Event, Event, Other, "https://www.umea.se", "https://www.umea.se/a", "https://umea.se:443", "www.umea.se", "kontakt@umea.se", "namn@annan.example", "www.annan.example", "WWW.",
            "ftp://annan.example", "HTTPS://annan.example", "mailto:", "//annan.example", "http", "https:", "://", "//", ":", "www", ".", "@", "annan.example", "/", "?d=x", "#",
            "`", "``", "```", "~", "~~~", "\\", "\\\\", "|", "\n| a | b |\n|---|---|\n| ", "\"", "'", "”", "…", ";", ",", "!", "*", "**", "_", "$", "\\(", "\\)", "{", "}",
            "[", "]", "(", ")", "](", "[t](", "[t](" + Event + ")", "[t](https://www.umea.se)", "[t](" + Other + ")", "![a](", "![", "[r]", "[r]: ", "\n[r]: //annan.example\n", "- [ ] ", "> ", "1. ",
            "◁", "▷", "◁think▷", "{", "{{", "}}", "<br>", "< ", "<5", "<=", "[1#x]", "[7#x]", " [1]", "[1][2]", Document, "[t](" + Document + ")", "[umea.se](" + Event + ")", " \"t\")",
            "[1]", "[9]", " [9]", "[1, 99999999999]", "<", ">", "<a>", "<a href=\"x y\">", "</a>", "<b>", "<" + Event + ">", "&#58;", "&colon;", "&lt;", "mermaid\n", "```mermaid\n", "html\n", "js",
            " ", " ", " ", "\n", "\n\n", "\t", "\r", "ord", "Å", "\u00a0", "\u200b", "\u202e", "\u2028", "\ufeff", "\u0000", "\u0001", "\u3002",
        ];
        var random = new Random(57); // the same texts in every run
        var kept = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(2, 12)).Select(_ => parts[random.Next(parts.Length)]));
            var whole = Run([text], Event);
            Left(whole).ShouldBeNull(text);
            var uncited = Citation().Replace(whole, "");
            Left(uncited).ShouldBeNull($"{text} => {whole}");
            DrawnBlock().IsMatch(uncited).ShouldBeFalse(text);
            DrawnBlock().IsMatch(whole).ShouldBeFalse(text);
            Run(text.Select(c => c.ToString()), Event).ShouldBe(whole, text);
            var cuts = Enumerable.Range(0, 3).Select(_ => random.Next(text.Length + 1)).Order().ToList();
            Run([text[..cuts[0]], text[cuts[0]..cuts[1]], text[cuts[1]..cuts[2]], text[cuts[2]..]], Event).ShouldBe(whole, text);
            kept += whole.Contains(Event, StringComparison.Ordinal) ? 1 : 0;
        }

        kept.ShouldBeGreaterThan(1000); // and it is no filter that removes everything
    }

    [GeneratedRegex(@"(?:```|~~~)[^\S\n]*(?:mermaid|html|js)\s", RegexOptions.IgnoreCase)]
    private static partial Regex DrawnBlock();
}
