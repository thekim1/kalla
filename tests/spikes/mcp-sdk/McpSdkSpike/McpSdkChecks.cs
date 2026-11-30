using System.Collections.Concurrent;
using System.ComponentModel;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpSdkSpike;

[McpServerToolType]
public sealed class SpikeTools
{
    public static TaskCompletionSource Started { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static TaskCompletionSource Cancelled { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [McpServerTool(Name = "echo", ReadOnly = true, Idempotent = true, OpenWorld = false), Description("Echoes the text.")]
    public static string Echo(string text) => text;

    [McpServerTool(Name = "slow", ReadOnly = true), Description("Waits until cancelled.")]
    public static async Task<string> Slow(CancellationToken ct)
    {
        Started.TrySetResult();
        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException)
        {
            Cancelled.TrySetResult();
            throw;
        }

        return "never";
    }

    [McpServerTool(Name = "progress", ReadOnly = true), Description("Reports progress twice.")]
    public static async Task<string> Progress(IProgress<ProgressNotificationValue> progress, CancellationToken ct)
    {
        progress.Report(new ProgressNotificationValue { Progress = 1, Total = 2, Message = "halfway" });
        await Task.Delay(50, ct);
        progress.Report(new ProgressNotificationValue { Progress = 2, Total = 2, Message = "done" });
        return "ok";
    }
}

internal sealed class CollectingProgress : IProgress<ProgressNotificationValue>
{
    public ConcurrentQueue<ProgressNotificationValue> Values { get; } = new();
    public void Report(ProgressNotificationValue value) => Values.Enqueue(value);
}

/// <summary>To-verify #53 against ModelContextProtocol 2.4.0 (B-84). Each test names the design rule it checks.</summary>
public sealed class McpSdkChecks
{
    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes(new string('k', 64)));
    private const string Issuer = "https://keycloak.test/realms/rag";
    private const string Audience = "kalla-api";

