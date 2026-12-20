using System.Reflection;
using Kalla.AdminApi.Settings;
using Kalla.Infrastructure.Jobs;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Every advisory lock key of the "RAG0" range (<c>0x5241_4730_00xx</c>) in kalla-admin and the shared infrastructure is a
/// constant of its own value: two jobs on one key exclude each other for nothing (#1613: the handbook sync and the drift
/// leader shared 0x14).
/// </summary>
public sealed class AdvisoryLockKeyTests
{
    private const long Range = 0x5241_4730_0000;

    [Fact]
    public void No_two_advisory_lock_keys_are_equal()
    {
        var keys = new[] { typeof(RetentionService).Assembly, typeof(JobReaper).Assembly }
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(f => f.IsLiteral && f.FieldType == typeof(long))
            .Select(f => (Name: $"{f.DeclaringType!.Name}.{f.Name}", Value: (long)f.GetRawConstantValue()!))
            .Where(k => (k.Value & ~0xFFFFL) == Range)
            .ToList();

        keys.Count.ShouldBeGreaterThan(5, "the scan finds the keys");
        keys.GroupBy(k => k.Value).Where(g => g.Count() > 1).Select(g => string.Join(", ", g.Select(k => k.Name)))
            .ShouldBeEmpty("each advisory lock key belongs to one job");
    }
}
