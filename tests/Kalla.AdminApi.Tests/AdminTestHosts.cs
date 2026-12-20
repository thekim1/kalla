using Kalla.TestKit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Handbook;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Pipelines;
using Kalla.AdminApi.Settings;
using Kalla.AdminApi.Skills;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// K-16: every admin API test host starts here (<see cref="New"/>). Of the hosted services it runs what a request needs: the
/// schema admission (the start's check that this build may run on the database's schema), setup mode's start
/// (<c>SetupStartup</c>: the opening and the setup code the setup tests read), the gateway context reader (the service's gateway ceiling and features), the shutdown
/// drain (the <c>shutdown</c> readiness check and the <c>Connection: close</c> of a stopping host) and the tool hub's audit
/// writer (it writes the audit rows the tool tests read and starts no work of its own). The admin has no config version
/// monitor (it applies no outbox). The background services of <c>AdminServices.cs</c> (<see cref="Background"/>) run only
/// when a test names them, and so does the health page's heartbeat (<c>Kalla.ServiceDefaults</c>, K-1): each starts work of its own on the collection's database (a sync, a queue's loop, a run left
/// unfinished, a timer).
/// </summary>
public static class AdminTestHosts
{
    /// <summary>The admin's background services, off in a test host unless the test names them.</summary>
    public static IReadOnlyList<Type> Background { get; } =
    [
        typeof(OrganisationSync), typeof(GatewayModelSync), typeof(AssistantTestRunner), typeof(SkillGateRunner), typeof(AnswerEvaluationService),
        typeof(RetentionService), typeof(PublishReportLinker), typeof(DefinitionDriftMonitor), typeof(HandbookSync),
        typeof(Kalla.ServiceDefaults.ServiceInstanceHeartbeat), // the health page's heartbeat (K-1): a timer writing the shared database
        typeof(Kalla.AdminApi.Home.MonitoringGauges), // the monitoring gauges: read the shared queue when the metrics are collected
    ];

    /// <summary>The admin API with no background service but those in <paramref name="background"/>; the services themselves stay for the endpoints.</summary>
    public static WebApplicationFactory<Program> New(IReadOnlyCollection<Type>? background = null)
    {
        if (background?.Except(Background).ToList() is [_, ..] unknown)
        {
            throw new ArgumentException($"Not a background service of the admin API: {string.Join(", ", unknown)}", nameof(background));
        }

        var off = Background.Except(background ?? []).ToHashSet();
        return new StartReportingFactory<Program>().WithWebHostBuilder(web => web.ConfigureTestServices(services =>
        {
            foreach (var hosted in services.Where(d => d.ServiceType == typeof(IHostedService) && !d.IsKeyedService
                         && ImplementationType(d) is { } type && off.Contains(type)).ToList())
            {
                services.Remove(hosted);
            }
        }));
    }

    /// <summary>
    /// A registration's implementation type; for a factory (<c>AddHostedService(sp => sp.GetRequiredService&lt;T&gt;())</c>)
    /// the factory's declared result, as <c>TryAddEnumerable</c> reads it.
    /// </summary>
    private static Type? ImplementationType(ServiceDescriptor descriptor) =>
        descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType() ?? descriptor.ImplementationFactory?.GetType().GenericTypeArguments[^1];
}
