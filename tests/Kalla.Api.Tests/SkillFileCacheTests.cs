using Kalla.Infrastructure.Access;

namespace Kalla.Api.Tests;

/// <summary>B-94 (tools design §3.3): the skill file cache keeps texts by hash within its bytes, evicting the least recently used.</summary>
public sealed class SkillFileCacheTests
{
    [Fact]
    public void The_least_recently_used_file_goes_first_when_a_new_one_does_not_fit()
    {
        var cache = new SkillFileCache(capacityBytes: 20); // ten characters
        cache.Add("a", "aaaa");
        cache.Add("b", "bbbb");
        cache.TryGet("a", out _).ShouldBeTrue(); // a is now the most recent

        cache.Add("c", "cccc"); // 12 characters: b goes

        cache.TryGet("b", out _).ShouldBeFalse();
        cache.TryGet("a", out var a).ShouldBeTrue();
        a.ShouldBe("aaaa");
        cache.TryGet("c", out _).ShouldBeTrue();
        cache.Bytes.ShouldBe(16);
    }

    [Fact]
    public void A_file_larger_than_the_cache_is_not_kept_and_a_second_add_changes_nothing()
    {
        var cache = new SkillFileCache(capacityBytes: 8);
        cache.Add("big", "too long");
        cache.TryGet("big", out _).ShouldBeFalse();

        cache.Add("x", "ab");
        cache.Add("x", "ab");
        cache.Bytes.ShouldBe(4);
    }
}
