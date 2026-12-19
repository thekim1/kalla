using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Engine;
using Kalla.Worker.Parsing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The worker's checks of the parser and the renderer (K-1; proposal health-page, *The design* 1), which reach the worker's
/// readiness and its row on the health page: healthy when the part answers, degraded (never unhealthy, so the worker stays
/// ready) when it is not ready or unreachable, and descriptions that never carry an address or a secret path.
/// </summary>
public sealed class WorkerDependencyHealthTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_parser_check_follows_the_parsers_readiness_and_degrades_when_it_is_gone()
    {
        (await ParserCheckAsync(_ => new HttpResponseMessage(HttpStatusCode.OK))).ShouldBe((HealthStatus.Healthy, ParserHealthCheck.Ready));
        (await ParserCheckAsync(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).ShouldBe((HealthStatus.Degraded, ParserHealthCheck.NotReady));
        (await ParserCheckAsync(_ => throw new HttpRequestException("Connection refused (kalla-parser:8000)")))
            .ShouldBe((HealthStatus.Degraded, ParserHealthCheck.Unreachable));

        var none = await new ParserHealthCheck(new ServiceCollection().BuildServiceProvider()).CheckHealthAsync(new HealthCheckContext(), Ct);
        (none.Status, none.Description).ShouldBe((HealthStatus.Degraded, ParserHealthCheck.NotConfigured));
    }

    [Fact]
    public async Task The_parser_check_asks_the_parsers_readiness_path()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        await Check(handler).CheckHealthAsync(new HealthCheckContext(), Ct);

        handler.Requests.Single().Path.ShouldBe("/health/ready");
    }

    [Fact]
    public async Task The_renderer_check_connects_to_the_endpoints_port_and_never_names_it()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var up = await RendererCheckAsync($"ws://127.0.0.1:{port}/secret-path");
        up.ShouldBe((HealthStatus.Healthy, RendererHealthCheck.Reachable));

        listener.Stop();
        var down = await RendererCheckAsync($"ws://127.0.0.1:{port}/secret-path");
        down.ShouldBe((HealthStatus.Degraded, RendererHealthCheck.Unreachable));
        down.Description!.ShouldNotContain("secret-path");

        (await RendererCheckAsync(null)).ShouldBe((HealthStatus.Healthy, RendererHealthCheck.NotConfigured));
    }

    private static async Task<(HealthStatus Status, string? Description)> ParserCheckAsync(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var result = await Check(new StubHandler(request => Task.FromResult(answer(request)))).CheckHealthAsync(new HealthCheckContext(), Ct);
        return (result.Status, result.Description);
    }

    private static ParserHealthCheck Check(StubHandler handler)
    {
        var services = new ServiceCollection()
            .AddSingleton(new ParserClient(new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("http://parser/") }))
            .BuildServiceProvider();
        return new ParserHealthCheck(services);
    }

    private static async Task<(HealthStatus Status, string? Description)> RendererCheckAsync(string? endpoint)
    {
        var result = await new RendererHealthCheck(Options.Create(new RenderOptions { Endpoint = endpoint }))
            .CheckHealthAsync(new HealthCheckContext(), Ct);
        return (result.Status, result.Description);
    }
}
