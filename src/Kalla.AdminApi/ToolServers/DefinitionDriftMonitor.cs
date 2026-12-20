using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Persistence;
using Kalla.Infrastructure.Security;
using Kalla.Tools;
using Kalla.Tools.Connections;
using Kalla.Tools.Verification;
using Npgsql;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Security;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// The drift leader's knobs (<c>Tools:*</c>, tools design §4.4): how often an active server is re-listed, and how often a server
/// with an approved pre-registration is, until every pre-registered definition is observed or 24 hours pass.
/// </summary>
public sealed class ToolDriftOptions : IValidatableObject
{
    /// <summary><c>Tools:DriftCheckInterval</c>: every active server is re-listed this often, jittered by ±10 %.</summary>
    public TimeSpan DriftCheckInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// <c>Tools:PreRegisteredCheckInterval</c>: after a pre-registration is approved its server is re-listed this often, so a
    /// planned rollout is repinned within a minute; also how often other processes' drift observations are applied.
    /// </summary>
    public TimeSpan PreRegisteredCheckInterval { get; set; } = TimeSpan.FromSeconds(30);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (DriftCheckInterval <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Tools:DriftCheckInterval must be positive.", [nameof(DriftCheckInterval)]);
        }

        if (PreRegisteredCheckInterval <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Tools:PreRegisteredCheckInterval must be positive.", [nameof(PreRegisteredCheckInterval)]);
        }
    }
}

/// <summary>What one re-list of a server found: the tools repinned (an approved pre-registration listed) and disabled (unexpected drift) (Check now's answer, <c>toolserver.check</c>'s audit details).</summary>
public sealed record DriftCheckResult(
    Guid ServerId, bool Ok, string? Error, int Listed, IReadOnlyList<string> Repinned, IReadOnlyList<string> Disabled, IReadOnlyList<string> Added,
    bool InstructionsChanged, DateTimeOffset CheckedAt);

/// <summary>
/// A server's last connection as this kalla-admin instance saw it (Platform → Health): the last drift poll's or connection
/// test's outcome, its reason when it failed (<see cref="ToolServerProbe.ReasonOf"/>), when it ran, and when one last reached
/// the server. Kept in memory only: none before the first poll or test since the service started.
/// </summary>
public sealed record ToolServerLastCheck(bool Ok, string? Reason, DateTimeOffset CheckedAt, DateTimeOffset? LastOkAt);

