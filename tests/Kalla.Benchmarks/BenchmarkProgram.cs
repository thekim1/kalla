using System.Globalization;
using BenchmarkDotNet.Running;

namespace Kalla.Benchmarks;

/// <summary>
/// <c>dotnet run -c Release --project tests/Kalla.Benchmarks -- --filter *</c> runs every benchmark (see README.md and
/// BenchmarkDotNet's <c>--help</c>). The <c>Postgres*</c> classes need Docker for the pgvector container.
/// </summary>
public static class BenchmarkProgram
{
    public static async Task<int> Main(string[] args)
    {
        // Measurements/PgvectorUpgradeMeasurements.cs: on databases that run already, given by connection string.
        if (args is ["measure", "pgvector-seed", var worker, var admin, .. var size])
        {
            await Measurements.PgvectorUpgradeMeasurements.SeedAsync(worker, admin, size is [var chunks] ? int.Parse(chunks, CultureInfo.InvariantCulture) : 60_000);
            return 0;
        }

        if (args is ["measure", "pgvector-compare", var first, var second, .. var count])
        {
            var databases = new[] { first, second }.Select(a => a.Split('=', 2)).Select(a => (a[0], a[1])).ToList();
            await Measurements.PgvectorUpgradeMeasurements.CompareAsync(databases,
                count is [var rounds, ..] ? int.Parse(rounds, CultureInfo.InvariantCulture) : 10,
                count is [_, var queries] ? int.Parse(queries, CultureInfo.InvariantCulture) : 200);
            return 0;
        }

        // "measure <name>": the Stopwatch measurements of Measurements/HotPathMeasurements.cs, not BenchmarkDotNet.
        if (args is ["measure", .. var rest])
        {
            return await Measurements.HotPathMeasurements.RunAsync(rest);
        }

        BenchmarkSwitcher.FromAssembly(typeof(BenchmarkProgram).Assembly).Run(args);
        return 0;
    }
}
