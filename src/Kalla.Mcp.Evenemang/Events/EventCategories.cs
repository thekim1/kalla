using System.Text.Json.Serialization;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>The categories to search on: a closed list in the tool's definition, so a new one is a planned change of it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EventCategory>))]
public enum EventCategory
{
    [JsonStringEnumMemberName("Familj")] Family,
    [JsonStringEnumMemberName("Kultur & nöje")] Culture,
    [JsonStringEnumMemberName("Musik")] Music,
    [JsonStringEnumMemberName("Sport & fritid")] Sport,
    [JsonStringEnumMemberName("Teater")] Theatre,
    [JsonStringEnumMemberName("Utställningar")] Exhibitions,
    [JsonStringEnumMemberName("Övrigt")] Other,
}

public static class EventCategories
{
    /// <summary>The page's names, in the order of <see cref="EventCategory"/>.</summary>
    public static IReadOnlyList<string> Names { get; } =
        ["Familj", "Kultur & nöje", "Musik", "Sport & fritid", "Teater", "Utställningar", "Övrigt"];

    public static string Name(EventCategory category) => Names[(int)category];
}
