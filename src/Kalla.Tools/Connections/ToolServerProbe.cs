using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using Kalla.Domain.Tools;
using Kalla.Tools.Auth;
using Kalla.Tools.Verification;

namespace Kalla.Tools.Connections;

/// <summary>What a server listed: its tools (each hashed, tools design §4.4), instructions, protocol version and <c>serverInfo</c>.</summary>
public sealed record ServerListing(IReadOnlyList<ListedTool> Tools, string? Instructions, string? ProtocolVersion, JsonElement? ServerInfo);

/// <summary>
/// One short-lived connection to a tool server outside the pool (tools design §4.2, §4.4): the admin's discovery, connection
/// test and drift polling (B-91). The same rules as a pooled client (Streamable HTTP only, no client capabilities, the
/// credential per request, the hosted-subnet check on the connection, no redirects or cookies), but no verification on
/// connect: discovery lists a server whose tools are not registered yet, and the drift leader verifies on its own.
/// </summary>
public sealed class ToolServerProbe(
    HostedEndpointGuard guard, IToolCredentialResolver resolver, ToolRefusals refusals, ToolDisableList disabled, ILoggerFactory loggers, TimeProvider time)
{
    /// <summary>The longest a probe may take, connection and listing together.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly string ClientVersion =
        (typeof(ToolServerProbe).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>Connects, lists every page of <c>tools/list</c> (at most 500 tools) and closes.</summary>
    public Task<ServerListing> ListAsync(ToolServerEntry server, CancellationToken cancellationToken) =>
        UseAsync(server, async (client, ct) =>
        {
            var tools = await DefinitionVerifier.ListAsync(client, ct);
            JsonElement? info = client.ServerInfo is null ? null : JsonSerializer.SerializeToElement(client.ServerInfo, McpJsonUtilities.DefaultOptions);
            return new ServerListing(tools, client.ServerInstructions, client.NegotiatedProtocolVersion, info);
        }, cancellationToken);

    /// <summary>Runs <paramref name="action"/> on a new connection to <paramref name="server"/>, closed afterwards.</summary>
    public async Task<T> UseAsync<T>(ToolServerEntry server, Func<McpClient, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(action);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        if (!Uri.TryCreate(server.Url, UriKind.Absolute, out var endpoint))
        {
            throw new ToolConnectionException(ToolConnectionException.UrlRefused, "The tool server's URL is not absolute.");
        }

        guard.CheckUrl(endpoint);
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            MaxResponseHeadersLength = 32,
            ConnectCallback = guard.ConnectAsync,
        };
        var http = new HttpClient(new ToolAuthHandler(server, resolver, refusals, disabled, time) { InnerHandler = sockets }) { Timeout = Timeout };
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = server.Slug,
            EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, loggers, ownsHttpClient: true);

        McpClient? client = null;
        try
        {
            client = await McpClient.CreateAsync(transport, new McpClientOptions
            {
                ClientInfo = new() { Name = "kalla-tools", Version = ClientVersion },
                DiscoverProbeTimeout = TimeSpan.FromSeconds(2),
                InitializationTimeout = TimeSpan.FromSeconds(5),
                Capabilities = new(),
            }, loggers, timeout.Token);
            return await action(client, timeout.Token);
        }
        catch (Exception e) when (McpClientPool.Refusal(e) is { } refusal && !ReferenceEquals(refusal, e))
        {
            // The connect callback's and the auth handler's refusals arrive wrapped by the HTTP stack and the SDK.
            ExceptionDispatchInfo.Throw(refusal);
            throw;
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }
            else
            {
                await transport.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// A failed probe as one short reason for the admin (never the server's text): the hub's own refusal code
    /// (<c>url_refused</c>, <c>outside_hosted_network</c>, <c>redirect_refused</c>, <c>too_many_tools</c>, <c>token_failed</c>,
    /// <c>credential_unavailable</c>), else <c>unauthorized</c>, <c>forbidden</c>, <c>transport_unsupported</c>, <c>timeout</c>,
    /// <c>unreachable</c> or <c>protocol_error</c>.
    /// </summary>
    public static string ReasonOf(Exception e)
    {
        ArgumentNullException.ThrowIfNull(e);
        switch (McpClientPool.Refusal(e))
        {
            case ToolConnectionException c:
                return c.Code;
            case ToolAuthException a:
                return a.Code;
        }

        for (var current = e; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }:
                    return "unauthorized";
                case HttpRequestException { StatusCode: HttpStatusCode.Forbidden }:
                    return "forbidden";
                case HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.UnsupportedMediaType }:
                    // Not a Streamable HTTP endpoint (a legacy HTTP+SSE server answers its POST like this, tools design §4.2).
                    return "transport_unsupported";
                case OperationCanceledException or TimeoutException:
                    return "timeout";
                case HttpRequestException:
                    return "unreachable";
            }
        }

        return "protocol_error";
    }
}
