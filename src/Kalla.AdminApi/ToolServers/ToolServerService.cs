using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Tools;
using Kalla.Tools.Connections;
using Kalla.Tools.Verification;
using McpTool = ModelContextProtocol.Protocol.Tool;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Security;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// Tool servers in the admin API (admin design §4.5 "Skills and tool servers"; tools design §4.4, §4.5, §5.3–§5.5, §9.2; V5, V6,
/// V12, V13, V19, V22):
/// <list type="bullet">
/// <item><c>/api/tool-servers</c>: register (URL, slug, auth settings, clearance, result level, residency,
/// <c>ContainsThirdPartyText</c>, owner team, system owners), update, connection test, discover through the admin's in-process
/// client (every new tool <c>pending-approval</c> with a <c>ToolDefinitions</c> row; the instructions' snapshot), Check now, and
/// the pre-registrations (a golden <c>tools/list</c> by a listed system owner).</item>
/// <item><c>/api/tool-definitions/{id}</c> and its approvals: <c>platform-admin</c> by <c>Admin</c> with the heuristic warnings,
/// <c>system-owner</c> by a listed <c>oid</c>; two different people for a new or drifted definition, one platform admin for a
/// pre-registration; a withdrawal disables the tool.</item>
/// <item><c>/api/tools</c>: the list, allow (read-only tools only while write tools are off), department grants and revokes.</item>
/// <item><c>/api/tool-observations</c>: what the hub saw that differed from the pins.</item>
/// </list>
/// The network (discovery, test, Check now) runs before the write transaction, never under the config lock (admin design §4.4).
/// What the routes of <see cref="ToolServerEndpoints"/> do; one per request.
/// </summary>
public sealed class ToolServerService(AdminContext admin, HostedEndpointGuard guard, ToolServerProbe probe, IToolRegistrySource registries,
    DefinitionDriftMonitor monitor, IHttpContextAccessor http)
{
    /// <summary>The largest definition (its JSON) discovery registers; a larger one is skipped.</summary>
    public const int MaxDefinitionChars = 65_536;

    /// <summary>The stored instructions' snapshot is cut here (shown to the approvers, never to a model).</summary>
    public const int MaxInstructionsChars = 20_000;

    /// <summary>A larger <c>serverInfo</c> is not stored.</summary>
    public const int MaxServerInfoChars = 4_096;

    public async Task<KeysetPage<ToolObservationDto, long?>> ListObservationsAsync(ObservationQuery query, CancellationToken ct)
    {
        var take = Keyset.Take(query.Limit);
        var rows = admin.Db.ToolDefinitionObservations.AsNoTracking();
        if (query.ServerId is { } server)
        {
            rows = rows.Where(o => o.ToolServerId == server);
        }

        if (query.ToolId is { } tool)
        {
            rows = rows.Where(o => o.ToolId == tool);
        }

        if (query.After is { } after)
        {
            rows = rows.Where(o => o.Id < after);
        }

        var page = await rows.OrderByDescending(o => o.Id).Take(take + 1)
            .Select(o => new ToolObservationDto(o.Id, o.ToolServerId, o.ToolId, o.ToolName, o.Kind, o.ObservedHash, o.Definition, o.ObservedAt)).ToListAsync(ct);
        return KeysetPage.From(page, take, o => o.Id);
    }

    public async Task<PageDto<ToolServerSummary>> ListServersAsync(PageQuery page, CancellationToken ct)
    {
        var readable = ReadableTools();
        var query = admin.Db.ToolServers.AsNoTracking();
        if (!admin.IsPlatformAdmin)
        {
            // A listed system owner also finds their server before it has a tool (it reads it in full, ReadsAll).
            var actor = admin.Actor;
            query = query.Where(s => readable.Any(t => t.ToolServerId == s.Id) || s.SystemOwnerSubjects.Contains(actor));
        }

        if (!string.IsNullOrWhiteSpace(page.Q))
        {
            var q = Like.Contains(page.Q.Trim());
            query = query.Where(s => EF.Functions.ILike(s.Name, q, Like.EscapeCharacter) || EF.Functions.ILike(s.Slug, q, Like.EscapeCharacter));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(s => s.Name).ThenBy(s => s.Id).Skip(page.Skip).Take(page.Take).ToListAsync(ct);
        var ids = rows.Select(s => s.Id).ToList();
        var counts = await readable.Where(t => ids.Contains(t.ToolServerId))
            .GroupBy(t => t.ToolServerId).Select(g => new { g.Key, Tools = g.Count(), Pending = g.Count(t => t.State != ToolStates.Active) }).ToListAsync(ct);
        return new PageDto<ToolServerSummary>([.. rows.Select(s =>
        {
            var c = counts.SingleOrDefault(x => x.Key == s.Id);
            return new ToolServerSummary(s.Id, s.Name, s.Slug, ReadsAll(s) ? s.Url : null, s.State, s.Clearance, s.ResultClassification, s.Residency, s.ContainsThirdPartyText,
                s.OwnerDepartmentId, c?.Tools ?? 0, c?.Pending ?? 0, s.LastDiscoveredAt, s.UpdatedAt);
        })], total);
    }

    public async Task<ToolServerDto> GetServerAsync(Guid id, CancellationToken ct)
    {
        var server = await LoadAsync(id, ct);
        if (!ReadsAll(server) && !await ReadableTools().AnyAsync(t => t.ToolServerId == id, ct))
        {
            throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        return await DetailAsync(server, ct);
    }

    public async Task<ToolServerDto> CreateServerAsync(ToolServerRequest request, CancellationToken ct)
    {
        await CheckUrlAsync(request.Url, ct);
        var created = await admin.WriteAsync(async attempt =>
        {
            var server = new ToolServer
            {
                Name = request.Name.Trim(), Slug = request.Slug.Trim(), Url = request.Url.Trim(), Clearance = request.Clearance,
                ResultClassification = request.ResultClassification, Residency = request.Residency,
            };
            await ApplyAsync(server, request, attempt);
            server.State = ToolServerStates.PendingApproval;
            admin.Db.ToolServers.Add(server);
            return new AdminChange<ToolServer>(server, "create", AuditEntityTypes.ToolServer, server.Id, null, ToolServerAudit.Of(server))
            {
                DepartmentId = server.OwnerDepartmentId, Classification = server.Clearance,
            };
        }, ct);
        return await DetailAsync(created, ct);
    }

    public async Task<ToolServerDto> UpdateServerAsync(Guid id, ToolServerRequest request, CancellationToken ct)
    {
        await CheckUrlAsync(request.Url, ct);
        var saved = await admin.WriteAsync(async attempt =>
        {
            var server = await admin.Db.ToolServers.SingleOrDefaultAsync(s => s.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            admin.ExpectVersion(server, request.Version);
            var before = ToolServerAudit.Of(server);
            var toolIds = await admin.Db.Tools.AsNoTracking().Where(t => t.ToolServerId == id).Select(t => t.Id).ToListAsync(attempt);
            var reaching = await ToolDependants.ReachingAsync(admin, toolIds, attempt);
            var problems = await ToolDependants.ProblemsAsync(admin, reaching, attempt);
            server.Name = request.Name.Trim();
            server.Slug = request.Slug.Trim();
            server.Url = request.Url.Trim();
            server.Clearance = request.Clearance;
            server.ResultClassification = request.ResultClassification;
            server.Residency = request.Residency;
            await ApplyAsync(server, request, attempt);
            if (request.State is { } state && state != server.State)
            {
                // pending-approval is where a server starts; afterwards a platform admin turns it on and off.
                if (state == ToolServerStates.PendingApproval || !ToolServerStates.All.Contains(state))
                {
                    throw AdminFaults.Field("state", AdminErrorCodes.InvalidValue);
                }

                server.State = state;
            }

            await admin.Db.SaveChangesAsync(attempt);
            // V5, V6, V13 (and V12 when it is turned off) for every assistant that reaches the server's tools.
            var broken = await ToolDependants.NewProblemsAsync(admin, reaching, problems, attempt);
            if (broken.Count > 0)
            {
                throw ToolDependants.Refusal(broken);
            }

            return new AdminChange<ToolServer>(server, "update", AuditEntityTypes.ToolServer, server.Id, before, ToolServerAudit.Of(server))
            {
                DepartmentId = server.OwnerDepartmentId, Classification = server.Clearance,
            };
        }, ct);
        return await DetailAsync(saved, ct);
    }

    public async Task<ToolServerTestDto> TestServerAsync(Guid id, CancellationToken ct)
    {
        var server = await LoadAsync(id, ct);
        var registry = await registries.GetAsync(ct);
        try
        {
            var listing = await probe.ListAsync(Entry(server), ct);
            monitor.RecordCheck(id, true, null, admin.Now);
            if (DriftSeen(registry, id, listing))
            {
                // What the drift leader would do with this listing, at once (tools design §4.4).
                await monitor.CheckAsync(id, AdminActor.Of(http.HttpContext!), ct);
            }

            var tools = await admin.Db.Tools.AsNoTracking().Where(t => t.ToolServerId == id).ToListAsync(ct);
            return new ToolServerTestDto(true, null, listing.ProtocolVersion, listing.ServerInfo,
                [.. listing.Tools.Select(t =>
                {
                    var known = tools.SingleOrDefault(x => x.Name == t.Name);
                    var pinned = known is null ? null : registry.Catalog.Definitions.GetValueOrDefault(known.PinnedDefinitionId ?? Guid.Empty);
                    return new ToolServerTestTool(t.Name, known is not null, known?.State, pinned is not null && pinned.Hash.AsSpan().SequenceEqual(t.Hash));
                })],
                server.InstructionsHash is { } hash && !hash.AsSpan().SequenceEqual(DefinitionVerifier.InstructionsHash(listing.Instructions)));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var reason = ToolServerProbe.ReasonOf(e);
            monitor.RecordCheck(id, false, reason, admin.Now);
            return new ToolServerTestDto(false, reason, null, null, [], false);
        }
    }

    public async Task<ToolServerDto> DiscoverServerAsync(Guid id, CancellationToken ct)
    {
        var current = await LoadAsync(id, ct);
        ServerListing listing;
        try
        {
            listing = await probe.ListAsync(Entry(current), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw AdminFaults.Of(AdminErrorCodes.ToolServerUnreachable, new Dictionary<string, string> { ["reason"] = ToolServerProbe.ReasonOf(e) });
        }

        var saved = await admin.WriteAsync(attempt => DiscoverAsync(id, listing, attempt), ct);
        if (DriftSeen(await registries.GetAsync(ct), id, listing))
        {
            // An active tool listed at another definition: disabled (or repinned) now, as the drift leader would.
            await monitor.CheckAsync(id, AdminActor.Of(http.HttpContext!), ct);
            saved = await LoadAsync(id, ct);
        }

        return await DetailAsync(saved, ct);
    }

    public async Task<DriftCheckResult> CheckServerAsync(Guid id, CancellationToken ct)
    {
        var server = await LoadAsync(id, ct);
        if (!admin.IsPlatformAdmin && !IsSystemOwner(server))
        {
            throw AdminFaults.Of(AdminErrorCodes.NotSystemOwner);
        }

        var result = await monitor.CheckAsync(id, AdminActor.Of(http.HttpContext!), ct);
        return await admin.AuditAsync(_ => Task.FromResult(new AdminChange<DriftCheckResult>(result, "check", AuditEntityTypes.ToolServer, id, null, result)
        {
            DepartmentId = server.OwnerDepartmentId,
        }), ct);
    }

    public async Task<IReadOnlyList<PreRegistrationDto>> ListPreRegistrationsAsync(Guid id, CancellationToken ct)
    {
        var server = await LoadAsync(id, ct);
        if (!admin.IsPlatformAdmin && !IsSystemOwner(server))
        {
            throw AdminFaults.Of(AdminErrorCodes.NotSystemOwner);
        }

        return await PreRegistrationsAsync(id, ct);
    }

    public async Task<IReadOnlyList<PreRegistrationDto>> PreRegisterAsync(Guid id, PreRegistrationRequest request, CancellationToken ct)
    {
        var parsed = ParseGolden(request.Tools);
        await admin.WriteAsync(async attempt =>
        {
            var server = await admin.Db.ToolServers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            if (!IsSystemOwner(server))
            {
                throw AdminFaults.Of(AdminErrorCodes.NotSystemOwner);
            }

            var tools = await admin.Db.Tools.Where(t => t.ToolServerId == id).ToDictionaryAsync(t => t.Name, StringComparer.Ordinal, attempt);
            var unknown = parsed.Where(p => !tools.ContainsKey(p.Name)).Select(p => p.Name).ToList();
            if (unknown.Count > 0)
            {
                // A new tool needs both approvals (tools design §4.5): it comes with discovery, never as a planned change.
                throw AdminFaults.Field("tools", AdminErrorCodes.ToolServerRule,
                    new Dictionary<string, string> { ["rule"] = "a pre-registration names only registered tools; unknown: " + string.Join(", ", unknown) });
            }

            var also = new List<AuditAlso>();
            foreach (var listed in parsed)
            {
                var tool = tools[listed.Name];
                // A pre-registration is a planned change of an active, approved tool (tools design §4.4); a tool still
                // pending or disabled after drift goes through the two approvals instead.
                var pinned = tool.PinnedDefinitionId is { } p && tool.State == ToolStates.Active
                    ? await admin.Db.ToolDefinitions.AsNoTracking().SingleAsync(d => d.Id == p, attempt)
                    : throw Rule($"{Texts.Cut(listed.Name, 64)} is not an active, approved tool");
                var existing = await admin.Db.ToolDefinitions.SingleOrDefaultAsync(d => d.ToolId == tool.Id && d.DefinitionHash == listed.Hash, attempt);
                if (existing is not null && (existing.Id == pinned.Id || existing.PreRegistered))
                {
                    continue; // unchanged, or pre-registered already (the first uploader stays)
                }

                if (existing is null)
                {
                    existing = NewDefinition(tool.Id, listed, await CaptureTimeAsync(tool.Id, attempt));
                    admin.Db.ToolDefinitions.Add(existing);
                }
                else if (ToolDefinitionRules.IsSuperseded(existing, pinned))
                {
                    // An older definition never comes back by one person's upload (four eyes).
                    throw Rule($"the definition of {Texts.Cut(listed.Name, 64)} is older than the approved one");
                }
                else if (await admin.Db.ToolApprovals.AnyAsync(a => a.ToolDefinitionId == existing.Id, attempt))
                {
                    // Approved first and flagged afterwards would let one person move the pin.
                    throw Rule($"the definition of {Texts.Cut(listed.Name, 64)} already has an approval");
                }

                existing.PreRegistered = true;
                existing.PreRegisteredBy = admin.Actor;
                also.Add(new AuditAlso("preregister", AuditEntityTypes.Tool, tool.Id, null,
                    new { definitionId = existing.Id, hash = Convert.ToHexStringLower(listed.Hash) }));
            }

            if (also.Count == 0)
            {
                throw Rule("every listed definition is already the pinned one or pre-registered");
            }

            var first = also[0];
            return new AdminChange<bool>(true, first.Action, first.EntityType, first.EntityId, null, first.After)
            {
                DepartmentId = server.OwnerDepartmentId, Also = also.Skip(1).ToList(),
            };
        }, ct);
        return await PreRegistrationsAsync(id, ct);
    }

    public Task<ToolDefinitionDto> GetDefinitionAsync(Guid id, CancellationToken ct) => DefinitionDetailAsync(id, ct);

    public async Task<ToolDefinitionDto> ApproveDefinitionAsync(Guid id, ToolApprovalRequest request, CancellationToken ct)
    {
        var preRegistered = await admin.WriteAsync(attempt => ApproveAsync(id, request, attempt), ct);
        if (preRegistered)
        {
            // The leader re-lists the server on the fast cadence from now on; no need to wait for the next tick.
            monitor.Wake();
        }

        return await DefinitionDetailAsync(id, ct);
    }

    public async Task<ToolWithdrawalDto> WithdrawApprovalAsync(Guid id, string kind, CancellationToken ct)
    {
        var affected = await admin.WriteAsync(attempt => WithdrawAsync(id, kind, attempt), ct);
        return new ToolWithdrawalDto(await DefinitionDetailAsync(id, ct), affected);
    }

    public async Task<List<ToolDto>> ListToolsAsync(ToolQuery query, CancellationToken ct)
    {
        var rows = from t in ReadableTools()
                   join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                   select new { Tool = t, Server = s };
        if (query.ServerId is { } server)
        {
            rows = rows.Where(r => r.Tool.ToolServerId == server);
        }

        var list = await rows.OrderBy(r => r.Server.Slug).ThenBy(r => r.Tool.Name).Take(Keyset.MaxLimit * 5).ToListAsync(ct);
        return list.Select(r => ToolDto.Of(r.Tool, r.Server)).ToList();
    }

    public async Task<ToolDto> UpdateToolAsync(Guid id, ToolUpdateRequest request, CancellationToken ct)
    {
        var saved = await admin.WriteAsync(async attempt =>
        {
            var tool = await admin.Db.Tools.SingleOrDefaultAsync(t => t.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            var before = ToolAudit.Of(tool);
            if (request.IsAllowed && !tool.IsAllowed)
            {
                var pinned = tool.PinnedDefinitionId is { } p ? await admin.Db.ToolDefinitions.AsNoTracking().SingleAsync(d => d.Id == p, attempt) : null;
                var approvals = pinned is null ? [] : await admin.Db.ToolApprovals.AsNoTracking().Where(a => a.ToolDefinitionId == pinned.Id).ToListAsync(attempt);
                if (pinned is null || !ToolDefinitionRules.Entry(pinned, approvals).IsApproved)
                {
                    throw AdminFaults.Of(AdminErrorCodes.ToolNotApproved);
                }

                // Tools design §5.5: a write tool cannot be allowed while write tools are off (always, in P2).
                if (tool.RiskLevel != ToolRiskLevels.Read || ToolDefinitionRules.RiskOf(pinned) != ToolRiskLevels.Read)
                {
                    throw AdminFaults.Of(AdminErrorCodes.WriteToolRefused);
                }
            }

            var reaching = await ToolDependants.ReachingAsync(admin, [id], attempt);
            var problems = await ToolDependants.ProblemsAsync(admin, reaching, attempt);
            tool.IsAllowed = request.IsAllowed;
            tool.AllDepartments = request.AllDepartments;
            tool.CallsPerMinute = request.CallsPerMinute ?? tool.CallsPerMinute;
            tool.CallsPerMinutePerUser = request.CallsPerMinutePerUser ?? tool.CallsPerMinutePerUser;
            tool.RunsWithoutConfirmation = tool.RiskLevel == ToolRiskLevels.Read;
            await admin.Db.SaveChangesAsync(attempt);
            if (!request.AllDepartments && before.AllDepartments)
            {
                await RefuseRevokeInUseAsync(tool, null, attempt);
            }

            // V12: a directly linked tool turned off (or no longer for every department) is re-checked for its assistants.
            var broken = await ToolDependants.NewProblemsAsync(admin, reaching, problems, attempt);
            if (broken.Count > 0)
            {
                throw ToolDependants.Refusal(broken);
            }

            var server = await admin.Db.ToolServers.AsNoTracking().SingleAsync(s => s.Id == tool.ToolServerId, attempt);
            return new AdminChange<ToolDto>(ToolDto.Of(tool, server), "allow", AuditEntityTypes.Tool, tool.Id, before, ToolAudit.Of(tool))
            {
                DepartmentId = server.OwnerDepartmentId,
            };
        }, ct);
        return saved;
    }

    public async Task<ToolGrantsDto> GetGrantsAsync(Guid id, CancellationToken ct)
    {
        var tool = await ReadableTools().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        return await GrantsAsync(tool, ct);
    }

    public async Task<ToolGrantsDto> GrantAsync(Guid id, Guid departmentId, CancellationToken ct)
    {
        var tool = await admin.WriteAsync(async attempt =>
        {
            var tool = await admin.Db.Tools.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            if (!await admin.Db.Departments.AsNoTracking().AnyAsync(d => d.Id == departmentId && d.IsActive, attempt))
            {
                throw AdminFaults.Field("departmentId", AdminErrorCodes.InvalidValue);
            }

            if (!await admin.Db.ToolDepartmentGrants.AnyAsync(g => g.ToolId == id && g.DepartmentId == departmentId, attempt))
            {
                admin.Db.ToolDepartmentGrants.Add(new ToolDepartmentGrant { ToolId = id, DepartmentId = departmentId, GrantedBy = admin.Actor, GrantedAt = admin.Now });
            }

            return new AdminChange<Tool>(tool, "grant", AuditEntityTypes.Tool, id, null, new { departmentId }) { DepartmentId = departmentId };
        }, ct);
        return await GrantsAsync(tool, ct);
    }

    public async Task<ToolGrantsDto> RevokeAsync(Guid id, Guid departmentId, CancellationToken ct)
    {
        var tool = await admin.WriteAsync(async attempt =>
        {
            var tool = await admin.Db.Tools.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, attempt) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            var grant = await admin.Db.ToolDepartmentGrants.SingleOrDefaultAsync(g => g.ToolId == id && g.DepartmentId == departmentId, attempt)
                ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
            admin.Db.ToolDepartmentGrants.Remove(grant);
            await admin.Db.SaveChangesAsync(attempt);
            await RefuseRevokeInUseAsync(tool, departmentId, attempt);
            return new AdminChange<Tool>(tool, "revoke", AuditEntityTypes.Tool, id, new { departmentId }, null) { DepartmentId = departmentId };
        }, ct);
        return await GrantsAsync(tool, ct);
    }

    /// <summary>
    /// V12, V19 after a revoke (saved in the transaction): the assistants that link the tool (directly, or through a served skill
    /// version) and the skills whose served version links it, of <paramref name="departmentId"/> (null: every department, when
    /// <c>AllDepartments</c> is turned off), that no longer have it. Refused with them all in <c>affected</c>.
    /// </summary>
    private async Task RefuseRevokeInUseAsync(Tool tool, Guid? departmentId, CancellationToken ct)
    {
        var current = await admin.Db.Tools.AsNoTracking().SingleAsync(t => t.Id == tool.Id, ct);
        if (current.AllDepartments)
        {
            return;
        }

        var granted = await admin.Db.ToolDepartmentGrants.AsNoTracking().Where(g => g.ToolId == tool.Id).Select(g => g.DepartmentId).ToListAsync(ct);
        var reaching = await ToolDependants.ReachingAsync(admin, [tool.Id], ct);
        var assistants = reaching.Where(r => (departmentId is null || r.Assistant.DepartmentId == departmentId) && !granted.Contains(r.Assistant.DepartmentId))
            .Select(r => r.Assistant.Name).ToList();
        var skills = await (from s in admin.Db.Skills.AsNoTracking()
                            join l in admin.Db.SkillVersionLinks.AsNoTracking() on s.ServedVersionId equals (Guid?)l.SkillVersionId
                            where l.ToolId == tool.Id
                            select new { s.Name, s.DepartmentId }).ToListAsync(ct);
        var skillNames = skills.Where(s => (departmentId is null || s.DepartmentId == departmentId) && (s.DepartmentId is null || !granted.Contains(s.DepartmentId.Value)))
            .Select(s => s.Name).ToList();
        if (assistants.Count + skillNames.Count > 0)
        {
            throw AdminFaults.Of(AdminErrorCodes.ToolGrantInUse, null, new Dictionary<string, object?>
            {
                ["affected"] = assistants.Concat(skillNames).ToList(), ["assistants"] = assistants, ["skills"] = skillNames,
            });
        }
    }

    /// <summary>
    /// One approval (tools design §4.5): the kind's rules, four eyes, then for a new or drifted definition that now has both the
    /// pin (<c>tool.approve</c>, or <c>tool.reapprove</c> after drift) with the re-checks of the assistants that reach the tool
    /// (V13 above all: a changed schema or annotation can complete the trifecta). Returns whether the definition is a
    /// pre-registration, which the drift leader pins once the server lists it.
    /// </summary>
    private async Task<AdminChange<bool>> ApproveAsync(Guid id, ToolApprovalRequest request, CancellationToken ct)
    {
        var definition = await admin.Db.ToolDefinitions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var tool = await admin.Db.Tools.SingleAsync(t => t.Id == definition.ToolId, ct);
        var server = await admin.Db.ToolServers.SingleAsync(s => s.Id == tool.ToolServerId, ct);
        var approvals = await admin.Db.ToolApprovals.AsNoTracking().Where(a => a.ToolDefinitionId == id).ToListAsync(ct);
        var pinned = tool.PinnedDefinitionId is { } p ? await admin.Db.ToolDefinitions.AsNoTracking().SingleAsync(d => d.Id == p, ct) : null;
        if (ToolDefinitionRules.IsSuperseded(definition, pinned))
        {
            // Only the pinned definition or a newer one can be approved: an older one never comes back.
            throw AdminFaults.Of(AdminErrorCodes.ToolDefinitionSuperseded);
        }

        switch (request.ApproverKind)
        {
            case ToolApproverKinds.PlatformAdmin:
                if (!admin.IsPlatformAdmin)
                {
                    throw AdminFaults.Of(AdminErrorCodes.AdminOnly);
                }

                // Tools design §5.5: read only with ReadOnlyHint true and DestructiveHint not true, and the admin's confirmation.
                if (ToolDefinitionRules.RiskOf(definition) != ToolRiskLevels.Read)
                {
                    throw AdminFaults.Of(AdminErrorCodes.WriteToolRefused);
                }

                if (!request.ReadOnlyConfirmed)
                {
                    throw AdminFaults.Field("readOnlyConfirmed", AdminErrorCodes.InvalidValue);
                }

                break;
            case ToolApproverKinds.SystemOwner:
                if (!IsSystemOwner(server))
                {
                    throw AdminFaults.Of(AdminErrorCodes.NotSystemOwner);
                }

                if (definition.PreRegistered)
                {
                    // The owner's upload stands for the system owner's side of a pre-registration.
                    throw AdminFaults.Field("approverKind", AdminErrorCodes.InvalidValue);
                }

                break;
            default:
                throw AdminFaults.Field("approverKind", AdminErrorCodes.InvalidValue);
        }

        if (approvals.Any(a => a.ApproverKind == request.ApproverKind))
        {
            throw AdminFaults.Of(AdminErrorCodes.AlreadyExists);
        }

        if (approvals.Any(a => a.Approver == admin.Actor) || (definition.PreRegistered && definition.PreRegisteredBy == admin.Actor))
        {
            throw AdminFaults.Of(AdminErrorCodes.SameApprover);
        }

        var reaching = await ToolDependants.ReachingAsync(admin, [tool.Id], ct);
        var problems = await ToolDependants.ProblemsAsync(admin, reaching, ct);
        // The database's clock, as the drift observations it is compared with (DefinitionDriftMonitor, #1578).
        var approvedAt = await admin.DatabaseNowAsync(ct);
        admin.Db.ToolApprovals.Add(new ToolApproval
        {
            ToolDefinitionId = id, ApproverKind = request.ApproverKind, Approver = admin.Actor, Comment = request.Comment?.Trim(), ApprovedAt = approvedAt,
        });
        approvals.Add(new ToolApproval { ToolDefinitionId = id, ApproverKind = request.ApproverKind, Approver = admin.Actor, ApprovedAt = approvedAt });
        var action = "approve";
        object after = new { definitionId = id, approverKind = request.ApproverKind };
        if (!definition.PreRegistered && ToolDefinitionRules.Entry(definition, approvals).IsApproved && tool.PinnedDefinitionId != id)
        {
            var previous = tool.PinnedDefinitionId;
            action = previous is null ? "approve" : "reapprove";
            tool.PinnedDefinitionId = id;
            await ToolDefinitionRules.ClearSupersededAsync(admin.Db, definition, ct);
            tool.State = ToolStates.Active;
            tool.Title = definition.Title ?? tool.Name;
            tool.RiskLevel = ToolDefinitionRules.RiskOf(definition);
            tool.RunsWithoutConfirmation = tool.RiskLevel == ToolRiskLevels.Read;
            if (server.State == ToolServerStates.PendingApproval)
            {
                server.State = ToolServerStates.Active;
            }

            after = new { definitionId = id, approverKind = request.ApproverKind, pinnedDefinitionId = id, previousDefinitionId = previous, state = tool.State };
        }
        else if (tool.PinnedDefinitionId == id && ToolDefinitionRules.Entry(definition, approvals).IsApproved && tool.State == ToolStates.PendingApproval)
        {
            // The pinned definition (pre-registered or not) approved again after a withdrawal.
            tool.State = ToolStates.Active;
        }

        await admin.Db.SaveChangesAsync(ct);
        if (definition.PreRegistered && ToolDefinitionRules.Entry(definition, approvals).IsApproved && tool.PinnedDefinitionId != id && tool.State == ToolStates.Active)
        {
            // The drift leader pins an approved pre-registration once the server lists it, without asking again: so V5, V6 and V13
            // are checked here, against the pin as it will be, and the leader checks again when it moves the pin.
            var current = tool.PinnedDefinitionId;
            tool.PinnedDefinitionId = id;
            await admin.Db.SaveChangesAsync(ct);
            var planned = await ToolDependants.NewProblemsAsync(admin, reaching, problems, ct);
            if (planned.Count > 0)
            {
                throw ToolDependants.Refusal(planned);
            }

            tool.PinnedDefinitionId = current;
            await admin.Db.SaveChangesAsync(ct);
        }

        var broken = await ToolDependants.NewProblemsAsync(admin, reaching, problems, ct);
        if (broken.Count > 0)
        {
            throw ToolDependants.Refusal(broken);
        }

        return new AdminChange<bool>(definition.PreRegistered, action, AuditEntityTypes.Tool, tool.Id, null, after) { DepartmentId = server.OwnerDepartmentId };
    }

    /// <summary>
    /// Withdraws one approval (audited <c>tool.approval.withdraw</c>): when the definition is the pinned one the tool is set back to
    /// <c>pending-approval</c> at once, so it disables rather than waiting for a re-check; never refused, the answer names the
    /// assistants that lose the tool.
    /// </summary>
    private async Task<AdminChange<IReadOnlyList<BrokenAssistantDto>>> WithdrawAsync(Guid id, string kind, CancellationToken ct)
    {
        var definition = await admin.Db.ToolDefinitions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var tool = await admin.Db.Tools.SingleAsync(t => t.Id == definition.ToolId, ct);
        var server = await admin.Db.ToolServers.AsNoTracking().SingleAsync(s => s.Id == tool.ToolServerId, ct);
        var approval = await admin.Db.ToolApprovals.SingleOrDefaultAsync(a => a.ToolDefinitionId == id && a.ApproverKind == kind, ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var allowed = kind == ToolApproverKinds.PlatformAdmin ? admin.IsPlatformAdmin : admin.IsPlatformAdmin || IsSystemOwner(server);
        if (!allowed)
        {
            throw kind == ToolApproverKinds.PlatformAdmin ? AdminFaults.Of(AdminErrorCodes.AdminOnly) : AdminFaults.Of(AdminErrorCodes.NotSystemOwner);
        }

        var reaching = await ToolDependants.ReachingAsync(admin, [tool.Id], ct);
        var problems = await ToolDependants.ProblemsAsync(admin, reaching, ct);
        admin.Db.ToolApprovals.Remove(approval);
        var before = new { definitionId = id, approverKind = kind, approver = approval.Approver, state = tool.State };
        if (tool.PinnedDefinitionId == id && tool.State == ToolStates.Active)
        {
            tool.State = ToolStates.PendingApproval;
        }

        await admin.Db.SaveChangesAsync(ct);
        var broken = await ToolDependants.NewProblemsAsync(admin, reaching, problems, ct);
        return new AdminChange<IReadOnlyList<BrokenAssistantDto>>(ToolDependants.Dto(broken), "approval.withdraw", AuditEntityTypes.Tool, tool.Id, before,
            new { definitionId = id, approverKind = kind, state = tool.State, affected = broken.Select(b => b.Name).ToList() })
        {
            DepartmentId = server.OwnerDepartmentId,
        };
    }

    /// <summary>
    /// Discovery's write: the server's protocol version, <c>serverInfo</c>, instructions and their hash; each listed tool that is not
    /// registered becomes a tool <c>pending-approval</c> (not allowed) with its definition; a registered tool listed at a definition
    /// it has no row for gets one (the start of re-approval after drift, linked to the matching observation).
    /// </summary>
    private async Task<AdminChange<ToolServer>> DiscoverAsync(Guid id, ServerListing listing, CancellationToken ct)
    {
        var server = await admin.Db.ToolServers.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var tools = await admin.Db.Tools.Where(t => t.ToolServerId == id).ToDictionaryAsync(t => t.Name, StringComparer.Ordinal, ct);
        var toolIds = tools.Values.Select(t => t.Id).ToList();
        var hashes = await admin.Db.ToolDefinitions.AsNoTracking().Where(d => toolIds.Contains(d.ToolId)).Select(d => new { d.ToolId, d.DefinitionHash }).ToListAsync(ct);
        var addedTools = new List<string>();
        var addedDefinitions = new List<string>();
        var skipped = 0;
        foreach (var listed in listing.Tools.DistinctBy(t => t.Name))
        {
            if (listed.Name.Length is 0 or > Tool.MaxName || listed.Definition.GetRawText().Length > MaxDefinitionChars)
            {
                // No name, a name over the MCP limit, or a definition larger than an approver can read: never registered.
                skipped++;
                continue;
            }

            if (!tools.TryGetValue(listed.Name, out var tool))
            {
                var definition = Parse(listed);
                tool = new Tool
                {
                    ToolServerId = id, Name = listed.Name, Title = Texts.Cut(definition.Title, Tool.MaxTitle), RiskLevel = ToolDefinitionRules.RiskOf(definition.Annotations),
                    IsAllowed = false, State = ToolStates.PendingApproval,
                };
                admin.Db.Tools.Add(tool);
                await admin.Db.SaveChangesAsync(ct);
                admin.Db.ToolDefinitions.Add(NewDefinition(tool.Id, definition, await admin.DatabaseNowAsync(ct))); // the tool's first
                addedTools.Add(listed.Name);
                continue;
            }

            if (!hashes.Any(h => h.ToolId == tool.Id && h.DefinitionHash.AsSpan().SequenceEqual(listed.Hash)))
            {
                var definition = NewDefinition(tool.Id, Parse(listed), await CaptureTimeAsync(tool.Id, ct));
                definition.ObservationId = await admin.Db.ToolDefinitionObservations.AsNoTracking()
                    .Where(o => o.ToolId == tool.Id && o.ObservedHash == listed.Hash).OrderByDescending(o => o.Id).Select(o => (long?)o.Id).FirstOrDefaultAsync(ct);
                admin.Db.ToolDefinitions.Add(definition);
                addedDefinitions.Add(listed.Name);
            }
        }

        var before = ToolServerAudit.Of(server);
        server.ProtocolVersion = Texts.Cut(listing.ProtocolVersion, 20);
        server.ServerInfo = listing.ServerInfo?.GetRawText() is { Length: <= MaxServerInfoChars } info ? info : null;
        server.InstructionsSnapshot = Texts.Cut(listing.Instructions, MaxInstructionsChars);
        server.InstructionsHash = DefinitionVerifier.InstructionsHash(listing.Instructions);
        server.LastDiscoveredAt = admin.Now;
        server.UpdatedAt = admin.Now;
        server.UpdatedBy = admin.Actor;
        return new AdminChange<ToolServer>(server, "discover", AuditEntityTypes.ToolServer, id, before,
            new { tools = listing.Tools.Count, addedTools, addedDefinitions, skipped, protocolVersion = server.ProtocolVersion })
        {
            DepartmentId = server.OwnerDepartmentId, Classification = server.Clearance,
        };
    }

    /// <summary>The fields a register and an update share, with V22's rules.</summary>
    private async Task ApplyAsync(ToolServer server, ToolServerRequest request, CancellationToken ct)
    {
        if (!ResidencyCeiling.TryParse(request.Residency, out var residency))
        {
            throw AdminFaults.Field("residency", AdminErrorCodes.InvalidValue);
        }

        server.Residency = ResidencyCeiling.ToHeader(residency);
        if (!ToolLevels.ResidencyAllowed(request.Clearance, residency))
        {
            throw AdminFaults.Field("residency", AdminErrorCodes.ToolServerRule, new Dictionary<string, string>
            {
                ["rule"] = $"a server that may receive {request.Clearance} conversations cannot run at residency {server.Residency}",
            });
        }

        if (!await admin.Db.Departments.AsNoTracking().AnyAsync(d => d.Id == request.OwnerDepartmentId, ct))
        {
            throw AdminFaults.Field("ownerDepartmentId", AdminErrorCodes.InvalidValue);
        }

        if (request.OwnerTeamId is { } team && !await admin.Db.Teams.AsNoTracking().AnyAsync(t => t.Id == team && t.DepartmentId == request.OwnerDepartmentId, ct))
        {
            throw AdminFaults.Field("ownerTeamId", AdminErrorCodes.InvalidValue);
        }

        if (await admin.Db.ToolServers.AsNoTracking().AnyAsync(s => s.Id != server.Id && (s.Slug == server.Slug || s.Name == server.Name), ct))
        {
            throw AdminFaults.Field("slug", AdminErrorCodes.AlreadyExists);
        }

        server.Hosting = ToolServerHostings.Hosted;
        server.AuthMode = ToolServerAuthModes.ClientCredentials;
        server.AuthSettings = new JsonObject { ["scope"] = string.IsNullOrWhiteSpace(request.Scope) ? null : request.Scope.Trim() }.ToJsonString();
        server.ContainsThirdPartyText = request.ContainsThirdPartyText;
        server.OwnerDepartmentId = request.OwnerDepartmentId;
        server.OwnerTeamId = request.OwnerTeamId;
        server.SystemOwnerSubjects = [.. request.SystemOwnerSubjects.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal)];
        server.TimeoutMs = request.TimeoutMs ?? server.TimeoutMs;
        server.MaxResponseBytes = request.MaxResponseBytes ?? server.MaxResponseBytes;
        server.MaxConcurrentCalls = request.MaxConcurrentCalls ?? server.MaxConcurrentCalls;
        server.UpdatedAt = admin.Now;
        server.UpdatedBy = admin.Actor;
    }

    /// <summary>V22's URL rule (tools design §4.2): absolute https (http only in Development) whose host resolves into the <c>mcp</c> network.</summary>
    private async Task CheckUrlAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri))
        {
            throw AdminFaults.Field("url", AdminErrorCodes.InvalidValue);
        }

        try
        {
            await guard.CheckAsync(uri, ct);
        }
        catch (ToolConnectionException e)
        {
            throw AdminFaults.Field("url", AdminErrorCodes.ToolServerRule, new Dictionary<string, string>
            {
                ["rule"] = e.Code == ToolConnectionException.UrlRefused
                    ? "the URL must be absolute https without user information"
                    : "the host must resolve into the network of the platform's hosted tool servers",
            });
        }
        catch (System.Net.Sockets.SocketException)
        {
            throw AdminFaults.Field("url", AdminErrorCodes.ToolServerRule, new Dictionary<string, string> { ["rule"] = "the host does not resolve" });
        }
    }

    /// <summary>
    /// Whether <paramref name="listing"/> shows an active, pinned tool of the server at another definition, or not at all: what
    /// the drift leader acts on (tools design §4.4).
    /// </summary>
    private static bool DriftSeen(ToolRegistrySnapshot registry, Guid serverId, ServerListing listing)
    {
        var listed = listing.Tools.GroupBy(t => t.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Hash, StringComparer.Ordinal);
        return registry.ToolsOf(serverId).Any(t => t.State == ToolStates.Active && registry.Pinned(t) is { } pinned &&
            (!listed.TryGetValue(t.Name, out var hash) || !hash.AsSpan().SequenceEqual(pinned.Hash)));
    }

    private static Kalla.ServiceDefaults.ApiFaultException Rule(string rule) =>
        AdminFaults.Field("tools", AdminErrorCodes.ToolServerRule, new Dictionary<string, string> { ["rule"] = rule });


    private async Task<ToolServer> LoadAsync(Guid id, CancellationToken ct) =>
        await admin.Db.ToolServers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    private bool IsSystemOwner(ToolServer server) => server.SystemOwnerSubjects.Contains(admin.Actor, StringComparer.Ordinal);

    /// <summary>
    /// Whether the caller reads every tool of <paramref name="server"/> with its URL, owners, approvals and pending definitions
    /// (admin design §3.3 "Who reads a tool's definition"): a platform admin or one of the server's listed system owners.
    /// </summary>
    private bool ReadsAll(ToolServer server) => admin.IsPlatformAdmin || IsSystemOwner(server);

    /// <summary>
    /// The tools the caller reads (admin design §3.3 "Who reads a tool's definition", #1295): every tool for a platform admin;
    /// else those granted to one of the caller's departments (a <c>ToolDepartmentGrants</c> row or <c>AllDepartments</c>, the
    /// ones it can link) and every tool of a server that lists the caller as a system owner. Their state is not considered.
    /// </summary>
    private IQueryable<Tool> ReadableTools()
    {
        var tools = admin.Db.Tools.AsNoTracking();
        if (admin.IsPlatformAdmin)
        {
            return tools;
        }

        var actor = admin.Actor;
        var departments = admin.Departments().Select(d => d.Id);
        var granted = admin.Db.ToolDepartmentGrants.Where(g => departments.Contains(g.DepartmentId)).Select(g => g.ToolId);
        var owned = admin.Db.ToolServers.Where(s => s.SystemOwnerSubjects.Contains(actor)).Select(s => s.Id);
        return tools.Where(t => t.AllDepartments || granted.Contains(t.Id) || owned.Contains(t.ToolServerId));
    }

    /// <summary>
    /// The server as the caller reads it (#1295): a platform admin or a listed system owner every tool, the URL, the auth scope, the
    /// system owners, the instructions and each tool's pending definitions; anyone else the tools it reads (<see cref="ReadableTools"/>)
    /// and the server's name, slug, levels, residency and state.
    /// </summary>
    private async Task<ToolServerDto> DetailAsync(ToolServer server, CancellationToken ct)
    {
        var full = ReadsAll(server);
        var tools = await (full ? admin.Db.Tools.AsNoTracking() : ReadableTools()).Where(t => t.ToolServerId == server.Id).OrderBy(t => t.Name).ToListAsync(ct);
        var toolIds = tools.Select(t => t.Id).ToList();
        var definitions = full
            ? await admin.Db.ToolDefinitions.AsNoTracking().Where(d => toolIds.Contains(d.ToolId)).Select(d => new { d.Id, d.ToolId, d.CapturedAt, d.PreRegistered }).ToListAsync(ct)
            : [];
        var definitionIds = definitions.Select(d => d.Id).ToList();
        var approvals = full
            ? (await admin.Db.ToolApprovals.AsNoTracking().Where(a => definitionIds.Contains(a.ToolDefinitionId)).Select(a => new { a.ToolDefinitionId, a.ApproverKind, a.Approver })
                .ToListAsync(ct)).ToLookup(a => a.ToolDefinitionId)
            : null;
        // Waiting for approval as Home counts them (AttentionList.ToolApprovalsAsync): not superseded (no pin yet, the pin while
        // its tool is pending-approval, or newer than the pin), the tool not removed, and not approved yet (§4.5); an older
        // definition and an approved pre-registration the server has not listed yet do not wait.
        bool Waiting(Tool tool, Guid id, DateTimeOffset capturedAt, bool preRegistered)
        {
            if (tool.State == ToolStates.Removed)
            {
                return false;
            }

            var pinned = definitions.FirstOrDefault(d => d.Id == tool.PinnedDefinitionId);
            var current = pinned is null || (id == pinned.Id && tool.State == ToolStates.PendingApproval) || capturedAt > pinned.CapturedAt;
            var given = approvals![id].ToList();
            var platform = given.FirstOrDefault(a => a.ApproverKind == ToolApproverKinds.PlatformAdmin);
            var owner = given.FirstOrDefault(a => a.ApproverKind == ToolApproverKinds.SystemOwner);
            var approved = platform is not null && (preRegistered || (owner is not null && owner.Approver != platform.Approver));
            return current && !approved;
        }

        var version = await admin.Db.ToolServers.AsNoTracking().Where(s => s.Id == server.Id).Select(s => s.Version).SingleAsync(ct);
        var names = full ? await ActorNames.OfAsync(admin, ServerEntities(server.Id, toolIds), ct) : new Dictionary<string, string>();
        return new ToolServerDto(server.Id, server.Name, server.Slug, full ? server.Url : null, server.Hosting, server.AuthMode, full ? ScopeOf(server.AuthSettings) : null,
            server.Clearance, server.ResultClassification, server.Residency, server.ContainsThirdPartyText, server.TimeoutMs, server.MaxResponseBytes,
            server.MaxConcurrentCalls, server.OwnerDepartmentId, full ? server.OwnerTeamId : null, full ? server.SystemOwnerSubjects : [], server.ProtocolVersion,
            !full || server.ServerInfo is null ? null : JsonDocument.Parse(server.ServerInfo).RootElement.Clone(),
            full ? server.InstructionsSnapshot : null, server.LastDiscoveredAt, server.State, IsSystemOwner(server),
            [.. tools.Select(t => ToolDto.Of(t, server) with
            {
                PendingDefinitionIds = [.. definitions.Where(d => d.ToolId == t.Id && Waiting(t, d.Id, d.CapturedAt, d.PreRegistered)).Select(d => d.Id)],
            })],
            server.UpdatedAt, full ? server.UpdatedBy : null, version.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            SystemOwnerNames = full ? server.SystemOwnerSubjects.Where(names.ContainsKey).ToDictionary(o => o, o => names[o], StringComparer.Ordinal) : [],
            UpdatedByName = full ? names.Name(server.UpdatedBy) : null,
        };
    }

    /// <summary>The audit entities whose actors name the people of a server's page: the server and its tools (#1325).</summary>
    private static IEnumerable<(string, Guid)> ServerEntities(Guid serverId, IEnumerable<Guid> toolIds) =>
        [(AuditEntityTypes.ToolServer, serverId), .. toolIds.Select(t => (AuditEntityTypes.Tool, t))];

    private async Task<ToolDefinitionDto> DefinitionDetailAsync(Guid id, CancellationToken ct)
    {
        var definition = await admin.Db.ToolDefinitions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var tool = await admin.Db.Tools.AsNoTracking().SingleAsync(t => t.Id == definition.ToolId, ct);
        var server = await admin.Db.ToolServers.AsNoTracking().SingleAsync(s => s.Id == tool.ToolServerId, ct);
        var full = ReadsAll(server);
        if (!full && (tool.PinnedDefinitionId != id || !await ReadableTools().AnyAsync(t => t.Id == tool.Id, ct)))
        {
            // #1295: anyone else reads the pinned definition of a tool granted to one of its departments, never a pending one.
            throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        var approvals = await admin.Db.ToolApprovals.AsNoTracking().Where(a => a.ToolDefinitionId == id).OrderBy(a => a.ApproverKind).ToListAsync(ct);
        var pinned = tool.PinnedDefinitionId is { } p && p != id ? await admin.Db.ToolDefinitions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == p, ct) : null;
        var schema = Element(definition.InputSchema);
        var names = full ? await ActorNames.OfAsync(admin, ServerEntities(server.Id, [tool.Id]), ct) : new Dictionary<string, string>();
        return new ToolDefinitionDto(definition.Id, tool.Id, tool.Name, server.Id, server.Slug, tool.State, definition.Title, definition.Description, schema,
            definition.OutputSchema is null ? null : Element(definition.OutputSchema), definition.Annotations is null ? null : Element(definition.Annotations),
            Convert.ToHexStringLower(definition.DefinitionHash), ToolDefinitionRules.RiskOf(definition), definition.PreRegistered, full ? definition.PreRegisteredBy : null, definition.CapturedAt,
            full ? definition.ObservationId : null, tool.PinnedDefinitionId == id, ToolDefinitionRules.Entry(definition, approvals).IsApproved,
            full ? [.. approvals.Select(a => new ToolApprovalDto(a.ApproverKind, a.Approver, a.Comment, a.ApprovedAt) { ApproverName = names.Name(a.Approver) })] : [],
            [.. ToolDefinitionWarnings.For(definition.Title, definition.Description, schema)],
            pinned is null ? null : new PinnedDefinitionDto(pinned.Id, pinned.Title, pinned.Description, Element(pinned.InputSchema),
                pinned.Annotations is null ? null : Element(pinned.Annotations)))
        {
            PreRegisteredByName = full ? names.Name(definition.PreRegisteredBy) : null,
        };
    }

    private async Task<IReadOnlyList<PreRegistrationDto>> PreRegistrationsAsync(Guid serverId, CancellationToken ct)
    {
        var rows = await (from d in admin.Db.ToolDefinitions.AsNoTracking()
               join t in admin.Db.Tools.AsNoTracking() on d.ToolId equals t.Id
               where t.ToolServerId == serverId && d.PreRegistered && t.PinnedDefinitionId != d.Id
               orderby t.Name, d.CapturedAt
               select new PreRegistrationDto(d.Id, t.Id, t.Name, d.PreRegisteredBy, d.CapturedAt,
                   admin.Db.ToolApprovals.Where(a => a.ToolDefinitionId == d.Id && a.ApproverKind == ToolApproverKinds.PlatformAdmin)
                       .Select(a => (DateTimeOffset?)a.ApprovedAt).FirstOrDefault())).ToListAsync(ct);
        var names = await ActorNames.OfAsync(admin, ServerEntities(serverId, rows.Select(r => r.ToolId)), ct);
        return [.. rows.Select(r => r with { PreRegisteredByName = names.Name(r.PreRegisteredBy) })];
    }

    private async Task<ToolGrantsDto> GrantsAsync(Tool tool, CancellationToken ct)
    {
        var current = await admin.Db.Tools.AsNoTracking().SingleAsync(t => t.Id == tool.Id, ct);
        var server = await admin.Db.ToolServers.AsNoTracking().SingleAsync(s => s.Id == tool.ToolServerId, ct);
        var full = ReadsAll(server);
        var grants = await (from g in admin.Db.ToolDepartmentGrants.AsNoTracking()
                            join d in admin.Db.Departments.AsNoTracking() on g.DepartmentId equals d.Id
                            where g.ToolId == tool.Id
                            orderby d.Name
                            select new ToolGrantDto(g.DepartmentId, d.Name, full ? g.GrantedBy : null, g.GrantedAt)).ToListAsync(ct);
        var names = full ? await ActorNames.OfAsync(admin, [(AuditEntityTypes.Tool, tool.Id)], ct) : new Dictionary<string, string>();
        return new ToolGrantsDto(tool.Id, current.AllDepartments, [.. grants.Select(g => g with { GrantedByName = names.Name(g.GrantedBy) })]);
    }

    /// <summary>A golden <c>tools/list</c>: the result object (<c>{ "tools": [...] }</c>) or its array, each entry read as an MCP tool.</summary>
    private static List<ListedTool> ParseGolden(JsonElement golden)
    {
        var array = golden.ValueKind == JsonValueKind.Object && golden.TryGetProperty("tools", out var tools) ? tools : golden;
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is 0 or > DefinitionVerifier.MaxTools)
        {
            throw AdminFaults.Field("tools", AdminErrorCodes.InvalidValue);
        }

        var parsed = new List<ListedTool>();
        foreach (var entry in array.EnumerateArray())
        {
            McpTool? tool;
            try
            {
                tool = entry.Deserialize<McpTool>(McpJsonUtilities.DefaultOptions);
            }
            catch (JsonException)
            {
                tool = null;
            }

            if (tool is null || string.IsNullOrEmpty(tool.Name) || tool.Name.Length > Tool.MaxName)
            {
                throw AdminFaults.Field("tools", AdminErrorCodes.InvalidValue);
            }

            // Serialised as a listing is (DefinitionVerifier.ListAsync), so the hash is the one the hub will observe.
            var definition = JsonSerializer.SerializeToElement(tool, McpJsonUtilities.DefaultOptions);
            parsed.Add(new ListedTool(tool.Name, definition, ToolDefinitionHash.Compute(definition)));
        }

        if (parsed.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != parsed.Count)
        {
            throw AdminFaults.Field("tools", AdminErrorCodes.InvalidValue);
        }

        return parsed;
    }

    private sealed record ParsedDefinition(string? Title, string? Description, string InputSchema, string? OutputSchema, string? Annotations, byte[] Hash);

    private static ParsedDefinition Parse(ListedTool listed)
    {
        var d = listed.Definition;
        string? Raw(string name) => d.TryGetProperty(name, out var v) && v.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? v.GetRawText() : null;
        string? Text(string name) => d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new ParsedDefinition(Text("title"), Text("description"), Raw("inputSchema") ?? "{}", Raw("outputSchema"), Raw("annotations"), listed.Hash);
    }

    /// <summary>
    /// When a new definition of <paramref name="toolId"/> is captured: the database's clock (<see cref="AdminContext.DatabaseNowAsync"/>),
    /// one for every replica, and after the tool's newest definition even when that clock has stepped back, since
    /// <see cref="ToolDefinitionRules.IsSuperseded"/> orders a tool's definitions by it (#1578). Called under the config lock.
    /// </summary>
    private async Task<DateTimeOffset> CaptureTimeAsync(Guid toolId, CancellationToken ct)
    {
        var now = await admin.DatabaseNowAsync(ct);
        var newest = await admin.Db.ToolDefinitions.Where(d => d.ToolId == toolId).MaxAsync(d => (DateTimeOffset?)d.CapturedAt, ct);
        // One microsecond, the resolution of timestamptz.
        return newest is { } n && n >= now ? n.AddTicks(TimeSpan.TicksPerMicrosecond) : now;
    }

    private static ToolDefinition NewDefinition(Guid toolId, ListedTool listed, DateTimeOffset capturedAt) => NewDefinition(toolId, Parse(listed), capturedAt);

    private static ToolDefinition NewDefinition(Guid toolId, ParsedDefinition definition, DateTimeOffset capturedAt) => new()
    {
        ToolId = toolId, DefinitionHash = definition.Hash, Title = Texts.Cut(definition.Title, Tool.MaxTitle), Description = definition.Description,
        InputSchema = definition.InputSchema, OutputSchema = definition.OutputSchema, Annotations = definition.Annotations, CapturedAt = capturedAt,
    };

    /// <summary>The server as the hub connects to it.</summary>
    private static ToolServerEntry Entry(ToolServer server) =>
        new(server.Id, server.Slug, server.Name, server.State, server.Clearance, server.ResultClassification,
            ResidencyCeiling.TryParse(server.Residency, out var r) ? r : Residency.OnPrem, server.ContainsThirdPartyText)
        {
            Url = server.Url, Hosting = server.Hosting, AuthMode = server.AuthMode, AuthScope = ScopeOf(server.AuthSettings), TimeoutMs = server.TimeoutMs,
            MaxResponseBytes = server.MaxResponseBytes, MaxConcurrentCalls = server.MaxConcurrentCalls, InstructionsHash = server.InstructionsHash,
        };

    private static string? ScopeOf(string authSettings)
    {
        try
        {
            return JsonNode.Parse(authSettings)?["scope"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
