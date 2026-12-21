using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.ServiceDefaults;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// The write tools (admin design §18.12): <c>pause_source</c>, <c>resume_source</c>, <c>sync_source</c>, <c>cancel_run</c> and
/// <c>save_assistant_draft</c>. Each preview calls its route's checks without saving and says what the card shows from stored values;
/// each change calls its route's write, which the confirmation route alone runs (§18.11). Field names are keys of
/// <see cref="AdminAssistantToolTexts.Label"/>, warnings keys of <see cref="AdminAssistantToolTexts.Warning"/>.
/// </summary>
public sealed partial class AdminToolRegistry
{
    // Constants, not static fields: Tools reads them, and static initializers of a partial class run in no fixed order across files.
    private const string SourceIdSchema = """
        {
          "type": "object",
          "properties": { "id": { "type": "string", "format": "uuid", "description": "The source's id." } },
          "required": ["id"],
          "additionalProperties": false
        }
        """;

    private const string RunIdSchema = """
        {
          "type": "object",
          "properties": { "id": { "type": "string", "format": "uuid", "description": "The run's id." } },
          "required": ["id"],
          "additionalProperties": false
        }
        """;

    private const string DraftSchema = """
        {
          "type": "object",
          "properties": {
            "id": { "type": "string", "format": "uuid", "description": "The assistant's id." },
            "systemPrompt": { "type": "string", "maxLength": 20000, "description": "The new instructions in full: the whole text the draft will hold, never a part of it." },
            "gatewayModel": { "type": "string", "minLength": 1, "maxLength": 200, "description": "The answer model's name, as get_assistant shows a version's model." },
            "collectionLinks": {
              "type": "array",
              "maxItems": 20,
              "description": "The knowledge bases the draft links, the whole list: a knowledge base left out is unlinked.",
              "items": {
                "type": "object",
                "properties": {
                  "collectionId": { "type": "string", "format": "uuid", "description": "The knowledge base's id." },
                  "tags": { "type": "array", "maxItems": 20, "items": { "type": "string", "maxLength": 50 }, "description": "The topics the link keeps; the whole knowledge base when left out or empty." }
                },
                "required": ["collectionId"],
                "additionalProperties": false
              }
            }
          },
          "required": ["id"],
          "additionalProperties": false
        }
        """;

    private const string NoChangeTitle = "The arguments change nothing in the draft.";

    // ---- pause_source, resume_source ----------------------------------------------------------------------------------------

    [AdminTool(AdminPolicies.Edit, "PauseSource", Tier = AdminToolTier.Write)]
    private static Task<AdminToolPreview> PreviewPauseSourceAsync(AdminToolCall call, CancellationToken ct) => PreviewSourceStateAsync(call, SourceStates.Paused, ct);

    private static Task<AdminToolApplied> PauseSourceAsync(AdminToolCall call, string expectedVersion, CancellationToken ct) =>
        SetSourceStateAsync(call, SourceStates.Paused, expectedVersion, ct);

    [AdminTool(AdminPolicies.Edit, "ResumeSource", Tier = AdminToolTier.Write)]
    private static Task<AdminToolPreview> PreviewResumeSourceAsync(AdminToolCall call, CancellationToken ct) => PreviewSourceStateAsync(call, SourceStates.Active, ct);

    private static Task<AdminToolApplied> ResumeSourceAsync(AdminToolCall call, string expectedVersion, CancellationToken ct) =>
        SetSourceStateAsync(call, SourceStates.Active, expectedVersion, ct);

    /// <summary>
    /// The card of a pause or resume: the state before and after, the knowledge base, the schedule in force (the cron text, as the
    /// server has no words for it; marked when it is the platform default, as the source page marks it), and the next scheduled
    /// fetch now and after the change (none while paused, in the page's words). Already in that state: the warning, and the route
    /// would only write its audit entry.
    /// </summary>
    private static async Task<AdminToolPreview> PreviewSourceStateAsync(AdminToolCall call, string state, CancellationToken ct)
    {
        var admin = call.Admin;
        var source = await SourceEndpoints.CheckStateAsync(admin, call.Id("id"), state, ct);
        var collection = await admin.Db.Collections.AsNoTracking().Where(c => c.Id == source.CollectionId).Select(c => new { c.Name, c.Classification }).SingleAsync(ct);
        var (inForce, next) = await SourceDto.ScheduleAsync(admin, source, source.State, ct);
        var (_, nextAfter) = await SourceDto.ScheduleAsync(admin, source, state, ct);
        var schedule = inForce is not null && source.Schedule is null ? AdminAssistantToolTexts.PlatformDefault(inForce) : inForce;
        List<string> warnings = source.State != state ? []
            : [state == SourceStates.Paused ? AdminWriteWarnings.SourceAlreadyPaused : AdminWriteWarnings.SourceAlreadyActive];
        return new AdminToolPreview(SourceTarget(source),
            [
                new(AdminWriteFields.State, source.State, state), new(AdminWriteFields.Collection, collection.Name, collection.Name),
                new(AdminWriteFields.Schedule, schedule, schedule), new(AdminWriteFields.NextRun, NextFetch(source.State, next), NextFetch(state, nextAfter)),
            ],
            warnings, source.Version.ToString(CultureInfo.InvariantCulture), Highest([source.Classification, collection.Classification]));
    }

