using System.Reflection;

namespace Kalla.Worker.Tests.Architecture;

/// <summary>
/// The worker's libraries (#511): one process and one image (the host <c>Kalla.Worker</c>), split into class libraries
/// whose references point one way only. Each worker assembly may reference only the worker assemblies listed for it here,
/// and none references <c>Kalla.Answering</c> (repo-and-deployment §1: Api and AdminApi only). A new
/// <c>Kalla.Worker.*</c> assembly fails until it has a row.
/// </summary>
public sealed class WorkerArchitectureTests
{
    [Fact]
    public void Every_worker_assembly_references_only_the_worker_assemblies_it_may()
    {
        var failures = new List<string>();
        foreach (var assembly in WorkerAssemblies.All)
        {
            var name = assembly.GetName().Name!;
            var allowed = WorkerAssemblies.AllowedReferences[name];
            foreach (var reference in assembly.GetReferencedAssemblies().Select(r => r.Name!))
            {
                if (reference == "Kalla.Answering")
                {
                    failures.Add($"{name} references Kalla.Answering");
                }
                else if (WorkerAssemblies.IsWorker(reference) && !allowed.Contains(reference))
                {
                    failures.Add($"{name} references {reference}, which it may not");
                }
            }
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void Every_worker_assembly_in_the_build_has_a_row()
    {
        var built = Directory.EnumerateFiles(AppContext.BaseDirectory, "Kalla.Worker*.dll")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(WorkerAssemblies.IsWorker)
            .Order(StringComparer.Ordinal)
            .ToList();

        built.ShouldBe(WorkerAssemblies.AllowedReferences.Keys.Order(StringComparer.Ordinal).ToList());
    }
}

/// <summary>The worker's assemblies and the worker assemblies each may reference (#511; the table of the plan on the issue).</summary>
public static class WorkerAssemblies
{
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedReferences =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Kalla.Worker.Core"] = new HashSet<string>(StringComparer.Ordinal),
            ["Kalla.Worker.Processing"] = new HashSet<string>(StringComparer.Ordinal) { "Kalla.Worker.Core" },
            ["Kalla.Worker"] = new HashSet<string>(StringComparer.Ordinal) { "Kalla.Worker.Core", "Kalla.Worker.Processing" },
        };

    /// <summary>Every worker assembly, host and libraries.</summary>
    public static IReadOnlyList<Assembly> All { get; } = [.. AllowedReferences.Keys.Order(StringComparer.Ordinal).Select(n => Assembly.Load(n))];

    /// <summary>A worker assembly: the host or one of its libraries, not the tests.</summary>
    public static bool IsWorker(string name) =>
        (name == "Kalla.Worker" || name.StartsWith("Kalla.Worker.", StringComparison.Ordinal)) && name != "Kalla.Worker.Tests";
}
