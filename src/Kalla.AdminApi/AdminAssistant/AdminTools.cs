using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Security;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// The tools (admin design §18.4, §19.3). Each is a method with <see cref="AdminToolAttribute"/>, calls its route's query and cuts
/// the response for a model: at most <c>limit</c> rows with the total, long text cut at <see cref="MaxText"/> characters,
/// <c>{ id, name, route }</c> for every object, the level of the objects returned and their links.
/// </summary>
public sealed partial class AdminToolRegistry
{
    // Before Tools, which reads it: static initializers run in the order of the file.
    private static readonly string LimitSchema = string.Create(CultureInfo.InvariantCulture,
        $$"""{ "type": "integer", "minimum": 1, "maximum": {{MaxLimit}}, "description": "The most rows of each list ({{DefaultLimit}} when left out, {{MaxLimit}} at most). Leave it out unless the first rows were not enough." }""");

    /// <summary>Every tool, by name.</summary>
    public static IReadOnlyList<AdminTool> Tools { get; } =
    [
        AdminTool.Of("get_overview",
            "Home of the admin for the user: what needs attention in the user's departments, the setup checklists of knowledge bases not done yet, the published assistants' questions, feedback and cost over the last 7 days, and the runs of the last 24 hours, the job queue and the syncs. Each attention item names its object, says in `meaning` what its `kind` is about, gives the page where it is dealt with (`route`) and the object's own page when that is another one (`objectRoute`), and carries the figures in `details` (a source item also its knowledge base and the run to read with get_run). Each list holds at most `limit` items and its total. Start here for what is wrong or needs doing.",
            $$"""{ "type": "object", "properties": { "limit": {{LimitSchema}} }, "additionalProperties": false }""",
            GetOverviewAsync),
        AdminTool.Of("list_assistants",
            "The assistants of the user's departments by name: level, state, published version, model, linked knowledge bases and questions in the last 7 days. `q` matches the name or the slug; `page` and `limit` page through the list. Use it to find an assistant's id by its name.",
            $$"""
            {
              "type": "object",
              "properties": {
                "q": { "type": "string", "maxLength": 200, "description": "Part of the assistant's name or slug." },
                "page": { "type": "integer", "minimum": 1, "maximum": 10000, "description": "The page, from 1." },
                "limit": {{LimitSchema}}
              },
              "additionalProperties": false
            }
            """,
            ListAssistantsAsync),
        AdminTool.Of("get_assistant",
            "One assistant by id: its fields, its published version and its draft with their instructions and linked knowledge bases, and the clients it is offered in.",
            """
            {
              "type": "object",
              "properties": { "id": { "type": "string", "format": "uuid", "description": "The assistant's id." } },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            GetAssistantAsync),
        AdminTool.Of("list_collections",
            "The knowledge bases by name: the user's departments' (`view` mine, the default), those other departments share with them (shared) or both (all). Each row has its level, owning department, sharing, contact, live document count and topics; the user's own rows also the latest run and the latest evaluation's recall, a shared row neither. `q` matches the name or the slug; `page` and `limit` page through the list. Use it to find a knowledge base's id by its name.",
            $$"""
            {
              "type": "object",
              "properties": {
                "view": { "type": "string", "enum": ["mine", "shared", "all"], "description": "Whose knowledge bases: mine (the default), shared or all." },
                "q": { "type": "string", "maxLength": 200, "description": "Part of the knowledge base's name or slug." },
                "page": { "type": "integer", "minimum": 1, "maximum": 10000, "description": "The page, from 1." },
                "limit": {{LimitSchema}}
              },
              "additionalProperties": false
            }
            """,
            ListCollectionsAsync),
        AdminTool.Of("get_collection",
            "One knowledge base by id. For the user's own: its fields, retrieval settings, sharing, live document count and the assistants that link it (at most `limit`, with their total). For one another department shares with the user: the shared summary only (name, owning department, level, contact, document count, topics).",
            $$"""
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "format": "uuid", "description": "The knowledge base's id." },
                "limit": {{LimitSchema}}
              },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            GetCollectionAsync),
        AdminTool.Of("list_sources",
            "The sources of one of the user's own knowledge bases by name: type, level, state (active or paused), live document count and the latest run with its state and id. At most `limit` sources with their total. A knowledge base only shared with the user shows no sources. Sources cannot be searched by name: to find one, call this for each knowledge base of list_collections in the same step. A source is failing when its latest run failed; why is in get_run of that run.",
            $$"""
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "format": "uuid", "description": "The knowledge base's id." },
                "limit": {{LimitSchema}}
              },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            ListSourcesAsync),
        AdminTool.Of("list_runs",
            "The runs of one of the user's sources, newest first: kind, trigger, state, the counts of documents added, updated, unchanged, deleted and failed, cost, start and end, and the live progress of a running run. At most `limit` runs; `next` is the `after` value of the next page, null at the end.",
            $$"""
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "format": "uuid", "description": "The source's id." },
                "after": { "type": "string", "format": "uuid", "description": "The `next` value of the previous page: the runs after that run." },
                "limit": {{LimitSchema}}
              },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            ListRunsAsync),
        AdminTool.Of("get_run",
            "One run of the user's sources by id: its state and counts, its source and knowledge base, whether it can be continued, and its report as JSON text, cut at 8,000 characters: for a crawl the traversal and completeness, removal checks, failures by reason (counts only; broken links apart), traps, politeness and rendering, and for every source type the deletions per reason and decision. Why a run failed or finished with remarks is in the report: `verdict` names the failure, `completeness.reasons` and the failures by reason say what went wrong. The run's id comes from list_sources (`lastRun`), list_runs or get_overview.",
            """
            {
              "type": "object",
              "properties": { "id": { "type": "string", "format": "uuid", "description": "The run's id." } },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            GetRunAsync),
        AdminTool.Of("get_content_gaps",
            "An assistant's content-gap report for a period: its questions, how many ended not found or were answered from general knowledge, and per nearest document (the first search hit, or no hit) those two counts, most first. At most `limit` documents with their total. The period is `from` to `to`, inclusive dates in Europe/Stockholm, the last 30 days by default and at most 400 days.",
            $$"""
            {
              "type": "object",
              "properties": {
                "id": { "type": "string", "format": "uuid", "description": "The assistant's id." },
                "from": { "type": "string", "format": "date", "description": "The first day, as yyyy-MM-dd (when left out, the period is the 30 days up to `to`)." },
                "to": { "type": "string", "format": "date", "description": "The last day, as yyyy-MM-dd (today when left out)." },
                "limit": {{LimitSchema}}
              },
              "required": ["id"],
              "additionalProperties": false
            }
            """,
            GetContentGapsAsync),
        AdminTool.Of("get_object_costs",
            "One assistant's or one knowledge base's cost for a period (`kind` picks which): per period, step and (for an assistant) client, the calls, tokens and the gateway's cost apart from the estimate, with the totals; for an assistant also its turns and their cost per outcome. A knowledge base's cost is shown to its own department only. At most `limit` rows of each list with their totals. The period is `from` to `to`, inclusive dates in Europe/Stockholm, the last 30 days by day by default; at most 400 days by day or 36 months by month.",
            $$"""
            {
              "type": "object",
              "properties": {
                "kind": { "type": "string", "enum": ["assistant", "collection"], "description": "An assistant's cost or a knowledge base's." },
                "id": { "type": "string", "format": "uuid", "description": "The assistant's or knowledge base's id." },
                "from": { "type": "string", "format": "date", "description": "The first day, as yyyy-MM-dd (when left out, the period is the 30 days up to `to`)." },
                "to": { "type": "string", "format": "date", "description": "The last day, as yyyy-MM-dd (today when left out)." },
                "granularity": { "type": "string", "enum": ["day", "month"], "description": "Rows per day (the default) or per calendar month." },
                "limit": {{LimitSchema}}
              },
              "required": ["kind", "id"],
              "additionalProperties": false
            }
            """,
            GetObjectCostsAsync),
        AdminTool.Of("get_cost_report",
            "The cost report of the user's departments for a period: per period, department, assistant or knowledge base, step and client, the calls, tokens and the gateway's cost apart from the estimate, with the totals. `departmentId` narrows it to one of the user's departments and `kind` to assistants or knowledge bases. At most `limit` rows with their total; the totals cover every row. The period is as for get_object_costs.",
            $$"""
            {
              "type": "object",
              "properties": {
                "from": { "type": "string", "format": "date", "description": "The first day, as yyyy-MM-dd (when left out, the period is the 30 days up to `to`)." },
                "to": { "type": "string", "format": "date", "description": "The last day, as yyyy-MM-dd (today when left out)." },
                "granularity": { "type": "string", "enum": ["day", "month"], "description": "Rows per day (the default) or per calendar month." },
                "departmentId": { "type": "string", "format": "uuid", "description": "One of the user's departments; all of them when left out." },
                "kind": { "type": "string", "enum": ["assistant", "collection"], "description": "Only assistants or only knowledge bases; both when left out." },
                "limit": {{LimitSchema}}
              },
              "additionalProperties": false
            }
            """,
            GetCostReportAsync),
        AdminTool.Of("explain_access",
            "Why an assistant is or is not available to a client and a subject: the first policy step that fails with its stable deny code, the HTTP status the platform would answer, and when allowed the effective level and residency ceiling. The subject is an application key (`key`, id = the key's id), an Open WebUI user (`owui-user`, id = its sub) or an Entra user (`entra-user`, id = its oid, with the departments, groups and token scopes to assume). `action` is what to explain, a chat turn by default. `clientId` is one of the assistant's clients (get_assistant, `audiences`). The subject's id is an identifier, never a person's name or e-mail address: when the user names a person without an id, do not call this tool with a guess (an unknown id is answered as any signed-in user would be), ask for the Open WebUI user id or the Entra object id with the user's departments and groups.",
            """
            {
              "type": "object",
              "properties": {
                "clientId": { "type": "string", "format": "uuid", "description": "The client's id." },
                "assistantId": { "type": "string", "format": "uuid", "description": "The assistant's id." },
                "subject": {
                  "type": "object",
                  "properties": {
                    "kind": { "type": "string", "enum": ["key", "owui-user", "entra-user"], "description": "Who asks." },
                    "id": { "type": "string", "minLength": 1, "maxLength": 200, "description": "The key's id, the Open WebUI sub or the Entra oid." },
                    "departments": { "type": "array", "items": { "type": "string", "format": "uuid" }, "maxItems": 200, "description": "An Entra user's departments, by id." },
                    "groups": { "type": "array", "items": { "type": "string" }, "maxItems": 200, "description": "An Entra user's groups." },
                    "permissions": { "type": "array", "items": { "type": "string" }, "maxItems": 20, "description": "An Entra user's token scopes; the delegated ones when left out." }
                  },
                  "required": ["kind", "id"],
                  "additionalProperties": false
                },
                "action": {
                  "type": "string", "enum": ["ListModels", "Chat", "Search", "ReadDocument", "McpCall", "ToolCall", "Feedback"],
                  "description": "What to explain; Chat when left out."
                }
              },
              "required": ["clientId", "assistantId", "subject"],
              "additionalProperties": false
            }
            """,
            ExplainAccessAsync),
        HandbookTool(),
        AdminTool.Write("pause_source",
            "Proposes to pause one of the user's sources: its scheduled syncs stop until it is resumed, and a paused source takes no sync. The user sees the proposal on a card with the source, its knowledge base, its schedule and next run, and applies or rejects it there; nothing changes until the user applies it. An upload source has no schedule and cannot be paused. The source's id comes from list_sources or get_overview.",
            SourceIdSchema, PreviewPauseSourceAsync, PauseSourceAsync),
        AdminTool.Write("resume_source",
            "Proposes to resume one of the user's paused sources, so that it syncs on its schedule again. The user sees the proposal on a card with the source, its knowledge base, its schedule and next run, and applies or rejects it there; nothing changes until the user applies it. The source's id comes from list_sources.",
            SourceIdSchema, PreviewResumeSourceAsync, ResumeSourceAsync),
        AdminTool.Write("sync_source",
            "Proposes to sync one of the user's sources now: a run fetches its content again and updates the knowledge base, spending what the page's Sync now button spends. When a run of the source is already running or queued, no second one starts. A paused source takes no sync: propose resume_source first. The user sees the proposal on a card with the source's last run and its state, and applies or rejects it there; nothing starts until the user applies it. The source's id comes from list_sources or get_overview.",
            SourceIdSchema, PreviewSyncSourceAsync, SyncSourceAsync),
        AdminTool.Write("cancel_run",
            "Proposes to cancel one of the user's runs that is still running or waiting for its deletion decision; a run that has ended cannot be cancelled. The user sees the proposal on a card with the run, its phase and progress, and applies or rejects it there; nothing changes until the user applies it. The run's id comes from list_runs, list_sources (`lastRun`) or get_overview.",
            RunIdSchema, PreviewCancelRunAsync, CancelRunAsync),
        AdminTool.Write("save_assistant_draft",
            "Proposes changes to the draft of one of the user's assistants: its instructions (`systemPrompt`), its answer model (`gatewayModel`) or its knowledge bases (`collectionLinks`). It never publishes: the published version keeps answering until the user tests and publishes the draft on the assistant's page. Give only the fields to change; a field left out keeps its value from the draft, or from the published version when there is no draft. `systemPrompt` replaces the whole instructions, so read them with get_assistant first and give the full new text; `collectionLinks` replaces the whole list. The user sees each changed field before and after on a card, with what the platform's rules find in the draft, and applies or rejects it there; nothing changes until the user applies it.",
            DraftSchema, PreviewSaveAssistantDraftAsync, SaveAssistantDraftAsync),
    ];

    [AdminTool(AdminPolicies.Read, "GetOverview")]
    private static async Task<AdminToolResult> GetOverviewAsync(AdminToolCall call, CancellationToken ct)
    {
        var overview = await SetupEndpoints.OverviewAsync(call.Admin, call.Service<OrganisationSync>(), call.Service<GatewayModelSync>(), call.Service<SignInSettings>(),
            call.Service<OpenWebUiSignInSettings>(), call.Service<IConfiguration>(), ct, call.Service<Health.PlatformHealth>());
        var limit = call.Limit;
        var attention = Rows([.. overview.Attention.Select(OverviewAttention.Of)], limit);
        var setup = Rows([.. overview.Setup.Select(OverviewSetup.Of)], limit);
        var live = Rows([.. overview.Live.Select(OverviewLive.Of)], limit);
        var departments = Rows([.. overview.Health.Departments.Select(d => new OverviewDepartmentRuns(d.DepartmentId, d.DepartmentName, AdminRoutes.Organisation, d.Runs))], limit);
        var content = new OverviewContent(overview.HasCollections, overview.NeedsEmbeddingProfile, attention, setup, live,
            new OverviewHealthContent(departments, overview.Health.Queue, overview.Health.OrganisationSync, overview.Health.ModelSync), overview.SecretExpiry,
            overview.DeploymentNotices);

        // The objects the result names: the attention items' own objects (and a source item's knowledge base), the checklists'
        // knowledge bases and the live assistants.
        var shownAttention = overview.Attention.Take(limit).ToList();
        List<Guid> AttentionIds(string type) => [.. shownAttention.Where(a => a.ObjectType == type && a.ObjectId is not null).Select(a => a.ObjectId!.Value)];
        List<Guid> collections =
        [
            .. AttentionIds(AttentionObjects.Collection), .. setup.Items.Select(s => s.Id),
            .. shownAttention.Select(a => a.Details.GetValueOrDefault("collectionId")).Select(id => Guid.TryParse(id, out var g) ? g : (Guid?)null).OfType<Guid>(),
        ];
        var level = await LevelAsync(call.Admin, [], [.. AttentionIds(AttentionObjects.Assistant), .. live.Items.Select(l => l.Id)], collections,
            AttentionIds(AttentionObjects.Source), ct);
        var links = Links([
            .. attention.Items.Select(a => new AdminToolRef(a.Id, a.Name, a.Route)), .. setup.Items.Select(s => new AdminToolRef(s.Id, s.Name, s.Route)),
            .. live.Items.Select(l => new AdminToolRef(l.Id, l.Name, l.Route)),
        ]);
        return new AdminToolResult(call.Content(content), level, links);
    }

    [AdminTool(AdminPolicies.Read, "ListAssistants")]
    private static async Task<AdminToolResult> ListAssistantsAsync(AdminToolCall call, CancellationToken ct)
    {
        var limit = call.Limit;
        var page = call.Number("page") ?? 1;
        var result = await AssistantQueries.ListAsync(call.Admin, new PageQuery { Page = page, PageSize = limit, Q = call.Text("q") }, ct);
        List<AssistantRow> rows = [.. result.Items.Select(AssistantRow.Of)];
        var level = await LevelAsync(call.Admin, rows.Select(r => r.Classification), [], [.. rows.SelectMany(r => r.Collections).Where(c => c.Route is not null).Select(c => c.Id!.Value).Distinct()], [], ct);
        return new AdminToolResult(call.Content(new AssistantListContent(result.Total, page, rows)), level,
            Links(rows.Select(r => new AdminToolRef(r.Id, r.Name, r.Route))));
    }

    // The versions with their instructions and the clients' names are the reads of the draft, version and client-list routes.
    [AdminTool(AdminPolicies.Read, "GetAssistant", "GetAssistantDraft", "GetAssistantVersion", "ListClients")]
    private static async Task<AdminToolResult> GetAssistantAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var assistant = await AssistantQueries.LoadAsync(admin, call.Id("id"), ct, tracked: false);
        var detail = await AssistantQueries.DetailAsync(admin, assistant, ct);
        var versions = await admin.Db.AssistantVersions.AsNoTracking()
            .Where(v => v.Id == assistant.PublishedVersionId || v.Id == assistant.DraftVersionId).OrderByDescending(v => v.Number).ToListAsync(ct);
        var names = await AssistantQueries.CollectionNamesAsync(admin, [.. versions.SelectMany(v => v.CollectionLinks).Select(l => l.CollectionId).Distinct()], ct);
        List<Guid> audience = [.. detail.AudienceClientIds];
        var clients = await admin.Db.Clients.AsNoTracking().Where(c => audience.Contains(c.Id)).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var route = AdminRoutes.Assistant(assistant.Id);
        var content = new AssistantContent(detail.Id, detail.Name, route, detail.Slug, detail.Description, detail.ContactName, detail.ContactEmail, detail.DepartmentId,
            detail.OwnerTeamId, detail.Classification, detail.HistoryMode, detail.RetentionDays, detail.State, detail.PublishedVersion, detail.Draft, detail.GeneralKnowledge,
            detail.UsesTools, detail.GatewayKeyId, detail.Rerankers, detail.MaxAnswerTokens, detail.UpdatedAt, detail.UpdatedBy,
            [.. clients.Select(c => new AdminToolRef(c.Id, c.Name, AdminRoutes.Assistant(assistant.Id, "access")))],
            [.. versions.Select(v => AssistantVersionRow.Of(v, names))]);
        List<Guid> collections = [.. content.Versions.SelectMany(v => v.Collections).Where(c => c.Route is not null).Select(c => c.Id).Distinct()];
        var level = await LevelAsync(admin, [detail.Classification], [], collections, [], ct);
        return new AdminToolResult(call.Content(content), level,
            Links([new AdminToolRef(detail.Id, detail.Name, route), .. content.Versions.SelectMany(v => v.Collections).Select(c => new AdminToolRef(c.Id, c.Name, c.Route))]));
    }

    /// <summary>
    /// What an attention kind is about, for the model (the page's own sentence is in the admin UI's labels): without it a real
    /// model read <c>source_failing</c>'s <c>failed: 3</c> as three failed documents. An unknown kind gets a neutral sentence.
    /// </summary>
    internal static string AttentionMeaning(string kind) => kind switch
    {
        AttentionKinds.DeletionWaiting => "A run waits for a decision on the deletions it proposes (details.proposed documents); decide on the run's page.",
        AttentionKinds.EvaluationWorse => "The knowledge base's retrieval evaluation is details.points points worse than the run before it (recall details.recall, before details.before).",
        AttentionKinds.RecallBelowMedian => "The knowledge base's nightly recall (details.recall) is details.points points below its 28-day median (details.median).",
        AttentionKinds.PersonalDataPublic => "details.documents documents of this public knowledge base are flagged as holding personal data and wait for a review.",
        AttentionKinds.RunDegraded => "The source's latest run (details.runId) finished with remarks; get_run says which.",
        AttentionKinds.SourceFailing => "The source's last details.failed runs in a row all failed (runs, not documents); details.runId is the latest and get_run says why.",
        AttentionKinds.SourceIncomplete => "The website source's last details.runs crawls did not reach the whole site, so nothing is removed until a complete one.",
        AttentionKinds.FeedbackImportFailing => "The feedback import from this client failed details.failed times in a row.",
        AttentionKinds.SyncFailing => "The organisation sync or the model sync from the gateway fails (details.failures times in a row).",
        AttentionKinds.GatewayKey => "The object's gateway key (details.keyName) cannot be used for what the object does (details.reason, details.model).",
        AttentionKinds.PlatformModel => "A platform setting names a model (details.model) that can no longer be served within the platform's residency ceiling.",
        AttentionKinds.TemplateUnsupported => "A pipeline's published template version has a stage version that no running worker supports.",
        AttentionKinds.AssistantTestsWorse => "The assistant's test run has fewer questions answered as expected (details.asExpected of details.questions) than the version before (details.before).",
        AttentionKinds.AnswersBelowMedian => "The assistant's nightly answer quality (details.metric, now details.value) is details.points points below its 28-day median.",
        AttentionKinds.DocumentDownvoted => "A document (details.documentTitle) was cited in details.downvotes downvoted answers in the last details.days days.",
        AttentionKinds.AssistantUnused => "The published assistant has had no message for details.days days (last used details.lastUsed).",
        AttentionKinds.SiteProfileProposal => "A re-learned site profile for the host was not applied by itself (its check failed, the profile in use was edited by hand, or it changes how pages are identified) and waits for a platform admin to approve or reject version details.version under Settings, Site profiles.",
        AttentionKinds.BackupStatusStale or AttentionKinds.BackupStanza or AttentionKinds.BackupWalBehind or AttentionKinds.BackupOld =>
            "The database backups need an operator's attention; the kind says what (the status cannot be read or is stale, the stanza, the WAL archive is behind, the last backup is old).",
        AttentionKinds.PlatformHealth => "details.parts parts of the platform are unhealthy, or silent (no heartbeat for 2 minutes and no newer instance of the same service): details.names; the first is details.state. Platform, Health shows each part's checks.",
        _ => "An item of Home's Needs attention list.",
    };

    /// <summary>
    /// Where an attention item is dealt with in the admin UI, as <c>attentionLink</c> in
    /// <c>src/admin-ui/src/components/overview/attention.ts</c>; null where no page is (a worker update, the backups).
    /// </summary>
    internal static string? AttentionRoute(AttentionItem item)
    {
        var run = item.Details.GetValueOrDefault("runId") is { } runId && Guid.TryParse(runId, out var r) ? r : (Guid?)null;
        var id = item.ObjectId;
        return item.Kind switch
        {
            AttentionKinds.DeletionWaiting or AttentionKinds.RunDegraded or AttentionKinds.SourceFailing => run is { } x ? AdminRoutes.Run(x) : null,
            AttentionKinds.SourceIncomplete => id is { } x ? AdminRoutes.Source(x) : null,
            AttentionKinds.EvaluationWorse or AttentionKinds.RecallBelowMedian => id is { } x ? AdminRoutes.Collection(x, "quality") : null,
            AttentionKinds.PersonalDataPublic => id is { } x ? AdminRoutes.Collection(x, "documents") + "&pii=flagged" : null,
            AttentionKinds.AssistantUnused => id is { } x ? AdminRoutes.Assistant(x) : null,
            AttentionKinds.AssistantTestsWorse or AttentionKinds.AnswersBelowMedian => id is { } x ? AdminRoutes.Assistant(x, "quality") : null,
            AttentionKinds.DocumentDownvoted => id is { } x ? AdminRoutes.Collection(x, "overview") : null,
            AttentionKinds.GatewayKey => id is not { } x ? null : item.ObjectType == AttentionObjects.Assistant ? AdminRoutes.Assistant(x) : AdminRoutes.Collection(x),
            AttentionKinds.FeedbackImportFailing => AdminRoutes.Feedback,
            AttentionKinds.PlatformHealth => AdminRoutes.PlatformHealth,
            AttentionKinds.SyncFailing => item.ObjectName == "models" ? AdminRoutes.PlatformModels : AdminRoutes.Organisation,
            AttentionKinds.PlatformModel => AdminRoutes.PlatformSettings(item.ObjectName switch
            {
                "Settings.Chat.CondenseModel" => "chat",
                "Settings.Retrieval.rerankModel" or "Settings.Retrieval.gatewayRerankModel" => "retrieval",
                _ => "evaluation",
            }),
            _ => null,
        };
    }
}

/// <summary><c>get_overview</c>'s content: Home (admin design §5.5.1) with every list cut.</summary>
public sealed record OverviewContent(
    bool HasCollections, bool NeedsEmbeddingProfile, AdminToolRows<OverviewAttention> Attention, AdminToolRows<OverviewSetup> Setup, AdminToolRows<OverviewLive> Live,
    OverviewHealthContent Health, IReadOnlyList<SecretExpiry> SecretExpiry, IReadOnlyList<DeploymentNotice> DeploymentNotices);

/// <summary>
/// A <i>Needs attention</i> item: its object (<see cref="Id"/>, <see cref="Name"/>, <see cref="Route"/>, <see cref="ObjectType"/>), the
/// item's fields, <see cref="Meaning"/>, what its kind is about in a sentence (the page says it with a label of its own), and
/// <see cref="ObjectRoute"/>, the object's own page where <see cref="Route"/> is another one (a failing source's is its run): a real
/// model that had only the id built the path itself and mistyped the id.
/// </summary>
public sealed record OverviewAttention(Guid? Id, string Name, string? Route, string? ObjectRoute, string Kind, string Meaning, string ObjectType, Guid? DepartmentId,
    DateTimeOffset? Since,
    IReadOnlyDictionary<string, string> Details)
{
    public static OverviewAttention Of(AttentionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var route = AdminToolRegistry.AttentionRoute(item);
        var own = item.ObjectId is not { } id ? null : item.ObjectType switch
        {
            AttentionObjects.Assistant => AdminRoutes.Assistant(id),
            AttentionObjects.Collection => AdminRoutes.Collection(id),
            AttentionObjects.Source => AdminRoutes.Source(id),
            _ => null,
        };
        return new(item.ObjectId, item.ObjectName, route, string.Equals(own, route, StringComparison.Ordinal) ? null : own, item.Kind,
            AdminToolRegistry.AttentionMeaning(item.Kind), item.ObjectType, item.DepartmentId, item.Since, item.Details);
    }
}

/// <summary>A knowledge base's setup checklist that is not done (admin design §5.4).</summary>
public sealed record OverviewSetup(Guid Id, string Name, string Route, int Sources, bool FirstSyncDone, bool SyncRunning, int TestQuestions, bool Evaluated,
    bool Evaluating, bool Published, Guid? AssistantId, bool AssistantPublished, bool Available)
{
    public static OverviewSetup Of(CollectionSetup s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.CollectionId, s.Name, AdminRoutes.Collection(s.CollectionId), s.Sources, s.FirstSyncDone, s.SyncRunning, s.TestQuestions, s.Evaluated, s.Evaluating,
            s.Published, s.AssistantId, s.AssistantPublished, s.Available);
    }
}

/// <summary>A published assistant's last 7 days (Live on Home).</summary>
public sealed record OverviewLive(Guid Id, string Name, string Route, Guid DepartmentId, int PublishedVersion, int Questions, int NotFound, int ThumbsUp, int ThumbsDown,
    decimal CostUsd)
{
    public static OverviewLive Of(LiveAssistant l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return new(l.AssistantId, l.Name, AdminRoutes.Assistant(l.AssistantId), l.DepartmentId, l.PublishedVersion, l.Questions, l.NotFound, l.ThumbsUp, l.ThumbsDown,
            l.CostUsd);
    }
}

/// <summary>Health on Home with the departments' runs cut.</summary>
public sealed record OverviewHealthContent(AdminToolRows<OverviewDepartmentRuns> Departments, QueueHealth Queue, SyncHealth OrganisationSync, SyncHealth ModelSync);

/// <summary>A department's runs of the last 24 hours.</summary>
public sealed record OverviewDepartmentRuns(Guid Id, string Name, string Route, RunCounts Runs);

/// <summary><c>list_assistants</c>'s content: the page's rows and the total.</summary>
public sealed record AssistantListContent(int Total, int Page, IReadOnlyList<AssistantRow> Items);

/// <summary>An assistant's list row (admin design §5.5.4) with its route and its knowledge bases as objects.</summary>
public sealed record AssistantRow(Guid Id, string Name, string Route, string Slug, Guid DepartmentId, string Classification, string State, bool Published, bool HasDraft,
    string? GeneralKnowledge, IReadOnlyList<AdminToolRef> Collections, string? Model, int? PublishedVersion, DateTimeOffset? PublishedAt, int Questions7d)
{
    public static AssistantRow Of(AssistantSummary a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(a.Id, a.Name, AdminRoutes.Assistant(a.Id), a.Slug, a.DepartmentId, a.Classification, a.State, a.Published, a.HasDraft, a.GeneralKnowledge,
            [.. a.Collections.Select(c => new AdminToolRef(c.Id, c.Name, CollectionRoute(c.Id, c.Name)))], a.Model, a.PublishedVersion, a.PublishedAt, a.Questions7d);
    }

    /// <summary>A knowledge base the caller may not see is named by its id (<see cref="AssistantQueries.CollectionNamesAsync"/>) and gets no route.</summary>
    internal static string? CollectionRoute(Guid id, string name) => string.Equals(name, id.ToString(), StringComparison.Ordinal) ? null : AdminRoutes.Collection(id);
}

/// <summary>
/// <c>get_assistant</c>'s content: <c>GET /api/assistants/{id}</c>'s fields without the concurrency token, the clients it is
/// offered in as objects, and its published version and draft with their instructions.
/// </summary>
public sealed record AssistantContent(
    Guid Id, string Name, string Route, string Slug, string? Description, string? ContactName, string? ContactEmail, Guid DepartmentId, Guid? OwnerTeamId,
    string Classification, string HistoryMode, int RetentionDays, string State, int? PublishedVersion, DraftInfo? Draft, string? GeneralKnowledge, bool UsesTools,
    Guid? GatewayKeyId, IReadOnlyList<string> Rerankers, int? MaxAnswerTokens, DateTimeOffset UpdatedAt, string? UpdatedBy, IReadOnlyList<AdminToolRef> Audiences,
    IReadOnlyList<AssistantVersionRow> Versions);

/// <summary>A version (the published one or the draft): its model, its instructions cut at 8,000 characters, and its knowledge bases.</summary>
public sealed record AssistantVersionRow(int Number, string State, string? Model, string Instructions, IReadOnlyList<AssistantVersionLink> Collections,
    int Skills, DateTimeOffset? PublishedAt)
{
    public static AssistantVersionRow Of(AssistantVersion v, IReadOnlyDictionary<Guid, string> names)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(names);
        return new(v.Number, v.State, v.GatewayModel, AdminToolRegistry.Cut(v.SystemPrompt),
            [
                .. v.CollectionLinks.Where(l => names.ContainsKey(l.CollectionId)).Select(l =>
                    new AssistantVersionLink(l.CollectionId, names[l.CollectionId], AssistantRow.CollectionRoute(l.CollectionId, names[l.CollectionId]), l.Tags)),
            ],
            v.Skills.Count, v.PublishedAt);
    }
}

/// <summary>A knowledge base a version links, with the topics the link keeps.</summary>
public sealed record AssistantVersionLink(Guid Id, string Name, string? Route, IReadOnlyList<string> Topics);
