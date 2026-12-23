using System.Text;
using Kalla.Answering.Chat;
using Kalla.Domain.Retrieval;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// Ordinary Swedish answers through the output filter (chat design §9.4): lists, tables, code, citations, links, e-mail addresses,
/// telephone numbers and law references come out as <c>Golden/chat/answer-filter.txt</c> has them, whole and streamed. With
/// <c>KALLA_UPDATE_GOLDEN=1</c> the file is written instead.
/// </summary>
public sealed class AnswerFilterGoldenTests
{
    private static readonly string[] Answers =
    [
        "Ja, du behöver bygglov för en altan som är högre än 1,8 meter [1]. Läs mer på [Bygglov för altan](https://www.umea.se/bygglov/altan) eller ring 090-16 10 00.",
        "Avgiften är 1 234 kr [2] och betalas mot faktura [1][2].\n\n**Så här gör du:**\n\n1. Fyll i ansökan på https://www.umea.se/ansokan.\n2. Bifoga en ritning (skala 1:100).\n3. Vänta på beslut; det tar högst 10 veckor [2].",
        "| Avgift | Belopp | Källa |\n|---|---:|---|\n| Bygglov, altan | 1 234 kr | [1] |\n| Anmälan, eldstad | 890 kr | [2] |\n\nBeloppen gäller 2026.",
        "| Sida | Adress |\n|---|---|\n| Bygglov | https://www.umea.se/bygglov |\n| Förskola | https://www.umea.se/forskola |",
        "Kontakta oss:\n\n- E-post: kontakt@umea.se\n- Telefon: 090-16 10 00\n- Webb: www.umea.se\n- Besök: Stadshuset, Skolgatan 31 A",
        "Enligt 9 kap. 2 § plan- och bygglagen (2010:900) krävs lov [1]. Se även 6 kap. 5 § första stycket 3 PBL.",
        "Öppettider\n==========\n\nMån–fre: kl. 08:00–16:30\nLör: stängt\n\n> Obs! Stängt på helgdagar.",
        "## Sophämtning\n\nTunnan töms *varannan* vecka [1]. Ställ ut den före kl. 06:00.\n\n### Avvikelser\n\n- Jul: se [avvikelser](https://www.umea.se/avfall/jul).\n- Påsk: som vanligt.",
        "Du kan ansöka på två sätt:\n\n* via e-tjänsten [Ansök om bygglov](https://www.umea.se/e-tjanster/bygglov)\n* på blankett – beställ den via kontakt@umea.se\n\nBehöver du hjälp? Ring kontaktcenter!",
        "Kör följande i terminalen:\n\n```bash\nls -la | grep \"umea\"\nexport A=1\n```\n\nSedan `cd ~/app` och `echo $HOME`.",
        "```json\n{\"namn\": \"Altan\", \"avgift\": 1234, \"rader\": [1, 2, 3]}\n```\n\nFältet `rader[0]` är den första raden.",
        "```python\nfor i in range(3):\n    print(lista[i])\n```",
        "Pris < 500 kr och > 100 kr. 5 < 10 & 3 > 2.",
        "Förskolan har plats för 45 barn (2 avdelningar) [2]. Kötiden är cirka 3–4 månader.",
        "Svar: ja.\n\n---\n\n*Senast uppdaterad 2026-12-01* [1]",
        "Det finns tre alternativ [1]:\n\n1. **Hyra** – 500 kr/dygn\n2. **Köpa** – 4 000 kr\n3. **Låna** – gratis på Fritidsbanken\n   - ta med legitimation\n   - max 14 dagar",
        "Se https://www.umea.se/bygglov, https://www.umea.se/avfall och www.umea.se/skola.",
        "(Läs mer: https://www.umea.se/bygglov)",
        "Umeå kommuns [startsida](https://www.umea.se/) har mer information. [Bygglovsenhetens](https://www.umea.se/bygglov) telefontid är kl. 9–11.",
        "~~Gammal avgift 900 kr~~ Ny avgift **1 100 kr** [2].",
        "- [x] Ansökan inskickad\n- [ ] Ritning bifogad\n- [ ] Avgift betald",
        "Formeln är $a^2 + b^2 = c^2$ och priset 20 $ per styck.",
        "Barnet får börja när det har fyllt 1 år [1]. Du ansöker tidigast 6 månader innan [1], senast 4 månader innan [2].",
        "\"Lov\" betyder tillstånd. ”Anmälan” räcker ibland [2].",
        "Skicka blanketten till:\n\nUmeå kommun\nBygglov\n901 84 Umeå\n\neller mejla kontakt@umea.se.",
        "**Avgifter** (kr):\n\n| Typ | 2025 | 2026 |\n|:--|--:|--:|\n| A | 100 | 110 |\n| B | 200 | 220 |",
        "Lagen (2010:900), förordningen (2011:338) och BBR 29 gäller. Se 10 kap. 23–34 §§ PBL [2].",
        "Kartan finns på https://www.umea.se/karta?lager=bygg&zoom=12#vy.",
        "Skolan ligger på Nygatan 12, 903 27 Umeå. GPS: 63.8258, 20.2630. Buss 1, 5 och 9.",
        "Tack för din fråga! 😊 Du hittar allt här: [Trygghet och säkerhet](https://www.umea.se/trygghet) 👍",
        "Hej!\n\nKötiden för förskola är:\n\n    2 till 4 månader\n\nMvh\nUmeå kommun",
        "Ansök senast den 15:e. Beslutet kommer inom 3 veckor (21 dagar)/i undantagsfall 5 veckor.",
        "1) Logga in med BankID\n2) Välj *Mina ärenden*\n3) Klicka på **Ny ansökan**\n\nFungerar det inte? Mejla support@umea.se eller ring 090-16 00 00 (vard. 8–17).",
        "Källor: [1] Altan, [2] Taxa.",
        "C:\\Program Files\\App och /var/log/app.log är sökvägarna. Använd `\\n` för radbrytning.",
        "Enligt taxan [Källa 2] är avgiften 1 234 kr.",
        "[Bygglov](https://www.umea.se/bygglov) | [Avfall](https://www.umea.se/avfall) | [Skola](https://www.umea.se/skola)",
        "Se [www.umea.se/bygglov](https://www.umea.se/bygglov) eller [kontakt@umea.se](mailto:kontakt@umea.se).",
        "Viktigt [1]: ansök i tid.\n[2]: se taxan.",
        "Bilden ![karta](https://www.umea.se/k.png) visar området.",
        "Ett exempel: `curl https://api.example.org/v1`.",
        "Mer info: https://www.riksdagen.se/pbl och [Boverket](https://www.boverket.se/).",
        "Adressen är <https://www.umea.se/bygglov>.",
        "Sidan https://www.umea.se/bygglov[1] och ”https://www.umea.se/avfall”.",
        "Boverkets e-post är registrator@boverket.se.",
        "```html\n<b>Hej</b>\n```",
        "Läs [sidan](https://www.umea.se \"Titel\").",
        "Kod: `a[7]` och text [7].",
    ];

