using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Health;

/// <summary>A part's or an instance's state on Platform → Health (proposal health-page, <i>The design</i> 2).</summary>
public static class HealthStates
{
    public const string Healthy = "healthy";
    public const string Degraded = "degraded";
    public const string Unhealthy = "unhealthy";

    /// <summary>No heartbeat for <see cref="PlatformHealth.SilentAfter"/>.</summary>
    public const string Silent = "silent";

    /// <summary>A check status the page does not know counts as unhealthy.</summary>
    public static int Rank(string status) => status switch
    {
        Healthy => 0,
        Degraded => 1,
        _ => 2,
    };

    /// <summary>The worst of <paramref name="states"/> (an unknown one as unhealthy); healthy when there is none.</summary>
    public static string Worst(IEnumerable<string> states) => states.Select(Rank).DefaultIfEmpty(0).Max() switch
    {
        0 => Healthy,
        1 => Degraded,
        _ => Unhealthy,
    };
}

/// <summary>What a row of Platform → Health is.</summary>
public static class HealthPartKinds
{
    /// <summary>kalla-api per slot, kalla-admin, each worker instance: from <c>config."ServiceInstances"</c>.</summary>
    public const string Service = "service";

    /// <summary>The parser, the renderer and ClamAV, as the workers report them.</summary>
    public const string Dependency = "dependency";

    /// <summary>Postgres: the last migration applied (the schema version) and the server's version.</summary>
    public const string Database = "database";

    /// <summary>The AI gateway: its version and kalla-admin's last read of its context.</summary>
    public const string Gateway = "gateway";

    /// <summary>Each of <see cref="PlatformHealth.OwnToolServers"/> that is registered: the tool hub's last drift poll or connection test.</summary>
    public const string ToolServer = "tool_server";
}

/// <summary>One readiness check of an instance, as it wrote it.</summary>
public sealed record HealthCheckDto(string Name, string Status, string? Description);

/// <summary>
/// One process of a service part: its id (new per start), slot, build, start, last heartbeat (the database's clock), state, and
/// its checks. <see cref="Starting"/>: within <see cref="PlatformHealth.StartingGrace"/> of its start, when an unhealthy check
/// counts as degraded. <see cref="Replaced"/>: silent, and a live instance of the same service started after its last heartbeat.
/// </summary>
public sealed record HealthInstanceDto(Guid InstanceId, string Slot, string BuildVersion, DateTimeOffset StartedAt, DateTimeOffset LastHeartbeatAt, string State,
    bool Starting, bool Replaced, IReadOnlyList<HealthCheckDto> Checks);

/// <summary>
/// One row of Platform → Health. <see cref="Id"/> is stable across reads; <see cref="Service"/> the deployed service
/// (<c>kalla-api</c>, <c>kalla-worker</c>, <c>parser</c>, <c>postgres</c>, <c>gateway</c>, <c>kalla-mcp-kommun</c>, …) and
/// <see cref="Name"/> the row's own name (a slot, a worker's host). <see cref="Version"/> is the version the live instances report
/// when they agree (else the last one seen); <see cref="Versions"/> every version the live instances of the service report, more
/// than one being <see cref="VersionMismatch"/>. <see cref="Attention"/>: unhealthy, or silent and not replaced (Home's item).
/// <see cref="Checks"/> are the part's checks that are not healthy (or, for a dependency, the workers' reports); <see cref="Details"/>
/// the figures the page words by kind (<c>serverVersion</c>, <c>pending</c>, <c>unknown</c>, <c>failures</c>, <c>configured</c>,
/// <c>toolServerId</c>, <c>serverState</c>, <c>reason</c>, <c>checked</c>, <c>reporting</c>).
/// </summary>
public sealed record HealthPartDto(string Id, string Kind, string Service, string Name, string State, bool Attention, bool Replaced, string? Version,
    IReadOnlyList<string> Versions, bool VersionMismatch, DateTimeOffset? LastSeenAt, int LiveInstances, IReadOnlyList<HealthInstanceDto> Instances,
    IReadOnlyList<HealthCheckDto> Checks, IReadOnlyDictionary<string, string> Details);

/// <summary><c>GET /api/platform/health</c>: the parts, judged at <see cref="CheckedAt"/> (the database's clock).</summary>
public sealed record PlatformHealthDto(DateTimeOffset CheckedAt, int SilentAfterSeconds, IReadOnlyList<HealthPartDto> Parts);

