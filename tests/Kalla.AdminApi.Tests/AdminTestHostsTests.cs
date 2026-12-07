using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Persistence;
using Kalla.ServiceDefaults;
using Kalla.Tools.Audit;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Setup;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// K-16: the admin API's test host runs the hosted services a request needs and none of the background services, which
/// start work of their own on the shared database; a test that names one gets it.
/// </summary>
[Collection(AdminDatabaseGroup2.Name)]
public sealed class AdminTestHostsTests(AdminDatabaseFixture database)
{
    /// <summary>What a request needs (<see cref="AdminTestHosts"/> says why each stays).</summary>
    private static readonly Type[] Kept =
    [
        typeof(SchemaAdmissionService), typeof(SetupStartup), typeof(GatewayContextReader), typeof(ShutdownDrain), typeof(ToolCallAuditWriter),
    ];

    [Fact]
    public async Task The_default_test_host_runs_only_the_services_a_request_needs()
    {
        await using var factory = database.Factory();

        Hosted(factory).ShouldBe(Kept, ignoreOrder: true);
    }

    [Fact]
    public async Task A_test_that_names_a_background_service_gets_it()
    {
        await using var factory = database.Factory([typeof(OrganisationSync)]);

        Hosted(factory).ShouldBe(Kept.Append(typeof(OrganisationSync)), ignoreOrder: true);
    }

    [Fact]
    public void A_service_that_is_not_a_background_service_is_refused() =>
        Should.Throw<ArgumentException>(() => AdminTestHosts.New([typeof(ShutdownDrain)]));

    /// <summary>The admin's own hosted services; the framework's (the web host, telemetry, the health publisher) are left out.</summary>
    private static Type[] Hosted(WebApplicationFactory<Program> factory) =>
        [.. factory.Services.GetServices<IHostedService>().Select(s => s.GetType()).Where(t => t.Namespace?.StartsWith("Kalla.", StringComparison.Ordinal) == true)];
}
