using Kalla.Mcp.Example.Tools;

namespace Kalla.Mcp.Example.Data;

/// <summary>
/// The sample tool's data: invented, and marked as sample data in every result. A real server reads its data files here,
/// or holds the clients of the systems it wraps.
/// </summary>
public static class SampleData
{
    public static readonly SourceRef Source = new("Öppettider (exempel)", "https://www.umea.se/kontakt");

    public const string ValidFrom = "2026-01-01";

    public static OpeningHours For(Place place) => place switch
    {
        Place.Kontaktcenter => new(Place.Kontaktcenter, "Kontaktcenter",
            [new("måndag–torsdag", "08:00", "17:00"), new("fredag", "08:00", "16:00")], ValidFrom, Source, SampleData: true),
        Place.Stadsbiblioteket => new(Place.Stadsbiblioteket, "Stadsbiblioteket",
            [new("måndag–fredag", "10:00", "19:00"), new("lördag–söndag", "11:00", "16:00")], ValidFrom, Source, SampleData: true),
        _ => throw new ArgumentOutOfRangeException(nameof(place)),
    };
}