/// <summary>The database part's inputs: the last migration applied, the server's version, and migrations pending or unknown to kalla-admin.</summary>
public sealed record DatabaseFacts(string? LastMigration, string ServerVersion, int Pending, int Unknown);

/// <summary>The gateway part's inputs: kalla-admin's context reads (the organisation sync) and the version it last read.</summary>
public sealed record GatewayFacts(bool Configured, string? Version, DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt, int ConsecutiveFailures);

/// <summary>
/// A registered server of <see cref="PlatformHealth.OwnToolServers"/> (<see cref="Service"/> its name there) and its last check
/// in this kalla-admin instance (null before the first).
/// </summary>
public sealed record ToolServerFacts(string Service, Guid Id, string State, DateTimeOffset? LastDiscoveredAt, ToolServerLastCheck? LastCheck);

/// <summary>
/// Platform → Health (proposal health-page, <i>The design</i> 2): every deployed part with its state and version, from the rows
/// each service writes (<c>config."ServiceInstances"</c>), the database, kalla-admin's view of the gateway and of the platform's
/// own tool servers. Nobody is polled across networks: the parser, the renderer and ClamAV are what the workers report.
/// <para>The rules (<see cref="Build"/>):</para>
/// <list type="bullet">
/// <item>An instance is <i>silent</i> when its last heartbeat is <see cref="SilentAfter"/> old or older, judged by the database's
/// clock (the one that wrote it); else its state is its worst check (a worker's <c>parser</c>, <c>renderer</c> and <c>clamav</c>
/// have rows of their own and do not count for it). Within <see cref="StartingGrace"/> of its start an unhealthy check counts as
/// degraded: the first heartbeat often comes before the <c>config</c> check is confirmed.</item>
/// <item>A service part is kalla-api or kalla-admin per slot, and each worker instance. Its state is the worst of its live
/// instances, or <i>silent</i> when none is live. A silent part is <i>replaced</i> when a live instance of the same service
/// started after it did (a restart, a rolling update, a pod with a new name): it stays on the page until the
/// nightly purge, 24 hours on, but raises nothing on Home.</item>
/// <item><i>Version mismatch</i>: the live instances of one service report more than one version; flagged on each of its parts.
/// Silent instances do not count, so an update leaves no mismatch once the old instances stop.</item>
/// <item>A dependency's state is the worst its live workers report (an unhealthy report of a starting worker as degraded); with
/// no live worker reporting it, <i>silent</i>, without Home's item (the worker's own row raises it).</item>
/// <item>The gateway's part follows kalla-admin's context reads and raises no item of its own: the organisation sync's
/// <c>sync_failing</c> does. A tool server that is not active is degraded at most.</item>
/// </list>
/// </summary>
public sealed partial class PlatformHealth(RagDbContext db, OrganisationSync organisation, GatewayFeatures features, DefinitionDriftMonitor monitor,
    ILogger<PlatformHealth> logger)
{
    /// <summary>No heartbeat for this long: silent (4 missed heartbeats at the 30-second interval).</summary>
    public static readonly TimeSpan SilentAfter = TimeSpan.FromMinutes(2);

    /// <summary>After a start, an unhealthy check counts as degraded this long.</summary>
    public static readonly TimeSpan StartingGrace = TimeSpan.FromSeconds(60);

    /// <summary>How long before a silent instance's last heartbeat its replacement may have started (a drain is 330 s at most).</summary>
    public static readonly TimeSpan ReplacementWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The hosted MCP servers of the deployment files, in the page's order, each by the host its registered address names
    /// (docs/tools.md: <c>https://kalla-mcp-kommun:8443/mcp</c>). One that is not registered has no row.
    /// </summary>
    public static IReadOnlyList<string> OwnToolServers { get; } = ["kalla-mcp-kommun", "kalla-mcp-evenemang"];

    /// <summary>The worker's checks of services it alone reaches, each a part of its own.</summary>
    public static IReadOnlyList<string> DependencyChecks { get; } = ["parser", "renderer", "clamav"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyDictionary<string, string> ServiceNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ServiceRoles.Api] = "kalla-api",
        [ServiceRoles.Admin] = "kalla-admin",
        [ServiceRoles.Worker] = "kalla-worker",
    };

    /// <summary>The page's read, as the admin's role sees every row (the migration's row rule).</summary>
    public async Task<PlatformHealthDto> ReadAsync(CancellationToken ct)
    {
        var clock = await db.Database.SqlQuery<DatabaseClock>($"""
            SELECT now() AS "Now", current_setting('server_version') AS "ServerVersion"
            """).SingleAsync(ct);
        var rows = await db.ServiceInstances.AsNoTracking().ToListAsync(ct);
        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var database = new DatabaseFacts(applied.LastOrDefault(), clock.ServerVersion, known.Count(m => !applied.Contains(m)), applied.Count(m => !known.Contains(m)));
        var status = organisation.Status;
        var gateway = new GatewayFacts(status.Enabled, features.Version ?? status.Gateway?.Version, status.LastRunAt, status.LastSuccessAt, status.ConsecutiveFailures);
        var servers = (await db.ToolServers.AsNoTracking().Select(s => new { s.Id, s.Url, s.State, s.LastDiscoveredAt }).ToListAsync(ct))
            .Select(s => (Service: OwnToolServer(s.Url), Server: s)).Where(s => s.Service is not null)
            .Select(s => new ToolServerFacts(s.Service!, s.Server.Id, s.Server.State, s.Server.LastDiscoveredAt, monitor.LastCheck(s.Server.Id))).ToList();
        return Build(clock.Now, rows, database, gateway, servers);
    }

    /// <summary>
    /// <see cref="ReadAsync"/> for Home's item: a read that fails leaves the item out instead of failing Home (and the admin
    /// assistant's <c>get_overview</c>); logged with the exception's type only.
    /// </summary>
    public async Task<PlatformHealthDto?> ReadOrNullAsync(CancellationToken ct)
    {
        try
        {
            return await ReadAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogReadFailed(logger, e.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform health could not be read for Home ({Error}); Home shows no health item")]
    private static partial void LogReadFailed(ILogger logger, string error);

    /// <summary>Which of <see cref="OwnToolServers"/> a tool server's address is (its host, or a host under it); null for any other.</summary>
    public static string? OwnToolServer(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? OwnToolServers.FirstOrDefault(s => uri.Host.Equals(s, StringComparison.OrdinalIgnoreCase) || uri.Host.StartsWith(s + ".", StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>The page from its inputs at <paramref name="now"/> (the database's clock); see the class for the rules.</summary>
    public static PlatformHealthDto Build(DateTimeOffset now, IReadOnlyList<ServiceInstance> rows, DatabaseFacts database, GatewayFacts gateway,
        IReadOnlyList<ToolServerFacts> toolServers)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(toolServers);
        var instances = rows.Select(r => Judge(now, r)).ToList();
        var live = instances.Where(i => !i.Silent).ToList();
        var versionsByRole = live.GroupBy(i => i.Row.Role, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(i => i.Row.BuildVersion).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                StringComparer.Ordinal);

        List<HealthPartDto> parts = [];
        foreach (var role in ServiceRoles.All.Concat(instances.Select(i => i.Row.Role).Where(r => !ServiceRoles.All.Contains(r)).Distinct().Order(StringComparer.Ordinal)))
        {
            var ofRole = instances.Where(i => i.Row.Role == role).ToList();
            // kalla-api and kalla-admin per slot (a restart folds into its slot); each worker instance a row of its own.
            var groups = role == ServiceRoles.Worker
                ? ofRole.GroupBy(i => i.Row.InstanceId.ToString())
                : ofRole.GroupBy(i => i.Row.Slot, StringComparer.Ordinal);
            var versions = versionsByRole.GetValueOrDefault(role) ?? [];
            parts.AddRange(groups.Select(g => ServicePart(role, g.Key, [.. g], live, versions))
                .OrderBy(p => p.State == HealthStates.Silent).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal));
        }

        parts.AddRange(DependencyParts(instances));
        parts.AddRange(OwnToolServers.SelectMany(name => toolServers.Where(s => s.Service == name)).Select(ToolServerPart));
        parts.Add(DatabasePart(now, database));
        parts.Add(GatewayPart(gateway));
        return new PlatformHealthDto(now, (int)SilentAfter.TotalSeconds, parts);
    }

    private sealed record Judged(ServiceInstance Row, IReadOnlyList<HealthCheckDto> Checks, bool Silent, bool Starting, string State);

    private static Judged Judge(DateTimeOffset now, ServiceInstance row)
    {
        var checks = ChecksOf(row.Checks);
        var silent = now - row.LastHeartbeatAt >= SilentAfter;
        var starting = !silent && now - row.StartedAt < StartingGrace;
        var own = checks.Where(c => row.Role != ServiceRoles.Worker || !DependencyChecks.Contains(c.Name, StringComparer.Ordinal))
            .Select(c => starting && HealthStates.Rank(c.Status) == 2 ? HealthStates.Degraded : c.Status);
        return new Judged(row, checks, silent, starting, silent ? HealthStates.Silent : HealthStates.Worst(own));
    }

    private static List<HealthCheckDto> ChecksOf(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<HealthCheckDto>>(json, Json)?.Where(c => !string.IsNullOrEmpty(c.Name))
                .Select(c => c with { Status = c.Status is HealthStates.Healthy or HealthStates.Degraded ? c.Status : HealthStates.Unhealthy }).ToList() ?? [];
        }
        catch (JsonException)
        {
            // A row the page cannot read says so as a check of its own rather than failing the page.
            return [new HealthCheckDto("checks", HealthStates.Unhealthy, null)];
        }
    }

    /// <summary>
    /// A live instance of the same service started after the silent one did, and no earlier than
    /// <see cref="ReplacementWindow"/> before its last heartbeat: a newer generation (a restart, an update, a pod with a new
    /// name). Start is compared with start because a rolling update starts the new pod before the old one stops, and the old
    /// one keeps beating while it drains (330 s at most). The window keeps an instance that was already running long before
    /// the silent one stopped from counting as its replacement: with fixed slots (`kalla-api` and `kalla-api-b`) the slot
    /// updated last is always the newer, and a slot that dies days later must still raise Home's item. `StartedAt` is each
    /// service's own clock and `LastHeartbeatAt` the database's, so a skew shifts the window by its size (admin design §5.10).
    /// </summary>
    private static bool ReplacedBy(IEnumerable<Judged> live, string role, DateTimeOffset startedAt, DateTimeOffset lastHeartbeatAt) =>
        live.Any(l => l.Row.Role == role && l.Row.StartedAt > startedAt && l.Row.StartedAt >= lastHeartbeatAt - ReplacementWindow);

    private static HealthPartDto ServicePart(string role, string key, List<Judged> group, List<Judged> live, IReadOnlyList<string> roleVersions)
    {
        var service = ServiceNames.GetValueOrDefault(role) ?? role;
        var ordered = group.OrderByDescending(i => i.Row.LastHeartbeatAt).ThenBy(i => i.Row.InstanceId).ToList();
        var alive = ordered.Where(i => !i.Silent).ToList();
        var lastSeen = ordered[0].Row.LastHeartbeatAt;
        var state = alive.Count > 0 ? HealthStates.Worst(alive.Select(i => i.State)) : HealthStates.Silent;
        var replaced = alive.Count == 0 && ReplacedBy(live, role, ordered.Max(i => i.Row.StartedAt), lastSeen);
        var ownVersions = alive.Select(i => i.Row.BuildVersion).Distinct(StringComparer.Ordinal).ToList();
        var version = ownVersions.Count == 1 ? ownVersions[0] : alive.Count == 0 ? ordered[0].Row.BuildVersion : null;
        var instances = ordered.Select(i => new HealthInstanceDto(i.Row.InstanceId, i.Row.Slot, i.Row.BuildVersion, i.Row.StartedAt, i.Row.LastHeartbeatAt, i.State,
            i.Starting, i.Silent && ReplacedBy(live, role, i.Row.StartedAt, i.Row.LastHeartbeatAt), i.Checks)).ToList();
        // The checks that make the state: of the live instances, the worst report of each check that is not healthy.
        var checks = alive.SelectMany(i => i.Checks)
            .Where(c => role != ServiceRoles.Worker || !DependencyChecks.Contains(c.Name, StringComparer.Ordinal))
            .Where(c => c.Status != HealthStates.Healthy)
            .GroupBy(c => c.Name, StringComparer.Ordinal).Select(g => g.MaxBy(c => HealthStates.Rank(c.Status))!)
            .OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var name = role == ServiceRoles.Worker ? ordered[0].Row.Slot : key;
        return new HealthPartDto($"{role}:{key}", HealthPartKinds.Service, service, name, state,
            state == HealthStates.Unhealthy || (state == HealthStates.Silent && !replaced), replaced, version,
            alive.Count > 0 ? roleVersions : [ordered[0].Row.BuildVersion], alive.Count > 0 && roleVersions.Count > 1, lastSeen, alive.Count, instances, checks,
            new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static IEnumerable<HealthPartDto> DependencyParts(List<Judged> instances)
    {
        var workers = instances.Where(i => i.Row.Role == ServiceRoles.Worker).ToList();
        foreach (var dependency in DependencyChecks)
        {
            var reports = workers.SelectMany(w => w.Checks.Where(c => c.Name == dependency).Select(c => (Worker: w, Check: c))).ToList();
            if (reports.Count == 0)
            {
                continue;
            }

            var alive = reports.Where(r => !r.Worker.Silent).ToList();
            // A worker just started reports its dependencies before they have warmed up (ClamAV's signatures, the parser): degraded.
            var state = alive.Count > 0
                ? HealthStates.Worst(alive.Select(r => r.Worker.Starting && HealthStates.Rank(r.Check.Status) == 2 ? HealthStates.Degraded : r.Check.Status))
                : HealthStates.Silent;
            var shown = alive.Count > 0 ? alive : reports;
            var checks = shown.Select(r => r.Check).GroupBy(c => (c.Status, c.Description)).Select(g => g.First())
                .OrderByDescending(c => HealthStates.Rank(c.Status)).ToList();
            yield return new HealthPartDto($"dependency:{dependency}", HealthPartKinds.Dependency, dependency, dependency, state, state == HealthStates.Unhealthy,
                false, null, [], false, reports.Max(r => r.Worker.Row.LastHeartbeatAt), alive.Count, [], checks,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["reporting"] = alive.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
    }

    private static HealthPartDto ToolServerPart(ToolServerFacts server)
    {
        var details = new Dictionary<string, string>(StringComparer.Ordinal) { ["toolServerId"] = server.Id.ToString(), ["serverState"] = server.State };
        string state;
        DateTimeOffset? lastSeen;
        if (server.LastCheck is { } check)
        {
            details["checked"] = "true";
            state = check.Ok ? HealthStates.Healthy : HealthStates.Unhealthy;
            lastSeen = check.LastOkAt ?? server.LastDiscoveredAt;
            if (check.Reason is { } reason)
            {
                details["reason"] = reason;
            }
        }
        else
        {
            // Not polled or tested since kalla-admin started (the drift poll spreads its first round over 15 minutes).
            details["checked"] = "false";
            state = HealthStates.Degraded;
            lastSeen = server.LastDiscoveredAt;
        }

        // A server that is not active is not polled: its last result may be old, so it is degraded at most, either way.
        if (server.State != ToolServerStates.Active)
        {
            state = HealthStates.Degraded;
        }

        return new HealthPartDto($"tool_server:{server.Id}", HealthPartKinds.ToolServer, server.Service, server.Service, state, state == HealthStates.Unhealthy, false, null, [],
            false, lastSeen, 0, [], [], details);
    }

    private static HealthPartDto DatabasePart(DateTimeOffset now, DatabaseFacts database)
    {
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["serverVersion"] = database.ServerVersion,
            ["pending"] = database.Pending.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["unknown"] = database.Unknown.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var state = database.Pending > 0 || database.Unknown > 0 ? HealthStates.Degraded : HealthStates.Healthy;
        return new HealthPartDto("database:postgres", HealthPartKinds.Database, "postgres", "postgres", state, false, false, database.LastMigration,
            database.LastMigration is null ? [] : [database.LastMigration], false, now, 0, [], [], details);
    }

    private static HealthPartDto GatewayPart(GatewayFacts gateway)
    {
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["configured"] = gateway.Configured ? "true" : "false",
            ["failures"] = gateway.ConsecutiveFailures.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        // Not configured yet (before the bootstrap writes the key) is degraded, not unhealthy. Home's item is the organisation sync's
        // own (sync_failing, at the same 3 failures), so the gateway part raises none of its own.
        var state = !gateway.Configured ? HealthStates.Degraded
            : gateway.ConsecutiveFailures >= OrganisationSync.FailuresBeforeDegraded ? HealthStates.Unhealthy
            : gateway.ConsecutiveFailures > 0 || gateway.LastSuccessAt is null ? HealthStates.Degraded
            : HealthStates.Healthy;
        return new HealthPartDto("gateway:gateway", HealthPartKinds.Gateway, "gateway", "gateway", state, false, false, gateway.Version,
            gateway.Version is null ? [] : [gateway.Version], false, gateway.LastSuccessAt, 0, [], [], details);
    }

    private sealed record DatabaseClock(DateTimeOffset Now, string ServerVersion);
}
