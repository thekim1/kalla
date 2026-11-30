using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// The template <c>kalla-mcp-server</c> (tools design §8.1): packed as <c>Kalla.Templates</c> from <c>templates/</c>,
/// installed into a hive of its own (the machine's template list is untouched), generated into a temporary directory
/// outside the repository, built there and its contract tests run, so the template can't drift from what the hub
/// accepts. The generated repository brings its own Directory.Build.props, Directory.Packages.props, global.json and
/// nuget.config, so nothing of this repository's build reaches it; its package pins equal this repository's, so the
/// restore finds them in the packages folder the repository's own restore filled.
/// </summary>
public sealed class TemplateTests
{
    private const string Name = "Kalla.Mcp.Probe";

    [Fact]
    public async Task The_template_generates_a_server_whose_contract_tests_pass()
    {
        var root = RepositoryRoot();
        var work = Directory.CreateTempSubdirectory("kalla-mcp-template-");
        try
        {
            var packages = Path.Combine(work.FullName, "packages");
            var hive = Path.Combine(work.FullName, "hive");
            var output = Path.Combine(work.FullName, "out");

            await RunAsync(root, "pack", Path.Combine(root, "templates", "Kalla.Templates.csproj"), "-c", "Release", "--nologo",
                "-o", packages, "--artifacts-path", Path.Combine(work.FullName, "artifacts"));
            var package = Assert.Single(Directory.GetFiles(packages, "Kalla.Templates.*.nupkg"));
            await RunAsync(work.FullName, "new", "install", package, "--debug:custom-hive", hive);
            await RunAsync(work.FullName, "new", "kalla-mcp-server", "-n", Name, "-o", output, "--debug:custom-hive", hive);

            // tools design §8.1's tree, with the name given and nothing of the template's own left.
            foreach (var path in new[]
                     {
                         $"src/{Name}/Program.cs", $"src/{Name}/Tools/ExampleTools.cs", $"src/{Name}/Data/SampleData.cs",
                         $"src/{Name}/appsettings.json", $"src/{Name}/{Name}.csproj", $"tests/{Name}.Tests/{Name}.Tests.csproj",
                         $"tests/{Name}.Tests/GoldenExamples.json", "contracts/tools.golden.json", ".github/workflows/verify.yml",
                         "README.md", $"{Name}.slnx", "Directory.Build.props", "Directory.Packages.props", "global.json", "nuget.config",
                     })
            {
                Assert.True(File.Exists(Path.Combine(output, path)), $"{path} was not generated");
            }

            Assert.False(Directory.Exists(Path.Combine(output, ".template.config")), ".template.config was generated");
            foreach (var file in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
            {
                var text = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
                Assert.False(text.Contains("Kalla.Mcp.Example", StringComparison.Ordinal) || text.Contains("kalla-mcp-example", StringComparison.Ordinal),
                    $"{Path.GetRelativePath(output, file)} still names the template's example server");
            }

            Assert.Contains("\"Audience\": \"kalla-mcp-probe\"", await File.ReadAllTextAsync(Path.Combine(output, "src", Name, "appsettings.json"), TestContext.Current.CancellationToken), StringComparison.Ordinal);

            // Build and the generated contract tests: tools/list = golden, golden examples, auth, ReadOnly, lint.
            await RunAsync(output, "test", "--solution", $"{Name}.slnx", "--nologo");
        }
        finally
        {
            try
            {
                work.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A file still held by an exiting build process; the temporary directory is cleaned up by the system.
            }
        }
    }

    [Fact]
    public void The_template_pins_its_packages_as_this_repository()
    {
        var root = RepositoryRoot();
        var ours = Pins(Path.Combine(root, "Directory.Packages.props"));
        var template = Pins(Path.Combine(root, "templates", "mcp-server", "Directory.Packages.props"));

        Assert.NotEmpty(template);
        Assert.All(template, pin =>
        {
            Assert.True(ours.TryGetValue(pin.Key, out var version), $"{pin.Key} is not pinned in Directory.Packages.props");
            Assert.True(version == pin.Value, $"{pin.Key}: the template pins {pin.Value}, the repository {version}");
        });
    }

    private static Dictionary<string, string> Pins(string path) =>
        XDocument.Load(path).Descendants("PackageVersion")
            .ToDictionary(e => (string)e.Attribute("Include")!, e => (string)e.Attribute("Version")!, StringComparer.Ordinal);

    /// <summary>Runs the dotnet CLI without this build's MSBuild and test-platform variables, and fails with its output.</summary>
    private static async Task RunAsync(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var key in start.Environment.Keys.Where(k =>
                     k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase) || k.StartsWith("TESTINGPLATFORM_", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("VSTEST_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(key);
        }

        // No build nodes or compiler server left behind, no first-run text, no telemetry.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["UseSharedCompilation"] = "false";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";

        using var process = Process.Start(start)!;
        var log = new StringBuilder();
        var stdout = Drain(process.StandardOutput, log);
        var stderr = Drain(process.StandardError, log);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        await Task.WhenAll(stdout, stderr);
        Assert.True(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} exited with {process.ExitCode}:\n{Tail(log)}");
    }

    private static async Task Drain(StreamReader reader, StringBuilder log)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            lock (log)
            {
                log.AppendLine(line);
            }
        }
    }

    private static string Tail(StringBuilder log)
    {
        var text = log.ToString();
        return text.Length <= 20_000 ? text : text[^20_000..];
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Kalla.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Kalla.slnx not found above the test binaries.");
    }
}
