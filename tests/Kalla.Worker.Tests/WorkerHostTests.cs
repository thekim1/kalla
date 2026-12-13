using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Gateway;
using Kalla.ServiceDefaults;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Tests;

/// <summary>
/// K-15: the test worker runs the hosted services the tests rely on and none of the schedulers and
/// sweepers, which enqueue work of their own once their timer fires; a test that names one gets it.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class WorkerHostTests(RagDatabaseFixture database) : EngineTest(database.ResetAsync)
{
    /// <summary>
    /// What the tests rely on: the job loop (dispatcher, heartbeat and its registration), the reaper (the lease tests), the
    /// run finalizer (every engine test that waits for a run), the frontier releaser (every crawl and URL list), the config version monitor, the gateway context reader, the
    /// platform crawl settings source and the shutdown drain; and the maintenance service, which <c>Worker:Maintenance =
    /// false</c> keeps idle.
    /// </summary>
    private static readonly Type[] Kept =
    [
        typeof(JobDispatcher), typeof(WorkerHeartbeat), typeof(JobReaperService), typeof(RunFinalizer), typeof(FrontierReleaserService),
        typeof(ConfigVersionMonitor), typeof(GatewayContextReader), typeof(PlatformCrawlSettingsSource), typeof(ShutdownDrain), typeof(MaintenanceService),
    ];

    [Fact]
    public async Task The_default_test_worker_runs_only_the_services_the_tests_rely_on()
    {
        await using var worker = await WorkerHost.StartAsync(database, settings: Settings(), engine: true);

        Hosted(worker).ShouldBe(Kept, ignoreOrder: true);
    }

    [Fact]
    public async Task A_test_that_names_a_background_service_gets_it()
    {
        await using var worker = await WorkerHost.StartAsync(database, settings: Settings(), engine: true, background: [typeof(SyncScheduler)]);

        Hosted(worker).ShouldBe(Kept.Append(typeof(SyncScheduler)), ignoreOrder: true);
    }

    /// <summary>The worker's own hosted services; the framework's (the web host, telemetry, the health publisher) are left out.</summary>
    private static Type[] Hosted(WorkerHost worker) =>
        [.. worker.Services.GetServices<IHostedService>().Select(s => s.GetType()).Where(t => t.Namespace?.StartsWith("Kalla.", StringComparison.Ordinal) == true)];

    /// <summary>The engine's settings, with the malware scan off so that its start-up notice is registered too.</summary>
    private Dictionary<string, string?> Settings() => new()
    {
        ["Gateway:BaseUrl"] = "http://fake-gateway",
        ["Gateway:Key"] = FakeGateway.WorkerCredentialKey,
        ["BlobStore:Root"] = BlobRoot.FullName,
        ["ClamAv:Mode"] = "off",
    };
}
