using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace McpSdkSpike;

/// <summary>A real Kestrel server on 127.0.0.1 with a random port, so SSE responses and aborts behave as on the wire.</summary>
internal sealed class TestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private TestHost(WebApplication app, Uri baseUri)
    {
        _app = app;
        BaseUri = baseUri;
    }

    public Uri BaseUri { get; }

    public static async Task<TestHost> StartAsync(Action<IServiceCollection> services, Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        services(builder.Services);
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>Records every JSON-RPC body the client POSTs and every status code it gets back.</summary>
internal sealed class RecordingHandler() : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false })
{
    public ConcurrentQueue<string> Posted { get; } = new();
    public ConcurrentQueue<int> Statuses { get; } = new();
    public Uri? Redirect { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not null)
        {
            Posted.Enqueue(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        if (Redirect is not null && request.RequestUri is not null)
        {
            // The pooled client's endpoint now answers from another process (a restarted server).
            request.RequestUri = new UriBuilder(request.RequestUri) { Port = Redirect.Port }.Uri;
        }

        var response = await base.SendAsync(request, cancellationToken);
        Statuses.Enqueue((int)response.StatusCode);
        return response;
    }
}

internal static class Clients
{
    public static async Task<McpClient> ConnectAsync(Uri endpoint, HttpMessageHandler handler, string? protocolVersion = null)
    {
        // As tools design §4.2: Streamable HTTP only, no standalone GET stream, ProtocolVersion unset.
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = "spike",
            ConnectionTimeout = TimeSpan.FromSeconds(3),
            EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, new HttpClient(handler, disposeHandler: false), LoggerFactory.Create(_ => { }), ownsHttpClient: true);

        return await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "kalla-tools", Version = "0.0.0-spike" },
            ProtocolVersion = protocolVersion,
            DiscoverProbeTimeout = TimeSpan.FromSeconds(2),
            InitializationTimeout = TimeSpan.FromSeconds(5),
            Capabilities = new(),
        }, LoggerFactory.Create(_ => { }), TestContext.Current.CancellationToken);
    }
}
