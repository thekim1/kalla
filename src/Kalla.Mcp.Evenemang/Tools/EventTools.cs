using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Hosting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Evenemang.Tools;

/// <summary>
/// The holiday calendar's tool (tools design §8.6): read-only, idempotent and closed-world. It reads the source's copy in
/// memory and nothing else; its arguments go nowhere but into the search, and into no log.
/// </summary>
[McpServerToolType]
public sealed class EventTools(IEventSource source, EventClock clock, IOptions<EventOptions> options)
{
    public const string Unavailable = "Lovkalendern kan inte läsas just nu. Hänvisa till sidan Händer på lovet på skola.umea.se.";
    public const string PeriodAndDates = "Ange antingen period eller from och to, inte båda.";
    public const string ToBeforeFrom = "Sista dagen (to) ligger före den första (from).";
    public const string NoWord = "Sökordet behöver minst en bokstav eller siffra.";

    [McpServerTool(Name = "search_events", Title = "Sök i lovkalendern", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(EventSearchResult))]
    [Description("Söker bland lovaktiviteterna i Umeå kommuns lovkalender: datum, veckodag, tid, kategori, om det är gratis " +
                 "och länk. Använd när någon frågar vad som händer under ett skollov, till exempel idag, på lördag eller i " +
                 "helgen. Kalendern gäller bara lovaktiviteter, inte alla evenemang i Umeå. Åldrar står i texten, inte i ett " +
                 "eget fält.")]
    public CallToolResult SearchEvents(
        [Description("Vilka dagar som ska sökas. En veckodag är nästa sådan dag, idag inräknad. helgen är lördag och söndag " +
                     "denna vecka. alla är hela kalendern. Utelämna när from eller to anges; utan datum gäller sju_dagar.")]
        EventPeriod? period = null,
        [Description("Första dagen, ÅÅÅÅ-MM-DD.")]
        DateOnly? from = null,
        [Description("Sista dagen, ÅÅÅÅ-MM-DD. Utelämna för en enda dag.")]
        DateOnly? to = null,
        [Description("Bara aktiviteter i kategorin. Utelämna för alla.")]
        EventCategory? category = null,
        [Description("Sant för att bara få aktiviteter som är gratis.")]
        bool only_free = false,
        [Description("Ett eller två ord som ska finnas i namnet eller texten, till exempel skridskor. Utelämna ålder, dag och pris.")]
        [StringLength(100, MinimumLength = 2)]
        string? query = null,
        [Description("Högst så många aktiviteter.")]
        [Range(1, 15)]
        int limit = 8)
    {
        if (period is not null && (from ?? to) is not null)
        {
            return ToolResults.Error(PeriodAndDates);
        }

        if (to < from)
        {
            return ToolResults.Error(ToBeforeFrom);
        }

        string[] words = query is null ? [] : [.. EventText.Words(query)];
        if (query is not null && words.Length == 0)
        {
            return ToolResults.Error(NoWord);
        }

        var now = clock.Now;
        if (source.Current is not { } catalogue || !catalogue.IsUsable(now))
        {
            return ToolResults.Error(Unavailable);
        }

        // One of the two dates alone is that single day.
        DayRange? days = (from ?? to) is { } first ? new DayRange(first, to ?? first) : null;
        return EventResults.Fit(EventSearch.Run(catalogue, new EventQuery(period, days, category, only_free, words, limit), now, options.Value.SourceUrl));
    }
}
