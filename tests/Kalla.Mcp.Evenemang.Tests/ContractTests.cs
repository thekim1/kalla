using System.Net;
using System.Text.Json;
using System.Text;
using Kalla.Mcp.Hosting;
using Kalla.Mcp.Testing;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// The contract tests of tools design §8.1 against kalla-mcp-evenemang: tools/list equals the golden file, each tool called
/// with the golden examples, no Mcp-Session-Id, responses ≤ 64 KiB, the description lint.
/// The auth cases are in <see cref="AuthTests"/>, calls the schema refuses in <see cref="SearchTests"/>.
/// </summary>
public sealed class ContractTests(EvenemangFactory factory) : IClassFixture<EvenemangFactory>
{
    [Fact]
    public async Task Tools_list_equals_the_golden_file()
    {
        var (client, _) = await factory.ConnectAsync();
        await using var _c = client;
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var actual = GoldenFile.From(tools.Select(t => t.ProtocolTool));
        var goldenPath = Path.Combine(AppContext.BaseDirectory, "Contracts", "tools.golden.json");
        if (Environment.GetEnvironmentVariable("KALLA_MCP_UPDATE_GOLDEN") == "1")
        {
            // Writes the source file (src/Kalla.Mcp.Evenemang/Contracts) when asked to; the diff is then reviewed in the PR.
            var source = Path.Combine(RepositoryRoot(), "src", "Kalla.Mcp.Evenemang", "Contracts", "tools.golden.json");
            await File.WriteAllTextAsync(source, GoldenFile.Pretty(actual), TestContext.Current.CancellationToken);
        }

        using var golden = JsonDocument.Parse(await File.ReadAllTextAsync(goldenPath, TestContext.Current.CancellationToken));
        var differences = GoldenFile.Differences(golden.RootElement, actual);
        Assert.True(differences.Count == 0,
            "tools/list differs from Contracts/tools.golden.json (KALLA_MCP_UPDATE_GOLDEN=1 rewrites it): "
            + string.Join("; ", differences) + ". Actual:\n" + GoldenFile.Pretty(actual));
    }

    [Fact]
    public async Task Input_schemas_are_closed_objects_without_null()
    {
        var (client, _) = await factory.ConnectAsync();
        await using var _c = client;
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(tools);
        Assert.All(tools, t => Assert.Empty(InputSchemaConventions.Violations(t.ProtocolTool)));
    }

    [Fact]
    public async Task Each_tool_answers_its_golden_examples()
    {
        var (client, recorder) = await factory.ConnectAsync();
        await using var _c = client;
        using var examples = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "GoldenExamples.json"), TestContext.Current.CancellationToken));
        var tools = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var called = new HashSet<string>(StringComparer.Ordinal);

        foreach (var example in examples.RootElement.EnumerateArray())
        {
            var name = example.GetProperty("tool").GetString()!;
            var label = $"{name} {example.GetProperty("arguments").GetRawText()}";
            var arguments = example.GetProperty("arguments").EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
            var result = await client.CallToolAsync(name, arguments, cancellationToken: TestContext.Current.CancellationToken);
            called.Add(name);

            var isError = example.TryGetProperty("isError", out var e) && e.GetBoolean();
            Assert.True((result.IsError ?? false) == isError, $"{label}: isError {result.IsError}, text {EvenemangFactory.Text(result)}");
            if (example.TryGetProperty("text", out var text))
            {
                Assert.Equal(text.GetString(), EvenemangFactory.Text(result));
            }

            if (example.TryGetProperty("structured", out var structured))
            {
                Assert.True(result.StructuredContent.HasValue, $"{label}: no structuredContent");
                Assert.Empty(JsonSubset.Differences(structured, result.StructuredContent!.Value, label));
                // The text mirror is the same JSON as the structured content.
                using var mirror = JsonDocument.Parse(EvenemangFactory.Text(result));
                Assert.True(JsonElement.DeepEquals(mirror.RootElement, result.StructuredContent.Value), $"{label}: the text mirror differs");
            }
        }

        Assert.Equal(tools.Order(StringComparer.Ordinal), called.Order(StringComparer.Ordinal));
        AssertStatelessAndSmall(recorder);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData(null)] // the SDK's newest, 2026-07-28
    public async Task Each_protocol_version_lists_and_calls_without_a_session(string? protocolVersion)
    {
        var (client, recorder) = await factory.ConnectAsync(protocolVersion);
        await using var _c = client;

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var result = await client.CallToolAsync(EvenemangFactory.Tool, new Dictionary<string, object?>(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(tools);
        Assert.NotEqual(true, result.IsError);
        Assert.Null(client.SessionId);
        AssertStatelessAndSmall(recorder);
    }

    [Fact]
    public async Task Raw_requests_get_no_session_id_and_small_bodies()
    {
        var (http, recorder) = factory.HttpClientWithToken(McpTestTokens.Token(McpTestTokens.ToolHubClaims(EvenemangFactory.Name)));
        using var _h = http;

        using var initialize = await http.SendAsync(Rpc("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}"""), TestContext.Current.CancellationToken);
        using var list = await http.SendAsync(Rpc("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, initialize.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(EvenemangFactory.Tool, await list.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        AssertStatelessAndSmall(recorder);
    }

    [Fact]
    public async Task Descriptions_pass_the_lint()
    {
        var (client, _) = await factory.ConnectAsync();
        await using var _c = client;
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var names = tools.Select(t => t.Name).ToList();

        foreach (var tool in tools.Select(t => t.ProtocolTool))
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Title), $"{tool.Name}: no title");
            Assert.Empty(DescriptionLint.Problems(tool.Description, 600, names.Where(n => n != tool.Name)));
            foreach (var property in tool.InputSchema.GetProperty("properties").EnumerateObject())
            {
                Assert.True(property.Value.TryGetProperty("description", out var description), $"{tool.Name}.{property.Name}: no description");
                Assert.Empty(DescriptionLint.Problems(description.GetString(), 600, names));
            }
        }
    }

    private static void AssertStatelessAndSmall(RecordingHandler recorder)
    {
        Assert.NotEmpty(recorder.Responses);
        Assert.All(recorder.Responses, r =>
        {
            Assert.False(r.SessionId, "Mcp-Session-Id was sent");
            Assert.True(r.Bytes <= ToolResults.MaxResultBytes, $"a response of {r.Bytes} bytes");
        });
    }

    private static HttpRequestMessage Rpc(string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        return request;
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
