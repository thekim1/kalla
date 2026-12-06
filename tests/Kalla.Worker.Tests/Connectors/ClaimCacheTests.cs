using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>The nav-link claim cache (connectors design §6.2; performance pass §3.6): bounded, least recently used dropped first.</summary>
public sealed class ClaimCacheTests
{
    [Fact]
    public void A_hash_is_known_after_it_is_added_and_the_least_recently_used_goes_beyond_the_capacity()
    {
        var cache = new ClaimCache(2);
        cache.Contains("a").ShouldBeFalse();
        cache.Add("a");
        cache.Add("b");
        cache.Contains("a").ShouldBeTrue("a hit makes a the most recently used");

        cache.Add("c");

        cache.Count.ShouldBe(2);
        cache.Contains("b").ShouldBeFalse("b was the least recently used");
        cache.Contains("a").ShouldBeTrue();
        cache.Contains("c").ShouldBeTrue();
    }

    [Fact]
    public void Adding_a_known_hash_keeps_one_entry()
    {
        var cache = new ClaimCache(10);
        cache.Add("a");
        cache.Add("a");
        cache.Count.ShouldBe(1);
    }
}
