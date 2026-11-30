using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Kalla.Worker.Connectors.Egress;

namespace Kalla.Worker.Tests.Architecture;

/// <summary>
/// The worker's libraries (#511): one process and one image (the host <c>Kalla.Worker</c>), split into class libraries
/// whose references point one way only. Each worker assembly may reference only the worker assemblies listed for it here,
/// and none references <c>Kalla.Answering</c> (repo-and-deployment §1: Api and AdminApi only). A new
/// <c>Kalla.Worker.*</c> assembly fails until it has a row. Only <c>Kalla.Worker.Connectors</c> opens raw sockets, HTTP
/// handlers or Playwright, and its egress types are not public, so every crawl request goes through the egress guard.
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

    /// <summary>
    /// Raw HTTP is the connectors' only (#511): outside <c>Kalla.Worker.Connectors</c> no worker assembly references
    /// <c>SocketsHttpHandler</c>, <c>HttpClientHandler</c>, <c>System.Net.Sockets.*</c>, <c>System.Net.Dns</c> or
    /// <c>Microsoft.Playwright.*</c>, or calls a constructor of <c>HttpClient</c> or <c>HttpMessageInvoker</c>. Clients to
    /// the gateway and the parser come from <c>IHttpClientFactory</c>, whose handlers the host's factory builds.
    /// </summary>
    [Fact]
    public void Only_the_connectors_reach_raw_http()
    {
        var failures = new List<string>();
        foreach (var assembly in WorkerAssemblies.All.Where(a => a.GetName().Name != WorkerAssemblies.Connectors))
        {
            var name = assembly.GetName().Name!;
            using var pe = new PEReader(File.OpenRead(assembly.Location));
            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.TypeReferences)
            {
                var type = RawHttp.FullName(metadata, handle);
                if (RawHttp.IsForbiddenType(type))
                {
                    failures.Add($"{name} references {type}");
                }
            }

            foreach (var handle in metadata.MemberReferences)
            {
                var member = metadata.GetMemberReference(handle);
                if (member.Parent.Kind == HandleKind.TypeReference && metadata.GetString(member.Name) == ".ctor"
                    && RawHttp.FullName(metadata, (TypeReferenceHandle)member.Parent) is var owner && RawHttp.IsForbiddenConstructor(owner))
                {
                    failures.Add($"{name} calls new {owner}(...)");
                }
            }
        }

        failures.ShouldBeEmpty();
    }

    /// <summary>The egress types stay inside the connectors (#511): the rest of the worker fetches through the fetchers.</summary>
    [Fact]
    public void The_egress_types_are_not_public()
    {
        Type[] egress = [typeof(CrawlHttpClient), typeof(EgressGuard), typeof(IEgressGuard), typeof(IDnsResolver)];
        egress.Where(t => t.IsPublic || t.IsNestedPublic).Select(t => t.FullName).ShouldBeEmpty();
    }
}

/// <summary>What counts as raw HTTP for <see cref="WorkerArchitectureTests.Only_the_connectors_reach_raw_http"/>.</summary>
internal static class RawHttp
{
    private static readonly HashSet<string> ForbiddenTypes = new(StringComparer.Ordinal)
    {
        "System.Net.Http.SocketsHttpHandler", "System.Net.Http.HttpClientHandler", "System.Net.Dns",
    };

    private static readonly HashSet<string> ForbiddenConstructors = new(StringComparer.Ordinal)
    {
        "System.Net.Http.HttpClient", "System.Net.Http.HttpMessageInvoker",
    };

    public static bool IsForbiddenType(string type) =>
        ForbiddenTypes.Contains(type)
        || type.StartsWith("System.Net.Sockets.", StringComparison.Ordinal)
        || type.StartsWith("Microsoft.Playwright.", StringComparison.Ordinal);

    public static bool IsForbiddenConstructor(string type) => ForbiddenConstructors.Contains(type);

    /// <summary>The referenced type's full name; a nested type is <c>Outer+Inner</c>.</summary>
    public static string FullName(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var type = metadata.GetTypeReference(handle);
        var name = metadata.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return $"{FullName(metadata, (TypeReferenceHandle)type.ResolutionScope)}+{name}";
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : $"{ns}.{name}";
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
            ["Kalla.Worker.Connectors"] = new HashSet<string>(StringComparer.Ordinal) { "Kalla.Worker.Core" },
            ["Kalla.Worker.Engine"] = new HashSet<string>(StringComparer.Ordinal) { "Kalla.Worker.Core", "Kalla.Worker.Processing", "Kalla.Worker.Connectors" },
            ["Kalla.Worker.Evaluation"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "Kalla.Worker.Core", "Kalla.Worker.Processing", "Kalla.Worker.Connectors", "Kalla.Worker.Engine",
            },
            ["Kalla.Worker"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "Kalla.Worker.Core", "Kalla.Worker.Processing", "Kalla.Worker.Connectors", "Kalla.Worker.Engine", "Kalla.Worker.Evaluation",
            },
        };

    /// <summary>The one worker assembly that may reach raw HTTP and holds the egress types.</summary>
    public const string Connectors = "Kalla.Worker.Connectors";

    /// <summary>Every worker assembly, host and libraries.</summary>
    public static IReadOnlyList<Assembly> All { get; } = [.. AllowedReferences.Keys.Order(StringComparer.Ordinal).Select(n => Assembly.Load(n))];

    /// <summary>A worker assembly: the host or one of its libraries, not the tests.</summary>
    public static bool IsWorker(string name) =>
        (name == "Kalla.Worker" || name.StartsWith("Kalla.Worker.", StringComparison.Ordinal)) && name != "Kalla.Worker.Tests";
}