    private static async Task<AdminToolApplied> SetSourceStateAsync(AdminToolCall call, string state, string expectedVersion, CancellationToken ct)
    {
        var source = await SourceEndpoints.SetStateAsync(call.Admin, call.Id("id"), state, expectedVersion, ct);
        var route = AdminRoutes.Source(source.Id);
        return new AdminToolApplied(new AdminToolRef(source.Id, source.Name, route), route);
    }

    // ---- sync_source -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The card of a sync: the knowledge base, the source's last run and its state, and the new run (a <c>queued</c> sync job). A run
    /// already running or a sync already queued: the warning, and no second one starts (the route answers that one).
    /// </summary>
    [AdminTool(AdminPolicies.Edit, "SyncSource", Tier = AdminToolTier.Write)]
    private static async Task<AdminToolPreview> PreviewSyncSourceAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var (source, collection) = await SourceEndpoints.CheckSyncAsync(admin, call.Id("id"), ct);
        var last = await admin.Db.Runs.AsNoTracking().Where(r => r.SourceId == source.Id).OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id)
            .Select(r => new { r.StartedAt, r.State }).FirstOrDefaultAsync(ct);
        var already = await SourceEndpoints.QueuedSyncAsync(admin, source.Id, ct);
        var running = already is null ? null : already.RunId is not null ? RunStates.Running : JobStates.Queued;
        return new AdminToolPreview(SourceTarget(source),
            [
                new(AdminWriteFields.Collection, collection.Name, collection.Name), new(AdminWriteFields.LastRun, CardTime(last?.StartedAt), CardTime(last?.StartedAt)),
                new(AdminWriteFields.LastRunState, last?.State, last?.State), new(AdminWriteFields.NewRun, running, running ?? JobStates.Queued),
            ],
            already is null ? [] : [AdminWriteWarnings.SyncAlreadyRunning], source.Version.ToString(CultureInfo.InvariantCulture),
            Highest([source.Classification, collection.Classification]));
    }

    /// <summary>The sync, expecting the source as the preview saw it; the page to show is the running run when there was one.</summary>
    private static async Task<AdminToolApplied> SyncSourceAsync(AdminToolCall call, string expectedVersion, CancellationToken ct)
    {
        var id = call.Id("id");
        var started = await SourceEndpoints.SyncAsync(id, SyncKind.Sync, call.Admin, ct, expectedVersion);
        var name = await SourceEndpoints.Scoped(call.Admin).AsNoTracking().Where(s => s.Id == id).Select(s => s.Name).SingleAsync(ct);
        var route = AdminRoutes.Source(id);
        return new AdminToolApplied(new AdminToolRef(id, name, route), started.RunId is { } run ? AdminRoutes.Run(run) : route);
    }

    // ---- cancel_run --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The card of a cancel: the run (named by its source, as Home's run items are), its state before and after, its phase, the pages
    /// processed while it runs, and its start. The version a confirmation expects is the run's state (a run has no version).
    /// </summary>
    [AdminTool(AdminPolicies.Edit, "CancelRun", Tier = AdminToolTier.Write)]
    private static async Task<AdminToolPreview> PreviewCancelRunAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var run = await RunEndpoints.CheckCancelAsync(admin, call.Id("id"), ct);
        var owner = await RunSourceAsync(admin, run.SourceId, ct);
        var live = await RunLive.WithProgressAsync(admin, RunSummary.Of(run), run.Classification, run.SourceId, ct);
        var progress = live.Progress is { } p ? AdminAssistantToolTexts.Progress(p.Processed, p.Admitted) : null;
        // The phase is a running run's, as the run page shows it only while the run goes.
        var phase = run.State == RunStates.Running ? run.Phase : null;
        return new AdminToolPreview(new AdminToolTarget(AuditEntityTypes.Run, run.Id, owner.Name, AdminRoutes.Run(run.Id)),
            [
                new(AdminWriteFields.State, run.State, RunStates.Cancelled), new(AdminWriteFields.Phase, phase, phase),
                new(AdminWriteFields.Progress, progress, progress), new(AdminWriteFields.Started, CardTime(run.StartedAt), CardTime(run.StartedAt)),
            ],
            [], run.State, Highest([run.Classification, owner.Classification, owner.CollectionClassification]));
    }

    private static async Task<AdminToolApplied> CancelRunAsync(AdminToolCall call, string expectedVersion, CancellationToken ct)
    {
        var started = await RunEndpoints.CancelAsync(call.Admin, call.Id("id"), ct, expectedVersion);
        var sourceId = await call.Admin.Db.Runs.AsNoTracking().Where(r => r.Id == started.RunId).Select(r => r.SourceId).SingleAsync(ct);
        var route = AdminRoutes.Run(started.RunId);
        return new AdminToolApplied(new AdminToolRef(started.RunId, (await RunSourceAsync(call.Admin, sourceId, ct)).Name, route), route);
    }

    /// <summary>A run's source by name with its level and its knowledge base's (the route has checked the scope).</summary>
    private static Task<RunSourceRow> RunSourceAsync(AdminContext admin, Guid sourceId, CancellationToken ct) =>
        (from s in admin.Db.Sources.AsNoTracking()
         join c in admin.Db.Collections.AsNoTracking() on s.CollectionId equals c.Id
         where s.Id == sourceId
         select new RunSourceRow(s.Name, s.Classification, c.Classification)).SingleAsync(ct);

    private sealed record RunSourceRow(string Name, string Classification, string CollectionClassification);

    // ---- save_assistant_draft ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The card of a draft save (§18.12): before and after per changed field (the instructions as text, the knowledge bases as one
    /// line each), and every V-rule finding on the draft it would leave, as the Build tab lists them. The fields not given keep the
    /// draft's values, or the published version's without a draft; a call that changes nothing is refused as invalid arguments. It
    /// never publishes.
    /// </summary>
    [AdminTool(AdminPolicies.Edit, "SaveAssistantDraft", Tier = AdminToolTier.Write)]
    private static async Task<AdminToolPreview> PreviewSaveAssistantDraftAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var proposal = await AssistantDrafts.ProposeDraftAsync(admin, call.Id("id"), from => DraftRequestOf(call, from), ct, call.Service<GatewayModelCheck>());
        var (from, to) = (proposal.From, proposal.Proposed);
        List<Guid> linked = [.. from.CollectionLinks.Concat(to.CollectionLinks).Select(l => l.CollectionId).Distinct()];
        var names = await AssistantQueries.CollectionNamesAsync(admin, linked, ct);
        List<AdminToolChange> changes = [];
        void Change(string field, string? before, string? after)
        {
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                changes.Add(new AdminToolChange(field, before, after));
            }
        }

        Change(AdminWriteFields.Instructions, from.SystemPrompt, to.SystemPrompt);
        Change(AdminWriteFields.Model, from.GatewayModel, to.GatewayModel);
        Change(AdminWriteFields.KnowledgeBases, CardLinks(from.CollectionLinks, names), CardLinks(to.CollectionLinks, names));
        if (changes.Count == 0)
        {
            throw new ApiFaultException(StatusCodes.Status400BadRequest, NoChangeTitle);
        }

        List<string> warnings = [.. proposal.Warnings.Select(w => w.Code.Code)];
        if (call.Has("systemPrompt") && from.SystemPrompt.Length > MaxText)
        {
            // get_assistant gave the model the instructions cut: a full text written from them would lose the rest.
            warnings.Insert(0, AdminWriteWarnings.InstructionsWereCut);
        }

        var assistant = proposal.Assistant;
        var level = await LevelAsync(admin, [assistant.Classification], [], [.. linked.Where(names.ContainsKey)], [], ct);
        return new AdminToolPreview(new AdminToolTarget(AuditEntityTypes.Assistant, assistant.Id, assistant.Name, AdminRoutes.Assistant(assistant.Id)), changes,
            [.. warnings.Distinct(StringComparer.Ordinal)], proposal.ExpectedVersion, level);
    }

    /// <summary>
    /// The save of the stored arguments on the draft as it is now, expecting the draft (or, without one, the assistant) the preview
    /// saw, so a draft changed, published or discarded since is <c>concurrent_change</c>.
    /// </summary>
    private static async Task<AdminToolApplied> SaveAssistantDraftAsync(AdminToolCall call, string expectedVersion, CancellationToken ct)
    {
        var id = call.Id("id");
        var proposal = await AssistantDrafts.ProposeDraftAsync(call.Admin, id, from => DraftRequestOf(call, from), ct);
        var request = proposal.Request with
        {
            Version = expectedVersion.StartsWith(DraftProposal.DraftPrefix, StringComparison.Ordinal) ? expectedVersion[DraftProposal.DraftPrefix.Length..] : null,
        };
        var (assistant, _) = await AssistantDrafts.SaveDraftAsync(call.Admin, id, request, ct, expectedVersion);
        var route = AdminRoutes.Assistant(assistant.Id);
        return new AdminToolApplied(new AdminToolRef(assistant.Id, assistant.Name, route), route);
    }

    /// <summary>
    /// The route's body for the call: the fields the call gives, every other one from <paramref name="from"/> (the draft, or the copy
    /// of the published version a save starts from), so a field left out is never blanked. Skills and tools stay as they are.
    /// </summary>
    private static DraftRequest DraftRequestOf(AdminToolCall call, AssistantVersion from)
    {
        using var steps = JsonDocument.Parse(from.QuerySteps);
        using var notFound = JsonDocument.Parse(from.NotFound);
        return new DraftRequest
        {
            GatewayModel = call.Has("gatewayModel") ? call.Text("gatewayModel") : from.GatewayModel,
            SystemPrompt = call.Text("systemPrompt") ?? from.SystemPrompt,
            QuerySteps = steps.RootElement.Clone(),
            NotFound = notFound.RootElement.Clone(),
            CollectionLinks = call.Has("collectionLinks")
                ? call.Value<List<CollectionLinkRequest>>("collectionLinks") ?? []
                : [.. from.CollectionLinks.Select(l => new CollectionLinkRequest { CollectionId = l.CollectionId, Tags = l.Tags })],
        };
    }

    /// <summary>A version's knowledge bases on a card: one line each, its name (an id where the caller may not see it) and its topics.</summary>
    private static string CardLinks(IReadOnlyList<CollectionLink> links, IReadOnlyDictionary<Guid, string> names) =>
        string.Join('\n', links.Select(l =>
        {
            var name = names.GetValueOrDefault(l.CollectionId) ?? l.CollectionId.ToString();
            return l.Tags.Count == 0 ? name : $"{name} (topics: {string.Join(", ", l.Tags)})";
        }));

    // ---- shared ------------------------------------------------------------------------------------------------------------

    private static AdminToolTarget SourceTarget(Source source) => new(AuditEntityTypes.Source, source.Id, source.Name, AdminRoutes.Source(source.Id));

    /// <summary>A time on a card as the admin pages write one (<c>formatDateTime</c>: <c>5 Dec 2026, 01:10</c>, Europe/Stockholm); null stays null.</summary>
    public static string? CardTime(DateTimeOffset? at) =>
        at is { } time ? TimeZoneInfo.ConvertTime(time, StockholmTime.Zone).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) : null;

    /// <summary>The next scheduled fetch of a source in <paramref name="state"/>: the source page's words while paused, else its time.</summary>
    private static string? NextFetch(string state, DateTimeOffset? next) =>
        state == SourceStates.Paused ? AdminAssistantToolTexts.NoFetchWhilePaused : CardTime(next);
}

/// <summary>The fields of the write tools' cards (admin design §18.12), each with a fixed label in <see cref="AdminAssistantToolTexts.Label"/>.</summary>
public static class AdminWriteFields
{
    public const string State = "state";
    public const string Collection = "collection";
    public const string Schedule = "schedule";
    public const string NextRun = "nextRun";
    public const string LastRun = "lastRun";
    public const string LastRunState = "lastRunState";
    public const string NewRun = "newRun";
    public const string Phase = "phase";
    public const string Progress = "progress";
    public const string Started = "started";
    public const string Instructions = "systemPrompt";
    public const string Model = "gatewayModel";
    public const string KnowledgeBases = "collectionLinks";
}

/// <summary>The write tools' own warnings (beside the V-rules' codes), each with a fixed text in <see cref="AdminAssistantToolTexts.Warning"/>.</summary>
public static class AdminWriteWarnings
{
    public const string SourceAlreadyPaused = "source_already_paused";
    public const string SourceAlreadyActive = "source_already_active";
    public const string SyncAlreadyRunning = "sync_already_running";
    public const string InstructionsWereCut = "instructions_were_cut";
}