    private static Task<TestHost> StatelessServerAsync(Action<IMcpServerBuilder>? configure = null) =>
        TestHost.StartAsync(
            s =>
            {
                var b = s.AddMcpServer(o => o.ServerInfo = new() { Name = "spike", Version = "1" })
                    .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless);
                if (configure is null)
                {
                    b.WithTools<SpikeTools>();
                }
                else
                {
                    configure(b);
                }
            },
            app => app.MapMcp("/mcp"));

    // tools §7.3: McpAuthenticationHandler as the challenge scheme, our JWT bearer as the authenticate scheme.
    [Fact]
    public async Task Mcp_authentication_handler_challenges_beside_our_jwt_bearer()
    {
        await using var host = await TestHost.StartAsync(
            s =>
            {
                s.AddAuthentication(o =>
                    {
                        o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                        o.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
                    })
                    .AddJwtBearer(o =>
                    {
                        o.MapInboundClaims = false;
                        o.TokenValidationParameters = new TokenValidationParameters
                        {
                            ValidIssuer = Issuer,
                            ValidAudience = Audience,
                            IssuerSigningKey = SigningKey,
                        };
                    })
                    .AddMcp(o => o.ResourceMetadata = new ProtectedResourceMetadata
                    {
                        AuthorizationServers = [Issuer],
                        ScopesSupported = ["Mcp.Use"],
                    });
                s.AddAuthorization(o => o.AddPolicy("McpUse", p => p.RequireAuthenticatedUser()));
                s.AddMcpServer().WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless).WithTools<SpikeTools>();
            },
            app =>
            {
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapMcp("/mcp").RequireAuthorization("McpUse");
            });

        using var http = new HttpClient { BaseAddress = host.BaseUri };
        var ct = TestContext.Current.CancellationToken;

        // No token: 401 with the RFC 9728 pointer from the MCP handler.
        using var anonymous = await http.PostAsync("/mcp", JsonBody("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var challenge = anonymous.Headers.WwwAuthenticate.ToString();
        Assert.Contains("Bearer", challenge, StringComparison.Ordinal);
        Assert.Contains($"resource_metadata=\"{host.BaseUri}.well-known/oauth-protected-resource/mcp\"", challenge, StringComparison.Ordinal);

        // The metadata document at the default path, resource inferred from the request.
        using var metadata = JsonDocument.Parse(await http.GetStringAsync("/.well-known/oauth-protected-resource/mcp", ct));
        Assert.Equal($"{host.BaseUri}mcp", metadata.RootElement.GetProperty("resource").GetString());
        Assert.Equal(Issuer, metadata.RootElement.GetProperty("authorization_servers")[0].GetString());
        Assert.Equal("Mcp.Use", metadata.RootElement.GetProperty("scopes_supported")[0].GetString());

        // A token with the wrong audience: our JWT bearer rejects it, the MCP handler answers the challenge.
        using var wrong = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonBody("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""") };
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("someone-else"));
        using var wrongResponse = await http.SendAsync(wrong, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResponse.StatusCode);
        Assert.Contains("resource_metadata=", wrongResponse.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);

        // A valid token: the SDK client lists the tools.
        var handler = new BearerHandler(Token(Audience));
        await using var client = await Clients.ConnectAsync(new Uri(host.BaseUri, "mcp"), handler);
        var tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Contains(tools, t => t.Name == "echo");
    }

    // tools §4.7 step 4: cancelling CallToolAsync cancels the request. Over Streamable HTTP the SDK aborts the POST
    // and sends no notifications/cancelled (csharp-sdk #1917 "Scope", #1377); a stateless server's handler is cancelled
    // by the abort.
    [Fact]
    public async Task Cancelling_CallToolAsync_aborts_the_post_and_cancels_a_stateless_tool_without_notifications_cancelled()
    {
        SpikeTools.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SpikeTools.Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await StatelessServerAsync();
        var recorder = new RecordingHandler();
        await using var client = await Clients.ConnectAsync(new Uri(host.BaseUri, "mcp"), recorder);

        using var cts = new CancellationTokenSource();
        var call = client.CallToolAsync("slow", new Dictionary<string, object?>(), cancellationToken: cts.Token).AsTask();
        await SpikeTools.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await SpikeTools.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Give a fire-and-forget notification time to reach the wire, then check none was sent.
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(recorder.Posted, b => b.Contains("\"notifications/cancelled\"", StringComparison.Ordinal));
    }

    // tools §4.2: tools/list pages are followed by ListToolsAsync.
    [Fact]
    public async Task ListToolsAsync_follows_every_page()
    {
        var cursors = new ConcurrentQueue<string?>();
        await using var host = await StatelessServerAsync(b => b.WithListToolsHandler((request, _) =>
        {
            cursors.Enqueue(request.Params?.Cursor);
            var page = int.Parse(request.Params?.Cursor ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            var tools = Enumerable.Range(page * 2, 2).Select(i => new Tool
            {
                Name = $"tool_{i}",
                InputSchema = JsonDocument.Parse("""{"type":"object"}""").RootElement,
            }).ToList();
            return ValueTask.FromResult(new ListToolsResult { Tools = tools, NextCursor = page < 2 ? (page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null });
        }));
        await using var client = await Clients.ConnectAsync(new Uri(host.BaseUri, "mcp"), new RecordingHandler());

        var all = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["tool_0", "tool_1", "tool_2", "tool_3", "tool_4", "tool_5"], all.Select(t => t.Name).ToArray());
        Assert.Equal([null, "1", "2"], cursors.ToArray());
    }

    // tools §4.7 / knowledge §14: notifications/progress reach the caller from a stateless server.
    [Fact]
    public async Task Progress_notifications_arrive_from_a_stateless_server()
    {
        await using var host = await StatelessServerAsync();
        await using var client = await Clients.ConnectAsync(new Uri(host.BaseUri, "mcp"), new RecordingHandler());
        var progress = new CollectingProgress();

        var result = await client.CallToolAsync("progress", new Dictionary<string, object?>(), progress, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(["halfway", "done"], progress.Values.Select(v => v.Message).ToArray());
        Assert.Equal("2026-07-28", client.NegotiatedProtocolVersion);
    }

    // tools §4.3: a pooled client against a stateful 2025-11-25 server, after the server lost the session (404).
    [Fact]
    public async Task Pooled_client_sees_the_session_404_and_a_new_client_works()
    {
        static Task<TestHost> StatefulAsync() => TestHost.StartAsync(
            s => s.AddMcpServer().WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateful).WithTools<SpikeTools>(),
            app => app.MapMcp("/mcp"));

        var ct = TestContext.Current.CancellationToken;
        await using var first = await StatefulAsync();
        var recorder = new RecordingHandler();
        await using var pooled = await Clients.ConnectAsync(new Uri(first.BaseUri, "mcp"), recorder);

        // ProtocolVersion unset: the 2026-07-28 probe is refused and the client falls back to initialize with a session.
        Assert.Equal("2025-11-25", pooled.NegotiatedProtocolVersion);
        Assert.NotNull(pooled.SessionId);
        await pooled.CallToolAsync("echo", new Dictionary<string, object?> { ["text"] = "a" }, cancellationToken: ct);

        // The server restarts (another process, no sessions): the pooled client's next request gets 404.
        await using var second = await StatefulAsync();
        recorder.Redirect = second.BaseUri;
        // Not ClientTransportClosedException: the failed call surfaces as HttpRequestException with the 404.
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() =>
            pooled.CallToolAsync("echo", new Dictionary<string, object?> { ["text"] = "b" }, cancellationToken: ct).AsTask());
        Assert.Equal(HttpStatusCode.NotFound, failure.StatusCode);
        Assert.Contains(404, recorder.Statuses);
        TestContext.Current.TestOutputHelper!.WriteLine($"call after 404 threw {failure.GetType().FullName}: {failure.Message}");

        var completion = await pooled.Completion.WaitAsync(TimeSpan.FromSeconds(5), ct);
        var http = Assert.IsType<HttpClientCompletionDetails>(completion);
        Assert.Equal(HttpStatusCode.NotFound, http.HttpStatusCode);
        Assert.IsType<McpException>(completion.Exception);
        TestContext.Current.TestOutputHelper!.WriteLine($"completion exception {completion.Exception?.GetType().FullName}: {completion.Exception?.Message}");

        // The pool's rule: recreate once. A new client on the same endpoint works.
        await using var fresh = await Clients.ConnectAsync(new Uri(first.BaseUri, "mcp"), recorder);
        var result = await fresh.CallToolAsync("echo", new Dictionary<string, object?> { ["text"] = "c" }, cancellationToken: ct);
        Assert.Equal("c", Assert.IsType<TextContentBlock>(result.Content.Single()).Text);
    }

    private static StringContent JsonBody(string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        content.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        return content;
    }

    private static string Token(string audience) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        Issuer, audience, [new Claim("sub", "user-1"), new Claim("azp", "mcp-client")],
        DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256)));

    private sealed class BearerHandler(string token) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
