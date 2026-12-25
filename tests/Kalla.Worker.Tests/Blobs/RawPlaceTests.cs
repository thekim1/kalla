using Kalla.Domain;
using Kalla.Infrastructure.Blobs;

namespace Kalla.Worker.Tests.Blobs;

/// <summary>The keys of raw content (data-model §9): a closed source's own part beside the one that open sources share, and each key read back.</summary>
public sealed class RawPlaceTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad0159f86d081884c7d659a2feaa0c55ad015";
    private static readonly Guid Source = Guid.Parse("01929B6E-0000-7000-8000-0000000E1E01");

    [Fact]
    public void An_open_sources_key_is_as_it_always_was_and_a_closed_sources_names_it()
    {
        new RawPlace(Classification.Internal, null).Keys(Hash).ShouldBe([$"raw/internal/{Hash}", $"raw/internal/{Hash}.links.json.gz"]);
        new RawPlace(Classification.Sensitive, Source).Keys(Convert.FromHexString(Hash))
            .ShouldBe([$"raw/sensitive/01929b6e-0000-7000-8000-0000000e1e01/{Hash}", $"raw/sensitive/01929b6e-0000-7000-8000-0000000e1e01/{Hash}.links.json.gz"]);
        RawPlace.Of(Classification.Internal).Value.ShouldBe("raw/internal", "a listing of a level has the partitions too");
    }

    [Fact]
    public void Every_key_is_read_back_and_nothing_else_is()
    {
        foreach (var place in Classification.All.SelectMany(l => new[] { new RawPlace(l, null), new RawPlace(l, Source) }))
        {
            foreach (var key in place.Keys(Hash))
            {
                var parsed = RawPlace.Parse(key).ShouldNotBeNull();
                parsed.Place.ShouldBe(place);
                Convert.ToHexStringLower(parsed.ContentHash).ShouldBe(Hash);
            }
        }

        foreach (var other in new[]
        {
            $"raw/secret/{Hash}", $"raw/internal/{Hash[1..]}", $"raw/internal/not-a-source/{Hash}", $"raw/internal/{Source:N}/{Hash}", $"raw/internal/{Source:D}/more/{Hash}",
            $"parse/internal/{Hash}", $"uploads/{Source:D}/{Source:D}/{Hash}", $"raw/internal/{Hash}.internal", "raw/internal", "raw",
        })
        {
            RawPlace.Parse(other).ShouldBeNull(other);
        }
    }
}
