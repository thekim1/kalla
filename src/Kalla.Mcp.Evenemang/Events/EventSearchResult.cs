using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Kalla.Mcp.Evenemang.Events;

[JsonConverter(typeof(JsonStringEnumConverter<EventStatus>))]
public enum EventStatus
{
    [JsonStringEnumMemberName("ok")] Ok,
    [JsonStringEnumMemberName("no_match")] NoMatch,
    [JsonStringEnumMemberName("outside_data")] OutsideData,
    [JsonStringEnumMemberName("empty")] Empty,
}

/// <summary><c>search_events</c>' structured result (tools design §8.6).</summary>
public sealed record EventSearchResult(
    [property: JsonPropertyName("status"), Description("ok: minst en aktivitet. no_match: ingen passar sökningen. outside_data: dagarna ligger utanför kalendern. empty: kalendern har inga kommande aktiviteter.")] EventStatus Status,
    [property: JsonPropertyName("now"), Description("Tiden i Sverige när sökningen gjordes.")] NowEntry Now,
    [property: JsonPropertyName("period"), Description("Dagarna som söktes.")] PeriodEntry Period,
    [property: JsonPropertyName("total"), Description("Antal aktiviteter som passar sökningen.")] int Total,
    [property: JsonPropertyName("shown"), Description("Antal aktiviteter i svaret.")] int Shown,
    [property: JsonPropertyName("more"), Description("Sant när fler aktiviteter passar än de som visas.")] bool More,
    [property: JsonPropertyName("events"), Description("Aktiviteterna, den som börjar först överst.")] IReadOnlyList<EventEntry> Events,
    [property: JsonPropertyName("other_titles"), Description("Namn på andra aktiviteter samma dagar, när ingen passar sökningen.")] IReadOnlyList<string> OtherTitles,
    [property: JsonPropertyName("calendar"), Description("Kalendern som svaret bygger på.")] CalendarEntry Calendar,
    [property: JsonPropertyName("note"), Description("Upplysning som hör till svaret.")] string Note);

public sealed record NowEntry(
    [property: JsonPropertyName("date"), Description("Dagens datum (ÅÅÅÅ-MM-DD).")] string Date,
    [property: JsonPropertyName("weekday"), Description("Veckodag.")] string Weekday,
    [property: JsonPropertyName("time"), Description("Klockslag (TT:MM).")] string Time);

public sealed record PeriodEntry(
    [property: JsonPropertyName("from"), Description("Första dagen (ÅÅÅÅ-MM-DD).")] string From,
    [property: JsonPropertyName("to"), Description("Sista dagen (ÅÅÅÅ-MM-DD).")] string To);

public sealed record EventEntry(
    [property: JsonPropertyName("title"), Description("Aktivitetens namn.")] string Title,
    [property: JsonPropertyName("text"), Description("Arrangörens text.")] string Text,
    [property: JsonPropertyName("categories"), Description("Aktivitetens kategorier.")] IReadOnlyList<string> Categories,
    [property: JsonPropertyName("free"), Description("Sant när aktiviteten är gratis. Priset för andra finns inte i kalendern.")] bool Free,
    [property: JsonPropertyName("occurrences"), Description("Tillfällena bland dagarna som söktes, högst 14.")] IReadOnlyList<OccurrenceEntry> Occurrences,
    [property: JsonPropertyName("more_occurrences"), Description("Antal tillfällen utöver de som visas.")] int MoreOccurrences,
    [property: JsonPropertyName("url"), Description("Sidan för det första tillfället som har en. Saknas när kalendern inte har någon."), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null);

public sealed record OccurrenceEntry(
    [property: JsonPropertyName("date"), Description("Datum (ÅÅÅÅ-MM-DD).")] string Date,
    [property: JsonPropertyName("weekday"), Description("Veckodag.")] string Weekday,
    [property: JsonPropertyName("start"), Description("Börjar (TT:MM).")] string Start,
    [property: JsonPropertyName("end"), Description("Slutar (TT:MM). Saknas när sluttiden inte är känd."), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? End = null,
    [property: JsonPropertyName("end_date"), Description("Datum då tillfället slutar, när det är en annan dag."), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EndDate = null);

public sealed record CalendarEntry(
    [property: JsonPropertyName("scope"), Description("Vad kalendern omfattar.")] string Scope,
    [property: JsonPropertyName("fetched_at"), Description("När kalendern hämtades.")] string FetchedAt,
    [property: JsonPropertyName("stale"), Description("Sant när hämtningen är så gammal att uppgifterna kan ha ändrats.")] bool Stale,
    [property: JsonPropertyName("source"), Description("Sidan som uppgifterna kommer från.")] SourceEntry Source,
    [property: JsonPropertyName("first_day"), Description("Kalenderns första dag. Saknas när kalendern är tom."), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FirstDay = null,
    [property: JsonPropertyName("last_day"), Description("Kalenderns sista dag. Saknas när kalendern är tom."), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LastDay = null);

public sealed record SourceEntry(
    [property: JsonPropertyName("title"), Description("Sidans namn.")] string Title,
    [property: JsonPropertyName("url"), Description("Sidans webbadress.")] string Url);
