extern alias fakegateway;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Kalla.TestKit;
using FakeGatewayProgram = fakegateway::Program;

namespace Kalla.AdminApi.Tests;

/// <summary>The admin API as kalla-admin on a FakeGateway in process, with kalla-admin's credential key (identity design §4.7).</summary>
public static class AdminGateway
{
    /// <summary>kalla-admin's credential key: one key at every ceiling up to its maximum.</summary>
    public const string AdminKey = FakeGateway.AdminCredentialKey;

    /// <summary>The FakeGateway (<see cref="FakeGateway.Create"/>) that knows <see cref="AdminKey"/>, and <paramref name="configure"/>'s settings.</summary>
    public static WebApplicationFactory<FakeGatewayProgram> Create(Action<IWebHostBuilder>? configure = null) => FakeGateway.Create(web =>
    {
        web.UseSetting("FakeGateway:CredentialKeys:admin:Key", AdminKey);
        configure?.Invoke(web);
    });

    /// <summary>
    /// <paramref name="admin"/> with <see cref="AdminKey"/> on <paramref name="gateway"/>: the gateway clients named in
    /// <paramref name="clients"/> go to it, and <paramref name="configureClients"/> adds those with a handler of their own (and any other
    /// test service). The credential key's ceiling is known from the start (<see cref="GatewayTestCeiling"/>), unless
    /// <paramref name="credentialCeiling"/> is false for a test that reads the gateway's context itself.
    /// </summary>
    public static WebApplicationFactory<Program> AdminWith(this WebApplicationFactory<Program> admin, WebApplicationFactory<FakeGatewayProgram> gateway,
        string[] clients, Action<IServiceCollection>? configureClients = null, bool credentialCeiling = true) =>
        admin.WithWebHostBuilder(web =>
        {
            web.UseSetting("Gateway:BaseUrl", "http://fake-gateway/");
            web.UseSetting("Gateway:Key", AdminKey);
            web.ConfigureTestServices(services =>
            {
                if (credentialCeiling)
                {
                    services.UseGatewayCredentialCeiling();
                }

                foreach (var name in clients)
                {
                    services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => gateway.Server.CreateHandler());
                }

                configureClients?.Invoke(services);
            });
        });
}
