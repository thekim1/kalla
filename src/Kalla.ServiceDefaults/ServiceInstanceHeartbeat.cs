using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kalla.ServiceDefaults;

/// <summary>One readiness check's result as the health page shows it: its name, status and a short description.</summary>
/// <param name="Name">The check's registered name (<c>config</c>, <c>clamav</c>, …).</param>
/// <param name="Status"><c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</param>
/// <param name="Description">The check's own fixed text, at most <see cref="ServiceInstanceHeartbeat.MaxDescriptionLength"/>
/// characters; never an exception's message.</param>
public sealed record ServiceCheck(string Name, string Status, string? Description);

/// <summary>One heartbeat of this process (K-1, the health page): who it is and what its readiness checks say now.</summary>
public sealed record ServiceInstanceBeat(
    Guid InstanceId, string Role, string Slot, string BuildVersion, DateTimeOffset StartedAt, IReadOnlyList<ServiceCheck> Checks);

/// <summary>Where a heartbeat is written: <c>config."ServiceInstances"</c>, the process's own row (Kalla.Infrastructure).</summary>
public interface IServiceInstanceStore
{
    /// <summary>Inserts the instance's row or refreshes it: <c>LastHeartbeatAt</c>, the version, the slot and the checks.</summary>
    Task WriteAsync(ServiceInstanceBeat beat, CancellationToken cancellationToken);
}

/// <summary>
/// This process as the health page knows it: a new v7 id per start, the service's database role, its slot (the deployment's
/// <c>OTEL_SERVICE_INSTANCE_ID</c>: <c>kalla-api</c> or <c>kalla-api-b</c> with compose.rolling.yaml, the pod's name in
/// Kubernetes; else <c>OTEL_SERVICE_NAME</c>, else the host name), its build and when it started.
/// </summary>
public sealed class ServiceInstanceIdentity(string role, string slot, string buildVersion, DateTimeOffset startedAt)
{
    /// <summary>The longest slot and build version kept (the columns' lengths).</summary>
    public const int MaxLength = 200;

    public Guid InstanceId { get; } = Guid.CreateVersion7();
    public string Role { get; } = role;
    public string Slot { get; } = Cut(slot);
    public string BuildVersion { get; } = Cut(buildVersion);
    public DateTimeOffset StartedAt { get; } = startedAt;

    /// <summary>The entry assembly's informational version, as <c>/version</c> shows it.</summary>
    public static string EntryBuildVersion() =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
        ?? "unknown";

    /// <summary>
    /// The slot from configuration: <c>OTEL_SERVICE_INSTANCE_ID</c> when set (compose.rolling.yaml's <c>kalla-api-b</c>, a pod's
    /// name), else <c>OTEL_SERVICE_NAME</c> (the one slot of a stack without the rolling overlay: <c>kalla-api</c>), else the host
    /// name, not a container id that changes with every recreate unless nothing else is known.
    /// </summary>
    public static string SlotFrom(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        foreach (var key in (string[])["OTEL_SERVICE_INSTANCE_ID", "OTEL_SERVICE_NAME"])
        {
            if (!string.IsNullOrWhiteSpace(configuration[key]))
            {
                return configuration[key]!.Trim();
            }
        }

        return Environment.MachineName;
    }

    private static string Cut(string value) => value.Length <= MaxLength ? value : value[..MaxLength];
}

