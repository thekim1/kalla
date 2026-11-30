extern alias fakegateway;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Kalla.TestKit;

/// <summary>
/// The FakeGateway in process. As a class fixture (<c>new FakeGateway()</c>) it has the three per-level dev keys, the api's, the
/// worker's (up to <c>Eu</c>) and the admin's credential keys (the admin's with <c>organisation.read</c>) (repo-and-deployment
/// §4.3); <see cref="Create"/> is the fake on its own defaults, for tests that set the keys they use. A test project's
/// fixture derives from it to add settings (the worker tests' assembly fixture).
/// </summary>
public class FakeGateway : WebApplicationFactory<fakegateway::Program>
{
    public const string OnPremKey = "fake-onprem-key-0123456789";
    public const string EuKey = "fake-eu-key-0123456789";
    public const string ExternalKey = "fake-external-key-0123456789";
    public const string ApiCredentialKey = "fake-api-credential-key-0123456789";
    public const string WorkerCredentialKey = "fake-worker-credential-key-0123456789";
    public const string AdminCredentialKey = "fake-admin-credential-key-0123456789";

    /// <summary>The FakeGateway in the Development environment on its own settings, and <paramref name="configure"/>'s.</summary>
    public static WebApplicationFactory<fakegateway::Program> Create(Action<IWebHostBuilder>? configure = null) =>
        new WebApplicationFactory<fakegateway::Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Development");
            configure?.Invoke(web);
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FakeGateway:Keys:OnPrem"] = OnPremKey,
            ["FakeGateway:Keys:Eu"] = EuKey,
            ["FakeGateway:Keys:External"] = ExternalKey,
            ["FakeGateway:CredentialKeys:api:Key"] = ApiCredentialKey,
            ["FakeGateway:CredentialKeys:worker:Key"] = WorkerCredentialKey,
            ["FakeGateway:CredentialKeys:worker:MaxResidency"] = "Eu",
            ["FakeGateway:CredentialKeys:admin:Key"] = AdminCredentialKey,
            ["FakeGateway:CredentialKeys:admin:Scopes:0"] = "organisation.read",
            ["FakeGateway:StallSeconds"] = "1",
        }));
    }
}
