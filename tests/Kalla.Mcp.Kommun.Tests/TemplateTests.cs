using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
                         "KALLA_VERSION", "src/Kalla.Mcp.Hosting/Kalla.Mcp.Hosting.csproj", "src/Kalla.Mcp.Hosting/KallaMcpServer.cs",
                         "src/Kalla.Mcp.Testing/Kalla.Mcp.Testing.csproj", "src/Kalla.Mcp.Testing/Domain/CanonicalJson.cs",
                         "src/Kalla.Mcp.Testing/Domain/ToolDefinitionHash.cs",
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

            // Stamped with the Källa version the copies of Kalla.Mcp.Hosting and Kalla.Mcp.Testing came from: the package's.
            var version = Path.GetFileNameWithoutExtension(package)["Kalla.Templates.".Length..];
            Assert.Equal(version, (await File.ReadAllTextAsync(Path.Combine(output, "KALLA_VERSION"), TestContext.Current.CancellationToken)).Trim());
            Assert.Contains("\"Audience\": \"kalla-mcp-probe\"", await File.ReadAllTextAsync(Path.Combine(output, "src", Name, "appsettings.json"), TestContext.Current.CancellationToken), StringComparison.Ordinal);

            // Build and the generated contract tests: tools/list = golden, golden examples, auth, ReadOnly, lint. The test
            // app runs as an executable of its own, as scripts/ci/backend-tests.sh runs this repository's: the runner's SDK
            // (10.0.401) reported "Zero tests ran" for `dotnet test` on Microsoft.Testing.Platform 2.5.1 where the app run
            // directly finds them all. A run with no test fails here too, with the SDK and the resolved packages.
            await RunAsync(output, describe: true, "build", $"{Name}.slnx", "--nologo");
            var log = await RunAsync(output, describe: true, Path.Combine(output, "tests", $"{Name}.Tests", "bin", "Debug", "net10.0", $"{Name}.Tests.dll"));
            var total = Regex.Match(log, @"Total: (\d+), Errors: ", RegexOptions.None);
            Assert.True(total.Success && int.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture) > 0,
                $"The generated server's tests did not run:\n{log}\n{await DescribeAsync(output)}");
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

    /// <summary>The shared projects the template copies (tools design §8.1, *Where the three live*).</summary>
    public static TheoryData<string> SharedProjects => new() { "Kalla.Mcp.Hosting", "Kalla.Mcp.Testing" };

    [Theory]
    [MemberData(nameof(SharedProjects))]
    public void The_template_carries_an_unchanged_copy_of_each_shared_project(string project)
    {
        var root = RepositoryRoot();
        var source = Path.Combine(root, "src", project);
        var copy = Path.Combine(root, "templates", "mcp-server", "src", project);

        // Files linked in from other projects are copied under their link (Kalla.Mcp.Testing's Domain/ from Kalla.Domain).
        var expected = Files(source).ToDictionary(f => f, f => Path.Combine(source, f), StringComparer.Ordinal);
        foreach (var link in XDocument.Load(Path.Combine(source, project + ".csproj")).Descendants("Compile")
                     .Where(c => c.Attribute("Link") is not null))
        {
            expected[((string)link.Attribute("Link")!).Replace('\\', '/')] =
                Path.GetFullPath(Path.Combine(source, ((string)link.Attribute("Include")!).Replace('\\', '/')));
        }

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), Files(copy).Order(StringComparer.Ordinal));
        Assert.All(expected, file => Assert.True(
            File.ReadAllBytes(file.Value).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(copy, file.Key))),
            $"templates/mcp-server/src/{project}/{file.Key} differs from {Path.GetRelativePath(root, file.Value)}: copy it over"));
    }

    /// <summary>A project's own files, relative and with forward slashes, without build output.</summary>
    private static IEnumerable<string> Files(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(directory, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("bin/", StringComparison.Ordinal) && !f.StartsWith("obj/", StringComparison.Ordinal));

    private static Dictionary<string, string> Pins(string path) =>
        XDocument.Load(path).Descendants("PackageVersion")
            .ToDictionary(e => (string)e.Attribute("Include")!, e => (string)e.Attribute("Version")!, StringComparer.Ordinal);

    /// <summary>
    /// Variables the child dotnet CLI gets from this process: where dotnet, the packages and the temporary directory are,
    /// and the operating system's own. Nothing else reaches it, so no MSBuild, test-platform, xUnit or CI runner variable
    /// of the run around this test changes what the generated repository builds or which of its tests run.
    /// </summary>
    private static readonly string[] Passed =
    [
        "PATH", "HOME", "USER", "LANG", "TMPDIR", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_CLI_HOME",
        "NUGET_PACKAGES", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "SSL_CERT_FILE", "SSL_CERT_DIR",
        "SystemRoot", "SystemDrive", "windir", "ComSpec", "PATHEXT", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "ProgramData",
        "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE",
    ];

    private static Task<string> RunAsync(string directory, params string[] arguments) => RunAsync(directory, describe: false, arguments);

    /// <summary>
    /// Runs the dotnet CLI with only <see cref="Passed"/> of this process's environment and returns its output; fails with
    /// that output and, when <paramref name="describe"/>, the SDK and packages the generated repository resolved.
    /// </summary>
    private static async Task<string> RunAsync(string directory, bool describe, params string[] arguments)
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

        foreach (var key in start.Environment.Keys.Where(k => !Passed.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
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
        if (process.ExitCode != 0 && describe)
        {
            log.AppendLine(await DescribeAsync(directory));
        }

        Assert.True(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} exited with {process.ExitCode}"
            + (process.ExitCode == 5 ? " (no test ran)" : string.Empty) + $":\n{Tail(log, 30_000)}");
        return log.ToString();
    }

    /// <summary>`dotnet --info` and the packages every project of the generated repository resolved, for a failure message.</summary>
    private static async Task<string> DescribeAsync(string directory)
    {
        var text = new StringBuilder();
        foreach (var arguments in new[] { new[] { "--info" }, new[] { "list", "package", "--include-transitive" } })
        {
            text.Append("--- dotnet ").AppendLine(string.Join(' ', arguments));
            try
            {
                text.AppendLine(await RunAsync(directory, arguments));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                text.AppendLine(exception.Message);
            }
        }

        return text.ToString();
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

    private static string Tail(StringBuilder log, int length)
    {
        var text = log.ToString();
        return text.Length <= length ? text : text[^length..];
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