/// <summary>
/// The drift leader of tools design §4.4, in kalla-admin. It re-lists every active tool server every
/// <c>Tools:DriftCheckInterval</c> (15 minutes, jittered), and a server with an approved pre-registration every
/// <c>Tools:PreRegisteredCheckInterval</c> (30 s) until the pre-registered definitions are observed or 24 hours pass; each
/// listing is verified as on connect (<see cref="DefinitionVerifier"/>: observations, event 5012, the in-memory hold). Then,
/// under the config version lock and <c>pg_try_advisory_xact_lock</c> (one writer across instances):
/// <list type="bullet">
/// <item>a listed definition that is an approved pre-registration moves the pin (<c>tool.repin</c>), no disable;</item>
/// <item>anything else on an active tool sets <c>disabled-changed</c> (or <c>removed</c> when the tool is no longer listed),
/// which reaches every process through the outbox.</item>
/// </list>
/// Every tick (<c>Tools:PreRegisteredCheckInterval</c>) it also applies the <c>changed</c> and <c>removed</c> observations other
/// processes wrote (kalla-api's verify on connect), so the state follows within a minute. <see cref="CheckAsync"/> is
/// <b>Check now</b>: one re-list at once.
/// </summary>
public sealed partial class DefinitionDriftMonitor(
    IServiceScopeFactory scopes, Npgsql.NpgsqlDataSource dataSource, IToolRegistrySource registries, ToolServerProbe probe, DefinitionVerifier verifier, IOptionsMonitor<ToolDriftOptions> options,
    ConfigLockMetrics lockMetrics, TimeProvider time, ILogger<DefinitionDriftMonitor> logger) : BackgroundService
{
    /// <summary>The audit actor of the leader's own changes.</summary>
    public const string SystemActor = "system:tool-drift";

    /// <summary>Advisory lock key of the leader's writes ("RAG0" + 0x17; 0x14 is the handbook sync's, #1613).</summary>
    public const long LockKey = 0x5241_4730_0017;

    /// <summary>The leader's per-server lock: <c>hashtextextended(serverId, LeaderKey)</c> ("RAG0" + 0x15), one instance checks a server at a time.</summary>
    public const long LeaderKey = 0x5241_4730_0015;

    /// <summary>How long after its approval a pre-registration keeps its server on the fast cadence (tools design §4.4).</summary>
    public static readonly TimeSpan PreRegisteredWindow = TimeSpan.FromHours(24);

    /// <summary>How far back the observations of other processes are read; older ones were applied by earlier ticks.</summary>
    private static readonly TimeSpan ObservationWindow = TimeSpan.FromHours(24);

    private readonly Dictionary<Guid, DateTimeOffset> _nextDue = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ToolServerLastCheck> _lastChecks = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _tick = new(1, 1);

    /// <summary>The last drift poll or connection test of <paramref name="serverId"/> since this service started (Platform → Health); null before the first.</summary>
    public ToolServerLastCheck? LastCheck(Guid serverId) => _lastChecks.GetValueOrDefault(serverId);

    /// <summary>Records a poll's or a connection test's outcome for <see cref="LastCheck"/>.</summary>
    public void RecordCheck(Guid serverId, bool ok, string? reason, DateTimeOffset at) =>
        _lastChecks.AddOrUpdate(serverId, _ => new ToolServerLastCheck(ok, ok ? null : reason, at, ok ? at : null),
            (_, previous) => new ToolServerLastCheck(ok, ok ? null : reason, at, ok ? at : previous.LastOkAt));

    /// <summary>Starts the next tick now (an approved pre-registration need not wait for the cadence).</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogTickFailed(logger, e.GetType().Name, e);
            }

            try
            {
                await _wake.WaitAsync(options.CurrentValue.PreRegisteredCheckInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>
    /// One tick: the other processes' observations, then every active server that is due: a server with an approved
    /// pre-registration waiting to be observed every tick, any other when its jittered interval has passed (every server with
    /// <paramref name="checkEveryServer"/>). One leader per server (tools design §4.4): each check runs while this instance holds
    /// the transaction advisory lock of that server (<see cref="LeaderKey"/>, pooler-safe), so a second instance skips a server
    /// the first is checking. A failure in one step or on one server is logged and the rest goes on; ticks of one instance run
    /// one at a time.
    /// </summary>
    public async Task TickAsync(CancellationToken cancellationToken, bool checkEveryServer = false)
    {
        await _tick.WaitAsync(cancellationToken);
        try
        {
            await LeadAsync(checkEveryServer, cancellationToken);
        }
        finally
        {
            _tick.Release();
        }
    }

    /// <summary>
    /// Checks <paramref name="serverId"/> as its leader: under <c>pg_try_advisory_xact_lock(hashtextextended(id, LeaderKey))</c> in a
    /// transaction of its own, held for the check (a probe ends within 30 s, inside the admin role's idle-in-transaction limit);
    /// false when another instance holds it.
    /// </summary>
    private async Task<bool> LeadServerAsync(Guid serverId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var take = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(hashtextextended($1, $2))", connection, transaction))
        {
            take.Parameters.Add(new NpgsqlParameter { Value = serverId.ToString() });
            take.Parameters.Add(new NpgsqlParameter { Value = LeaderKey });
            if (!(bool)(await take.ExecuteScalarAsync(cancellationToken))!)
            {
                return false;
            }
        }

        await CheckAsync(serverId, null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task LeadAsync(bool checkEveryServer, CancellationToken cancellationToken)
    {
        try
        {
            await ApplyObservationsAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogTickFailed(logger, e.GetType().Name, e);
        }

        var now = time.GetUtcNow();
        List<Guid> active;
        HashSet<Guid> fast;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            active = await db.ToolServers.AsNoTracking().Where(s => s.State == ToolServerStates.Active).Select(s => s.Id).ToListAsync(cancellationToken);
            fast = (await PreRegistrationPendingAsync(db, now, cancellationToken)).ToHashSet();
        }

        var interval = options.CurrentValue.DriftCheckInterval;
        foreach (var id in _nextDue.Keys.Except(active).ToList())
        {
            _nextDue.Remove(id);
        }

        foreach (var id in active)
        {
            if (!_nextDue.TryGetValue(id, out var due))
            {
                // A server seen for the first time is spread over one interval, so a restart does not list them all at once.
                due = now + interval * Jitter();
                _nextDue[id] = due;
            }

            if (!checkEveryServer && !fast.Contains(id) && due > now)
            {
                continue;
            }

            try
            {
                await LeadServerAsync(id, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogTickFailed(logger, e.GetType().Name, e);
            }

            _nextDue[id] = time.GetUtcNow() + interval * (0.9 + (0.2 * Jitter()));
        }
    }

    /// <summary>
    /// Re-lists <paramref name="serverId"/> now and applies what it found (Check now, or the leader's cadence). A server that
    /// cannot be reached changes nothing; the answer says why (<see cref="ToolServerProbe.ReasonOf"/>).
    /// </summary>
    public async Task<DriftCheckResult> CheckAsync(Guid serverId, AdminActor? actor, CancellationToken cancellationToken)
    {
        var registry = await registries.GetAsync(cancellationToken);
        if (registry.Server(serverId) is not { } server)
        {
            // Not in the catalog read at this version yet (a server just registered): nothing pinned to compare with.
            return new DriftCheckResult(serverId, false, "not_registered", 0, [], [], [], false, time.GetUtcNow());
        }

        VerificationResult verification;
        try
        {
            verification = await probe.UseAsync(server, (client, ct) => verifier.VerifyAsync(client, server, registry, ct), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var reason = ToolServerProbe.ReasonOf(e);
            LogCheckFailed(logger, serverId, reason);
            RecordCheck(serverId, false, reason, time.GetUtcNow());
            return new DriftCheckResult(serverId, false, reason, 0, [], [], [], false, time.GetUtcNow());
        }

        RecordCheck(serverId, true, null, time.GetUtcNow());
        var listed = verification.Listed.GroupBy(t => t.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var repins = new List<(Guid Tool, Guid? From, byte[] Hash)>();
        foreach (var toolId in verification.AwaitingRepin)
        {
            var tool = registry.Catalog.Tools[toolId];
            if (listed.TryGetValue(tool.Name, out var seen))
            {
                repins.Add((toolId, tool.PinnedDefinitionId, seen.Hash));
            }
        }

        var disables = verification.Drifted.Select(id => registry.Catalog.Tools[id])
            .Select(t => (Tool: t.Id, From: t.PinnedDefinitionId, State: listed.ContainsKey(t.Name) ? ToolStates.DisabledChanged : ToolStates.Removed)).ToList();
        await WriteAsync(repins, disables, actor, wait: actor is not null, cancellationToken);
        // What the listing found, whichever write applied it (this one, or a tick that read the observation first).
        var names = registry.Catalog.Tools;
        return new DriftCheckResult(serverId, true, null, verification.Listed.Count, [.. verification.AwaitingRepin.Select(id => names[id].Name)],
            [.. verification.Drifted.Select(id => names[id].Name)],
            [.. verification.Added.Take(50).Select(n => Texts.Cut(n, Tool.MaxName)!)], verification.InstructionsChanged, time.GetUtcNow());
    }

    /// <summary>
    /// The servers with an approved pre-registration (a <c>platform-admin</c> approval in the last 24 hours) that is not pinned yet
    /// on an active tool: the leader re-lists them every tick until it is observed.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> PreRegistrationPendingAsync(RagDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var since = now - PreRegisteredWindow;
        return await (from d in db.ToolDefinitions.AsNoTracking()
                      join t in db.Tools.AsNoTracking() on d.ToolId equals t.Id
                      join a in db.ToolApprovals.AsNoTracking() on d.Id equals a.ToolDefinitionId
                      where d.PreRegistered && t.State == ToolStates.Active && t.PinnedDefinitionId != d.Id &&
                            a.ApproverKind == ToolApproverKinds.PlatformAdmin && a.ApprovedAt > since
                      select t.ToolServerId).Distinct().ToListAsync(ct);
    }

    /// <summary>
    /// The <c>changed</c> and <c>removed</c> observations of the last 24 hours that concern an active tool after its pinned definition
    /// was approved, and whose hash is neither the pinned one nor an approved pre-registration: the tool is set
    /// <c>disabled-changed</c> (<c>removed</c>), so every process stops listing it once the outbox delivers.
    /// </summary>
    private async Task ApplyObservationsAsync(CancellationToken ct)
    {
        List<(Guid Tool, Guid? From, string State)> disables;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            var since = time.GetUtcNow() - ObservationWindow;
            var observations = await db.ToolDefinitionObservations.AsNoTracking()
                .Where(o => o.ObservedAt > since && o.ToolId != null && (o.Kind == ToolObservationKinds.Changed || o.Kind == ToolObservationKinds.Removed))
                .Select(o => new { ToolId = o.ToolId!.Value, o.Kind, o.ObservedHash, o.ObservedAt }).ToListAsync(ct);
            if (observations.Count == 0)
            {
                return;
            }

            var toolIds = observations.Select(o => o.ToolId).Distinct().ToList();
            var tools = await db.Tools.AsNoTracking().Where(t => toolIds.Contains(t.Id) && t.State == ToolStates.Active).ToListAsync(ct);
            var activeIds = tools.Select(t => t.Id).ToList();
            var definitions = await db.ToolDefinitions.AsNoTracking().Where(d => activeIds.Contains(d.ToolId)).ToListAsync(ct);
            var allIds = definitions.Select(d => d.Id).ToList();
            var approvals = await db.ToolApprovals.AsNoTracking().Where(a => allIds.Contains(a.ToolDefinitionId)).ToListAsync(ct);
            disables = [];
            foreach (var tool in tools)
            {
                var pinned = definitions.SingleOrDefault(d => d.Id == tool.PinnedDefinitionId);
                if (pinned is null)
                {
                    continue;
                }

                var pinnedSince = approvals.Where(a => a.ToolDefinitionId == pinned.Id).Select(a => (DateTimeOffset?)a.ApprovedAt).Max() ?? DateTimeOffset.MinValue;
                var preRegistered = definitions.Where(d => d.PreRegistered && d.Id != pinned.Id &&
                    approvals.Any(a => a.ToolDefinitionId == d.Id && a.ApproverKind == ToolApproverKinds.PlatformAdmin)).Select(d => d.DefinitionHash).ToList();
                var drift = observations.Where(o => o.ToolId == tool.Id && o.ObservedAt > pinnedSince)
                    .Where(o => o.Kind == ToolObservationKinds.Removed ||
                                (o.ObservedHash is { } hash && !hash.AsSpan().SequenceEqual(pinned.DefinitionHash) && !preRegistered.Any(p => p.AsSpan().SequenceEqual(hash))))
                    .OrderByDescending(o => o.ObservedAt).FirstOrDefault();
                if (drift is not null)
                {
                    disables.Add((tool.Id, tool.PinnedDefinitionId, drift.Kind == ToolObservationKinds.Removed ? ToolStates.Removed : ToolStates.DisabledChanged));
                }
            }

        }

        if (disables.Count > 0)
        {
            await WriteAsync([], disables, null, wait: false, ct);
        }
    }

    /// <summary>
    /// The leader's config write: each repin and disable re-read under the lock and applied only while the tool is still active at
    /// the pin the decision was made on, one audit entry each, the 6001 events after commit. Returns the tools changed.
    /// </summary>
    private async Task<(IReadOnlyList<Guid> Repinned, IReadOnlyList<Guid> Disabled)> WriteAsync(List<(Guid Tool, Guid? From, byte[] Hash)> repins,
        List<(Guid Tool, Guid? From, string State)> disables, AdminActor? actor, bool wait, CancellationToken cancellationToken)
    {
        if (repins.Count == 0 && disables.Count == 0)
        {
            return ([], []);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        var written = await db.ExecuteConfigWriteAsync(async (_, ct) =>
        {
            var locked = wait
                ? await db.Database.SqlQuery<bool>($"""SELECT true AS "Value" FROM (SELECT pg_advisory_xact_lock({LockKey})) AS l""" ).SingleAsync(ct)
                : await db.Database.SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock({LockKey}) AS "Value" """).SingleAsync(ct);
            if (!locked)
            {
                return (Repinned: new List<Guid>(), Disabled: new List<Guid>(), Audits: new List<AuditLogEntry>());
            }

            var now = time.GetUtcNow();
            var ids = repins.Select(r => r.Tool).Concat(disables.Select(d => d.Tool)).Distinct().ToList();
            var tools = await db.Tools.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
            var changes = new List<(Tool Tool, string Action, object Before, object After)>();
            foreach (var (toolId, pinnedFrom, hash) in repins)
            {
                if (!tools.TryGetValue(toolId, out var tool) || tool.State != ToolStates.Active || tool.PinnedDefinitionId != pinnedFrom)
                {
                    continue;
                }

                // An approved pre-registration newer than the pin, whose approvers all differ from its uploader (four eyes).
                var current = pinnedFrom is { } f ? await db.ToolDefinitions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == f, ct) : null;
                var target = await (from d in db.ToolDefinitions.AsNoTracking()
                                    where d.ToolId == toolId && d.PreRegistered && d.DefinitionHash == hash &&
                                          db.ToolApprovals.Any(a => a.ToolDefinitionId == d.Id && a.ApproverKind == ToolApproverKinds.PlatformAdmin) &&
                                          !db.ToolApprovals.Any(a => a.ToolDefinitionId == d.Id && a.Approver == d.PreRegisteredBy)
                                    select d).SingleOrDefaultAsync(ct);
                if (target is null || ToolDefinitionRules.IsSuperseded(target, current))
                {
                    continue;
                }

                // V5, V6, V13 for the assistants that reach the tool, as on an approval (admin design §4.6): a repin that would break
                // one is not made, and the tool is disabled as for unexpected drift, for its people to approve again.
                var admin = scope.ServiceProvider.GetRequiredService<AdminContext>();
                var reaching = await ToolDependants.ReachingAsync(admin, [toolId], ct);
                var problems = await ToolDependants.ProblemsAsync(admin, reaching, ct);
                var (title, risk, allowed) = (tool.Title, tool.RiskLevel, tool.IsAllowed);
                tool.PinnedDefinitionId = target.Id;
                tool.Title = target.Title ?? tool.Title;
                tool.RiskLevel = ToolRiskLevels.FromAnnotations(target.Annotations is null ? ToolAnnotationsEntry.None : Kalla.Infrastructure.Access.ToolCatalogReader.Annotations(target.Annotations));
                if (tool.RiskLevel != ToolRiskLevels.Read)
                {
                    // Approved as read-only, now listed otherwise: never callable while write tools are off (tools design §5.5).
                    tool.IsAllowed = false;
                }

                await db.SaveChangesAsync(ct);
                var broken = await ToolDependants.NewProblemsAsync(admin, reaching, problems, ct);
                if (broken.Count > 0)
                {
                    (tool.PinnedDefinitionId, tool.Title, tool.RiskLevel, tool.IsAllowed) = (pinnedFrom, title, risk, allowed);
                    tool.State = ToolStates.DisabledChanged;
                    await db.SaveChangesAsync(ct);
                    changes.Add((tool, "disable", new { state = ToolStates.Active },
                        new { state = tool.State, reason = "repin_breaks_assistants", definitionId = target.Id, affected = broken.Select(b => b.Name).Take(50).ToList() }));
                    continue;
                }

                await ToolDefinitionRules.ClearSupersededAsync(db, target, ct);
                changes.Add((tool, "repin", new { pinnedDefinitionId = pinnedFrom }, new { pinnedDefinitionId = target.Id, riskLevel = tool.RiskLevel }));
            }

            foreach (var (toolId, from, state) in disables)
            {
                if (!tools.TryGetValue(toolId, out var tool) || tool.State != ToolStates.Active || tool.PinnedDefinitionId != from ||
                    changes.Any(c => c.Tool.Id == toolId))
                {
                    continue;
                }

                tool.State = state;
                changes.Add((tool, "disable", new { state = ToolStates.Active }, new { state }));
            }

            if (changes.Count == 0)
            {
                return (Repinned: new List<Guid>(), Disabled: new List<Guid>(), Audits: new List<AuditLogEntry>());
            }

            await db.SaveChangesAsync(ct);
            var version = await db.ConfigVersion.AsNoTracking().Select(v => v.Version).SingleAsync(ct);
            var audits = changes.Select(c =>
            {
                var entry = new AuditLogEntry
                {
                    Timestamp = now, Actor = SystemActor, Action = c.Action, EntityType = AuditEntityTypes.Tool, EntityId = c.Tool.Id.ToString(),
                    Details = JsonSerializer.Serialize(new AuditDetails(c.Before, c.After), AuditJson.Options), Service = AdminContext.ServiceName,
                    ConfigVersion = version,
                };
                actor?.Stamp(entry);
                return entry;
            }).ToList();
            db.AuditLog.AddRange(audits);
            await db.SaveChangesAsync(ct);
            return (Repinned: changes.Where(c => c.Action == "repin").Select(c => c.Tool.Id).ToList(),
                Disabled: changes.Where(c => c.Action == "disable").Select(c => c.Tool.Id).ToList(), Audits: audits);
        }, cancellationToken, lockMetrics);

        var security = SecurityEvents.CreateLogger(scope.ServiceProvider.GetRequiredService<ILoggerFactory>());
        foreach (var entry in written.Audits)
        {
            SecurityEvents.AdminChange(security, entry.Actor, entry.Action, entry.EntityType, entry.EntityId);
            LogChanged(logger, entry.Action, entry.EntityId);
        }

        return (written.Repinned, written.Disabled);
    }

    /// <summary>A fraction in [0, 1) to spread the servers' checks; not security-relevant.</summary>
    private static double Jitter() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000) / 10_000d;

    [LoggerMessage(LogLevel.Warning, "Tool drift check failed: {Error}")]
    private static partial void LogTickFailed(ILogger logger, string error, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Tool server {ToolServerId} could not be re-listed ({Reason}); nothing changed")]
    private static partial void LogCheckFailed(ILogger logger, Guid toolServerId, string reason);

    [LoggerMessage(LogLevel.Information, "Tool drift leader: {Action} of tool {ToolId}")]
    private static partial void LogChanged(ILogger logger, string action, string? toolId);
}