    private static PromptSource Source(int number, string title, string url)
    {
        var citation = new Citation(Guid.Empty, title, null, url, null, "web", "page", "text/html", "sv", null);
        return new PromptSource(number, citation,
            [new RetrievedChunk(number, Guid.Empty, Guid.Empty, [], "text", title, null, null, 1, new ChunkScores(null, null, null, null, null, null), null, Guid.Empty, "c", "public", citation)]);
    }

    private static string Run(IEnumerable<string> deltas)
    {
        var transducer = new AnswerTransducer([Source(1, "Altan", "https://www.umea.se/altan"), Source(2, "Taxa", "https://www.umea.se/taxa")], ["umea.se", "*.umea.se"]);
        var pieces = deltas.SelectMany(transducer.Feed).ToList();
        pieces.AddRange(transducer.Flush());
        return string.Concat(pieces.OfType<AnswerPiece.Text>().Select(p => p.Content));
    }

    [Fact]
    public async Task Ordinary_answers_come_out_as_recorded_whole_and_streamed()
    {
        var shown = new StringBuilder();
        foreach (var answer in Answers)
        {
            var whole = Run([answer]);
            Run(answer.Select(c => c.ToString())).ShouldBe(whole);
            Run(answer.Chunk(5).Select(c => new string(c))).ShouldBe(whole);
            shown.Append(whole).Append("\n\n=====\n\n");
        }

        var file = Path.Combine(Path.GetDirectoryName(TestPostgres.RepositoryFile("Kalla.slnx"))!, "tests", "Kalla.Api.Tests", "Golden", "chat", "answer-filter.txt");
        if (Environment.GetEnvironmentVariable("KALLA_UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(file, shown.ToString(), TestContext.Current.CancellationToken);
        }

        shown.ToString().ShouldBe((await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n"));
    }
}