/// <summary>
/// The health page's heartbeat (K-1; proposal health-page, *The design* 1): at start and then every 30 s, runs this
/// service's readiness checks (the ones <c>/health/ready</c> runs) and writes the results to its own row of
/// <c>config."ServiceInstances"</c>, so kalla-admin sees every service without reaching across networks. A check's
/// description is kept only as the check wrote it: when the check threw, the row says so and names the exception's type,
/// never its message (it can hold a host, a connection string or a path). A failed write is logged and tried again at the
/// next tick. The row is not removed at a stop: a gone instance stays <i>silent</i> until the nightly purge, 24 hours on.
/// </summary>
public sealed partial class ServiceInstanceHeartbeat(
    HealthCheckService health,
    IServiceInstanceStore store,
    ServiceInstanceIdentity identity,
    TimeProvider time,
    ILogger<ServiceInstanceHeartbeat> logger) : BackgroundService
{
    /// <summary>How often the row is refreshed; the page calls an instance silent after 2 minutes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>The longest run of the checks one heartbeat waits for; a check still running then is reported unhealthy.</summary>
    public static readonly TimeSpan ChecksTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The longest description kept.</summary>
    public const int MaxDescriptionLength = 300;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await BeatAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await BeatAsync(stoppingToken);
        }
    }

    /// <summary>One heartbeat: never throws, except on shutdown.</summary>
    internal async Task BeatAsync(CancellationToken cancellationToken)
    {
        try
        {
            await WriteOnceAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The exception's type and SQL state only: a database error's message can name the host.
            LogBeatFailed(logger, ex is System.Data.Common.DbException { SqlState: { } state } ? $"{ex.GetType().Name} (SQL state {state})" : ex.GetType().Name,
                identity.InstanceId);
        }
    }

    /// <summary>Runs the readiness checks and writes the row.</summary>
    public async Task WriteOnceAsync(CancellationToken cancellationToken)
    {
        HealthReport report;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(ChecksTimeout);
            try
            {
                report = await health.CheckHealthAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                report = new HealthReport(new Dictionary<string, HealthReportEntry>
                {
                    ["checks"] = new(HealthStatus.Unhealthy, "The readiness checks did not finish in time.", ChecksTimeout, null, null),
                }, ChecksTimeout);
            }
        }

        await store.WriteAsync(new ServiceInstanceBeat(identity.InstanceId, identity.Role, identity.Slot, identity.BuildVersion,
            identity.StartedAt, ChecksOf(report)), cancellationToken);
    }

    /// <summary>The report's checks by name, each with its status and a description fit to store (see the class).</summary>
    public static IReadOnlyList<ServiceCheck> ChecksOf(HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return [.. report.Entries
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .Select(e => new ServiceCheck(e.Key, StatusName(e.Value.Status), DescriptionOf(e.Value)))];
    }

    /// <summary><c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</summary>
    public static string StatusName(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => "healthy",
        HealthStatus.Degraded => "degraded",
        _ => "unhealthy",
    };

    private static string? DescriptionOf(HealthReportEntry entry)
    {
        // A check that threw: HealthCheckService copies the exception's message into the description.
        if (entry.Exception is { } exception)
        {
            return exception is OperationCanceledException ? "The check timed out." : $"The check failed ({exception.GetType().Name}).";
        }

        if (string.IsNullOrWhiteSpace(entry.Description))
        {
            return null;
        }

        var text = string.Concat(entry.Description.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        if (text.Length <= MaxDescriptionLength)
        {
            return text;
        }

        // Never half a surrogate pair: jsonb would refuse it.
        var cut = MaxDescriptionLength - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut] + "…";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The health heartbeat of instance {InstanceId} was not written ({Error}); the next one tries again")]
    private static partial void LogBeatFailed(ILogger logger, string error, Guid instanceId);
}

public static class ServiceInstanceHeartbeatExtensions
{
    /// <summary>
    /// Runs <see cref="ServiceInstanceHeartbeat"/> as database role <paramref name="role"/>. Register an
    /// <see cref="IServiceInstanceStore"/> too (<c>AddRagServiceInstance</c> in Kalla.Infrastructure does both).
    /// </summary>
    public static IHostApplicationBuilder AddServiceInstanceHeartbeat(this IHostApplicationBuilder builder, string role)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        var slot = ServiceInstanceIdentity.SlotFrom(builder.Configuration);
        if (builder.Services.Any(d => d.ServiceType == typeof(ServiceInstanceIdentity)))
        {
            return builder; // registered already: one heartbeat per process
        }

        builder.Services.AddSingleton(sp => new ServiceInstanceIdentity(role, slot, ServiceInstanceIdentity.EntryBuildVersion(),
            (sp.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow()));
        builder.Services.AddHostedService(sp => ActivatorUtilities.CreateInstance<ServiceInstanceHeartbeat>(sp, sp.GetService<TimeProvider>() ?? TimeProvider.System));
        return builder;
    }
}
