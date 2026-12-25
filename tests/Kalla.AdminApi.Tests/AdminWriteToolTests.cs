extern alias fakegateway;

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Gateway;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Sources;
using Kalla.TestKit;
using FakeGatewayProgram = fakegateway::Program;
using SourceTypes = Kalla.Domain.Entities.SourceTypes;
using Kalla.AdminApi.AdminAssistant;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The first five write tools (admin design §18.12, §18.15 "The tools"): for each, a confirmed action and the same request through
/// the route leave the same rows and the same audit entry apart from <c>Origin</c> and the action's id; a preview saves nothing (the
/// database is compared before and after) and its card holds the fixed texts and the stored values; <c>save_assistant_draft</c>
/// leaves the published version untouched and cannot blank a field it was not given; another department's object is
/// <c>not_found</c> and a route's refusal is the preview's, with no card; a change since the preview is <c>concurrent_change</c>.
/// The policy table is <see cref="AdminToolRegistryTests"/>'. Each test seeds a department of its own; nothing waits for time.
/// </summary>
[Collection(AdminDatabaseGroup8.Name)]
public sealed class AdminWriteToolTests(AdminDatabaseFixture database, AdminWriteToolTests.Host host) : IClassFixture<AdminWriteToolTests.Host>
{
    private const string Model = "fors/chat-eu";
    private const string PublishedModel = "fors/chat-standard";
    private const string Schedule = "0 3 * * *";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The admin API on a FakeGateway whose scripts are set per test, its chat calls recorded.</summary>
    public sealed class Host(AdminDatabaseFixture database) : IAsyncDisposable
    {
        private WebApplicationFactory<FakeGatewayProgram>? _gateway;
        private WebApplicationFactory<Program>? _admin;

        public MemoryConfigurationProvider Scripts { get; } = new(new MemoryConfigurationSource());

        public ConcurrentQueue<RecordedRequest> Calls { get; } = new();

        public ConcurrentBag<Guid> Departments { get; } = [];

        public string? OriginalSettings { get; set; }

        public GatewayModel? OriginalModel { get; set; }

        public bool AddedModel { get; set; }

        public WebApplicationFactory<Program> Admin => _admin ??= Build();

        private WebApplicationFactory<Program> Build()
        {
            _gateway ??= AdminGateway.Create(web => web.ConfigureAppConfiguration(c => c.Add(new FixedSource(Scripts))));
            var gateway = _gateway;
            return database.HeaderFactory().WithWebHostBuilder(web => web.UseSetting("Admin:RequestsPerMinute", "10000"))
                .AdminWith(gateway, [GatewayApi.HttpClientName], services =>
                    services.AddHttpClient(GatewayChatClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(gateway.Server.CreateHandler(), Calls)));
        }

        public async ValueTask DisposeAsync()
        {
            if (_admin is not null)
            {
                await _admin.DisposeAsync();
            }

            if (_gateway is not null)
            {
                await _gateway.DisposeAsync();
            }

            await CleanupAsync();
            GC.SuppressFinalize(this);
        }

        /// <summary>Leaves the collection's database as the class found it: its departments' objects and jobs, the mirror row, the setting.</summary>
        private async Task CleanupAsync()
        {
            await using var db = TestPostgres.Context(database.Connection(null));
            List<Guid> departments = [.. Departments];
            if (departments.Count > 0)
            {
                var collections = db.Collections.Where(c => (c.DepartmentId != null && departments.Contains(c.DepartmentId.Value)));
                var sources = db.Sources.Where(s => collections.Select(c => c.Id).Contains(s.CollectionId));
                await db.Jobs.Where(j => (j.DepartmentId != null && departments.Contains(j.DepartmentId.Value))).ExecuteDeleteAsync();
                await db.Runs.Where(r => sources.Select(s => s.Id).Contains(r.SourceId)).ExecuteDeleteAsync();
                var pipelines = await sources.Select(s => s.PipelineId).Distinct().ToListAsync();
                await sources.ExecuteDeleteAsync();
                await db.Pipelines.Where(p => pipelines.Contains(p.Id) && p.Name.StartsWith("writes-")).ExecuteDeleteAsync();
                await collections.ExecuteDeleteAsync();
                var assistants = db.Assistants.Where(a => departments.Contains(a.DepartmentId));
                await assistants.ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, (Guid?)null).SetProperty(a => a.PublishedVersionId, (Guid?)null));
                await db.AssistantVersions.Where(v => assistants.Select(a => a.Id).Contains(v.AssistantId)).ExecuteDeleteAsync();
                await assistants.ExecuteDeleteAsync();
                await db.Departments.Where(d => departments.Contains(d.Id)).ExecuteDeleteAsync();
            }

            if (AddedModel)
            {
                await db.GatewayModels.Where(m => m.Name == Model).ExecuteDeleteAsync();
            }
            else if (OriginalModel is { } original)
            {
                await db.GatewayModels.Where(m => m.Name == Model).ExecuteUpdateAsync(u => u
                    .SetProperty(m => m.Residencies, original.Residencies).SetProperty(m => m.SupportsTools, original.SupportsTools)
                    .SetProperty(m => m.SupportsToolsSource, original.SupportsToolsSource).SetProperty(m => m.InputPerMillionUsd, original.InputPerMillionUsd)
                    .SetProperty(m => m.CachedInputPerMillionUsd, original.CachedInputPerMillionUsd).SetProperty(m => m.OutputPerMillionUsd, original.OutputPerMillionUsd));
            }

            if (OriginalSettings is { } setting)
            {
                await db.Settings.ExecuteUpdateAsync(u => u.SetProperty(x => x.AdminAssistant, setting));
            }
        }

        private sealed class FixedSource(MemoryConfigurationProvider provider) : IConfigurationSource
        {
            public IConfigurationProvider Build(IConfigurationBuilder builder) => provider;
        }
    }

    private sealed record Event(string Name, JsonElement Data);

    private sealed record TurnResult(HttpStatusCode Status, string Body, IReadOnlyList<Event> Events)
    {
        public string Outcome => Events.Single(e => e.Name == "done").Data.GetProperty("outcome").GetString()!;

        public Guid Conversation => Events.Single(e => e.Name == "done").Data.GetProperty("conversationId").GetGuid();

        public Event? Card => Events.SingleOrDefault(e => e.Name == "confirmation_required");

        public Guid ActionId => Card!.Data.GetProperty("actionId").GetGuid();
    }

    /// <summary>
    /// A department of the test's own (and its user) with one knowledge base: <see cref="Source"/> active on a schedule without runs,
    /// <see cref="Synced"/> active with a finished run (<see cref="Finished"/>), <see cref="Busy"/> with a running run
    /// (<see cref="Running"/>), <see cref="Paused"/> and the upload source <see cref="Upload"/>; <see cref="Drafted"/>, an assistant
    /// with a published version and a draft, and <see cref="Published"/>, one with a published version only. Another department has
    /// a source, a running run and an assistant (<see cref="ForeignSource"/>, <see cref="ForeignRun"/>, <see cref="ForeignAssistant"/>).
    /// </summary>
    private sealed record Seed(string Code, string Subject, string Session, Guid Collection, string CollectionName, Guid Source, Guid Synced, Guid Finished, Guid Busy,
        Guid Running, Guid Paused, Guid Upload, Guid Drafted, Guid Published, Guid ForeignSource, Guid ForeignRun, Guid ForeignAssistant);

    // ---- A confirmed action and the route ----------------------------------------------------------------------------------

    [Fact]
    public async Task Pause_and_resume_confirmed_leave_the_rows_and_the_audit_entry_of_the_route()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);

        // pause_source: confirmed, then resumed and paused again through the route; the two pauses are alike.
        var paused = await ProposeAsync(client, "pause_source", seed.Source, seed);
        AssertCard(paused, "pause_source", ["State", "Knowledge base", "Fetched again", "Next scheduled fetch"]);
        // The values in the page's words: the states, the schedule, the next fetch (none once paused) as the page writes a time.
        var rows = Rows(paused);
        rows[0].ShouldBe(("State", "Active", "Paused"));
        rows[2].ShouldBe(("Fetched again", Schedule, Schedule));
        rows[3].Before.ShouldNotBeNull().ShouldMatch(PageTime);
        rows[3].After.ShouldBe(AdminAssistantToolTexts.NoFetchWhilePaused);
        var byTool = await ApplyAsync(client, paused, AuditEntityTypes.Source, seed.Source);
        var toolRow = await SourceRowAsync(seed.Source);
        await RouteAsync(client, HttpMethod.Post, $"/api/sources/{seed.Source}/resume", new { version = await SourceVersionAsync(client, seed.Source) });
        var routeAudit = await RouteAsync(client, HttpMethod.Post, $"/api/sources/{seed.Source}/pause", new { version = await SourceVersionAsync(client, seed.Source) },
            AuditEntityTypes.Source, seed.Source);
        (await SourceRowAsync(seed.Source)).ShouldBe(toolRow);
        toolRow.State.ShouldBe(SourceStates.Paused);
        AssertSameEntry(byTool, routeAudit, paused.ActionId);

        // resume_source: the same from the paused state.
        var resumed = await ProposeAsync(client, "resume_source", seed.Source, seed);
        AssertCard(resumed, "resume_source", ["State", "Knowledge base", "Fetched again", "Next scheduled fetch"]);
        Rows(resumed)[0].ShouldBe(("State", "Paused", "Active"));
        byTool = await ApplyAsync(client, resumed, AuditEntityTypes.Source, seed.Source);
        toolRow = await SourceRowAsync(seed.Source);
        await RouteAsync(client, HttpMethod.Post, $"/api/sources/{seed.Source}/pause", new { version = await SourceVersionAsync(client, seed.Source) });
        routeAudit = await RouteAsync(client, HttpMethod.Post, $"/api/sources/{seed.Source}/resume", new { version = await SourceVersionAsync(client, seed.Source) },
            AuditEntityTypes.Source, seed.Source);
        (await SourceRowAsync(seed.Source)).ShouldBe(toolRow);
        toolRow.State.ShouldBe(SourceStates.Active);
        AssertSameEntry(byTool, routeAudit, resumed.ActionId);
    }

    [Fact]
    public async Task A_closed_source_stays_closed_through_the_tools_and_no_tool_marks_one_or_changes_a_level()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.Sources.Where(s => s.Id == seed.Source).ExecuteUpdateAsync(u => u.SetProperty(s => s.Closed, true).SetProperty(s => s.Readers, SourceReaders.Everyone)
            .SetProperty(s => s.ClosedAt, DateTimeOffset.UtcNow).SetProperty(s => s.ClosedBy, "admin").SetProperty(s => s.OwnerAgreedBy, "Site owner")
            .SetProperty(s => s.OwnerAgreedOn, new DateOnly(2026, 12, 1)), Ct);
        var before = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct);

        foreach (var tool in new[] { "pause_source", "resume_source" })
        {
            await ApplyAsync(client, await ProposeAsync(client, tool, seed.Source, seed), AuditEntityTypes.Source, seed.Source);
        }

        // Fetched from here as from its page: only while a platform admin's approval is in force.
        var refused = await ChatAsync(client, $"fake-tools:propose sync_source {seed.Source} {seed.Code}");
        (refused.Outcome, refused.Card).ShouldBe((AdminAssistantOutcomes.Answered, null), refused.Body);
        var hosts = SourceHosts.Of(before.Settings).ToArray();
        await db.Sources.Where(s => s.Id == seed.Source).ExecuteUpdateAsync(u => u.SetProperty(s => s.ApprovedAt, DateTimeOffset.UtcNow).SetProperty(s => s.ApprovedBy, "platform")
            .SetProperty(s => s.ApprovedUntil, DateTimeOffset.UtcNow.AddDays(1)).SetProperty(s => s.ApprovedMethod, SourceMethods.ServerAddress).SetProperty(s => s.ApprovedReaders, SourceReaders.Everyone)
            .SetProperty(s => s.ApprovedHosts, hosts).SetProperty(s => s.ReservedHosts, hosts), Ct);
        await ApplyAsync(client, await ProposeAsync(client, "sync_source", seed.Source, seed), AuditEntityTypes.Source, seed.Source);

        var after = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct);
        (after.Closed, after.Readers, after.ClosedAt, after.ClosedBy, after.OwnerAgreedBy, after.OwnerAgreedOn, after.Classification)
            .ShouldBe((true, before.Readers, before.ClosedAt, before.ClosedBy, before.OwnerAgreedBy, before.OwnerAgreedOn, before.Classification));
        // Every write tool mirrors one of these routes: none marks a source, sets a level, shares, or lets MCP in.
        AdminToolRegistry.Tools.Where(t => t.Tier == AdminToolTier.Write).Select(t => t.Name)
            .ShouldBe(["pause_source", "resume_source", "sync_source", "cancel_run", "save_assistant_draft"], ignoreOrder: true);
    }

    [Fact]
    public async Task Sync_and_cancel_confirmed_enqueue_the_job_and_write_the_audit_entry_of_the_route()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);

        // sync_source: the tool's job, removed, then the route's; the jobs and the entries are alike but for the job's id.
        var sync = await ProposeAsync(client, "sync_source", seed.Synced, seed);
        AssertCard(sync, "sync_source", ["Knowledge base", "Last fetch", "State of the last fetch", "Fetch now"]);
        var rows = Rows(sync);
        rows[1].Before.ShouldNotBeNull().ShouldMatch(PageTime);
        (rows[2], rows[3]).ShouldBe((("State of the last fetch", "Done", "Done"), ("Fetch now", (string?)null, "Waiting")));
        var byTool = await ApplyAsync(client, sync, AuditEntityTypes.Source, seed.Synced);
        var toolJob = await TakeJobAsync(JobDedupKeys.Sync(seed.Synced));
        var routeAudit = await RouteAsync(client, HttpMethod.Post, $"/api/sources/{seed.Synced}/sync", null, AuditEntityTypes.Source, seed.Synced);
        var routeJob = await TakeJobAsync(JobDedupKeys.Sync(seed.Synced));
        routeJob.ShouldBe(toolJob);
        toolJob.Class.ShouldBe(JobClasses.Sync);
        AssertSameEntry(byTool, routeAudit, sync.ActionId);

        // cancel_run: the same with the command job; the run stays as it is until the worker cancels it.
        var cancel = await ProposeAsync(client, "cancel_run", seed.Running, seed);
        AssertCard(cancel, "cancel_run", ["State", "Progress", "Documents in the run", "Started"]);
        rows = Rows(cancel);
        (rows[0], rows[1]).ShouldBe((("State", "Running", "Cancelled"), ("Progress", "Fetching and processing pages", "Fetching and processing pages")));
        rows[2].Before.ShouldNotBeNull().ShouldEndWith(" handled");
        rows[3].Before.ShouldNotBeNull().ShouldMatch(PageTime);
        byTool = await ApplyAsync(client, cancel, AuditEntityTypes.Run, seed.Running);
        toolJob = await TakeJobAsync($"cancel:{seed.Running}");
        routeAudit = await RouteAsync(client, HttpMethod.Post, $"/api/runs/{seed.Running}/cancel", null, AuditEntityTypes.Run, seed.Running);
        (await TakeJobAsync($"cancel:{seed.Running}")).ShouldBe(toolJob);
        AssertSameEntry(byTool, routeAudit, cancel.ActionId);
        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.Runs.AsNoTracking().SingleAsync(r => r.Id == seed.Running, Ct)).State.ShouldBe(RunStates.Running);
    }

    [Fact]
    public async Task Save_assistant_draft_confirmed_leaves_the_draft_and_the_audit_entry_of_the_route()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);

        var turn = await ProposeDraftAsync(client, seed, seed.Drafted, new { systemPrompt = $"Svara mycket kort {seed.Code}." });
        AssertCard(turn, "save_assistant_draft", ["Instructions"]);
        var change = turn.Card!.Data.GetProperty("changes")[0];
        (change.GetProperty("before").GetString(), change.GetProperty("after").GetString()).ShouldBe(("Utkast.", $"Svara mycket kort {seed.Code}."));
        // Every V-rule finding of the draft is a warning: this assistant has no description or contact.
        turn.Card!.Data.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ShouldContain(AdminErrorCodes.AssistantContactMissing.Message);
        var byTool = await ApplyAsync(client, turn, AuditEntityTypes.Assistant, seed.Drafted);
        var toolDraft = await DraftRowAsync(seed.Drafted);

        // The same body through the route (the draft as it is now, with its version).
        var draft = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{seed.Drafted}/draft", Ct);
        var body = new
        {
            gatewayModel = draft.GetProperty("gatewayModel").GetString(), systemPrompt = draft.GetProperty("systemPrompt").GetString(), querySteps = draft.GetProperty("querySteps"),
            notFound = draft.GetProperty("notFound"), collectionLinks = draft.GetProperty("collectionLinks"), version = draft.GetProperty("version").GetString(),
        };
        var routeAudit = await RouteAsync(client, HttpMethod.Put, $"/api/assistants/{seed.Drafted}/draft", body, AuditEntityTypes.Assistant, seed.Drafted);
        (await DraftRowAsync(seed.Drafted)).ShouldBe(toolDraft);
        toolDraft.SystemPrompt.ShouldBe($"Svara mycket kort {seed.Code}.");
        AssertSameEntry(byTool, routeAudit, turn.ActionId);
    }

    // ---- save_assistant_draft's own rules ----------------------------------------------------------------------------------

    [Fact]
    public async Task Save_assistant_draft_leaves_the_published_version_untouched_and_cannot_blank_a_field_it_was_not_given()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);
        await using var db = TestPostgres.Context(database.Connection(null));
        var assistant = await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Published, Ct);
        var published = await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == assistant.PublishedVersionId, Ct);

        // Without a draft: only the instructions are given; the new draft takes everything else from the published version.
        var first = await ProposeDraftAsync(client, seed, seed.Published, new { systemPrompt = "Ny instruktion." });
        var change = first.Card!.Data.GetProperty("changes").EnumerateArray().ShouldHaveSingleItem();
        (change.GetProperty("before").GetString(), change.GetProperty("after").GetString()).ShouldBe(("Publicerad.", "Ny instruktion."));
        await ApplyAsync(client, first, AuditEntityTypes.Assistant, seed.Published);

        var after = await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Published, Ct);
        after.PublishedVersionId.ShouldBe(published.Id);
        var still = await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == published.Id, Ct);
        (still.State, still.SystemPrompt, still.GatewayModel, still.QuerySteps, still.NotFound, still.Version)
            .ShouldBe((AssistantVersionStates.Published, published.SystemPrompt, published.GatewayModel, published.QuerySteps, published.NotFound, published.Version));
        var draft = await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == after.DraftVersionId, Ct);
        (draft.State, draft.Number, draft.SystemPrompt, draft.GatewayModel).ShouldBe((AssistantVersionStates.Draft, 2, "Ny instruktion.", PublishedModel));
        JsonNode.DeepEquals(JsonNode.Parse(draft.QuerySteps), JsonNode.Parse(published.QuerySteps)).ShouldBeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(draft.NotFound), JsonNode.Parse(published.NotFound)).ShouldBeTrue();
        Links(draft).ShouldBe(Links(published));

        // With the draft: only the model is given; the instructions and the links stay the draft's.
        var second = await ProposeDraftAsync(client, seed, seed.Published, new { gatewayModel = Model });
        change = second.Card!.Data.GetProperty("changes").EnumerateArray().ShouldHaveSingleItem();
        (change.GetProperty("label").GetString(), change.GetProperty("before").GetString(), change.GetProperty("after").GetString()).ShouldBe(("Model", PublishedModel, Model));
        await ApplyAsync(client, second, AuditEntityTypes.Assistant, seed.Published);
        var saved = await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == draft.Id, Ct);
        (saved.SystemPrompt, saved.GatewayModel).ShouldBe(("Ny instruktion.", Model));
        Links(saved).ShouldBe(Links(published));
        (await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == published.Id, Ct)).Version.ShouldBe(published.Version);
        (await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Published, Ct)).PublishedVersionId.ShouldBe(published.Id);

        // The knowledge bases on a card: one line each, by name, with the topics.
        var links = await ProposeDraftAsync(client, seed, seed.Published, new { collectionLinks = new[] { new { collectionId = seed.Collection, tags = new[] { "bygglov" } } } });
        change = links.Card!.Data.GetProperty("changes").EnumerateArray().ShouldHaveSingleItem();
        (change.GetProperty("label").GetString(), change.GetProperty("before").GetString(), change.GetProperty("after").GetString())
            .ShouldBe(("Knowledge bases", seed.CollectionName, $"{seed.CollectionName} (topics: bygglov)"));
    }

    // ---- The preview -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_preview_saves_nothing_and_says_what_the_card_shows_from_stored_values()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        var user = User(seed);
        var before = await SnapshotAsync(seed);

        var pause = await PreviewAsync(user, "pause_source", new { id = seed.Source });
        var resume = await PreviewAsync(user, "resume_source", new { id = seed.Paused });
        var sync = await PreviewAsync(user, "sync_source", new { id = seed.Synced });
        var busy = await PreviewAsync(user, "sync_source", new { id = seed.Busy });
        var cancel = await PreviewAsync(user, "cancel_run", new { id = seed.Running });
        var drafted = await PreviewAsync(user, "save_assistant_draft", new { id = seed.Drafted, systemPrompt = "Nytt." });
        var published = await PreviewAsync(user, "save_assistant_draft", new { id = seed.Published, gatewayModel = Model });

        (await SnapshotAsync(seed)).ShouldBe(before);

        await using var db = TestPostgres.Context(database.Connection(null));
        var source = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct);
        (pause.Target.Type, pause.Target.Id, pause.Target.Name, pause.Target.Route).ShouldBe((AuditEntityTypes.Source, seed.Source, source.Name, $"/sources/{seed.Source:D}"));
        pause.ExpectedVersion.ShouldBe(source.Version.ToString(CultureInfo.InvariantCulture));
        pause.Changes.Select(c => (c.Field, c.Before)).Take(3)
            .ShouldBe([(AdminWriteFields.State, SourceStates.Active), (AdminWriteFields.Collection, seed.CollectionName), (AdminWriteFields.Schedule, Schedule)]);
        pause.Changes.Select(c => c.After).Take(3).ShouldBe([SourceStates.Paused, seed.CollectionName, Schedule]);
        var next = pause.Changes[3];
        (next.Field, next.Before is not null, next.After).ShouldBe((AdminWriteFields.NextRun, true, AdminAssistantToolTexts.NoFetchWhilePaused));
        pause.Warnings.ShouldBeEmpty();
        pause.Level.ShouldBe(Classification.Internal);

        resume.Changes[0].ShouldBe(new AdminToolChange(AdminWriteFields.State, SourceStates.Paused, SourceStates.Active));
        resume.Changes[3].Before.ShouldBe(AdminAssistantToolTexts.NoFetchWhilePaused);
        resume.Changes[3].After.ShouldNotBeNull().ShouldMatch(PageTime);
        // The paused source has no schedule of its own: the platform default, marked as the page marks it.
        resume.Changes[2].Before.ShouldNotBeNull().ShouldEndWith(" (the platform default)");

        var finished = await db.Runs.AsNoTracking().SingleAsync(r => r.Id == seed.Finished, Ct);
        sync.Changes.ShouldBe(
        [
            new(AdminWriteFields.Collection, seed.CollectionName, seed.CollectionName),
            new(AdminWriteFields.LastRun, Time(finished.StartedAt), Time(finished.StartedAt)),
            new(AdminWriteFields.LastRunState, RunStates.Succeeded, RunStates.Succeeded),
            new(AdminWriteFields.NewRun, null, JobStates.Queued),
        ]);
        sync.Warnings.ShouldBeEmpty();
        busy.Changes[3].ShouldBe(new AdminToolChange(AdminWriteFields.NewRun, RunStates.Running, RunStates.Running));
        busy.Warnings.ShouldBe([AdminWriteWarnings.SyncAlreadyRunning]);

        var running = await db.Runs.AsNoTracking().SingleAsync(r => r.Id == seed.Running, Ct);
        (cancel.Target.Type, cancel.Target.Id, cancel.Target.Route, cancel.ExpectedVersion).ShouldBe((AuditEntityTypes.Run, seed.Running, $"/runs/{seed.Running:D}", RunStates.Running));
        cancel.Changes.Select(c => c.Field).ShouldBe([AdminWriteFields.State, AdminWriteFields.Phase, AdminWriteFields.Progress, AdminWriteFields.Started]);
        cancel.Changes[0].ShouldBe(new AdminToolChange(AdminWriteFields.State, RunStates.Running, RunStates.Cancelled));
        cancel.Changes[1].ShouldBe(new AdminToolChange(AdminWriteFields.Phase, "fetch", "fetch"));
        cancel.Changes[3].ShouldBe(new AdminToolChange(AdminWriteFields.Started, Time(running.StartedAt), Time(running.StartedAt)));

        var draftRow = await DraftRowAsync(seed.Drafted);
        drafted.Changes.ShouldBe([new AdminToolChange(AdminWriteFields.Instructions, "Utkast.", "Nytt.")]);
        drafted.ExpectedVersion.ShouldBe(DraftProposal.DraftPrefix + draftRow.Version.ToString(CultureInfo.InvariantCulture));
        drafted.Warnings.ShouldContain(AdminErrorCodes.AssistantContactMissing.Code);
        var assistant = await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Published, Ct);
        published.Changes.ShouldBe([new AdminToolChange(AdminWriteFields.Model, PublishedModel, Model)]);
        published.ExpectedVersion.ShouldBe(DraftProposal.AssistantPrefix + assistant.Version.ToString(CultureInfo.InvariantCulture));
        assistant.DraftVersionId.ShouldBeNull();
    }

    [Fact]
    public void Every_state_and_phase_a_card_can_show_has_the_admin_UIs_word_and_an_unknown_code_is_shown_as_it_is()
    {
        foreach (var state in SourceStates.All)
        {
            AdminAssistantToolTexts.Value(AdminWriteFields.State, state).ShouldNotBe(state, state);
        }

        foreach (var state in RunStates.All)
        {
            AdminAssistantToolTexts.Value(AdminWriteFields.State, state).ShouldNotBe(state, state);
            AdminAssistantToolTexts.Value(AdminWriteFields.LastRunState, state).ShouldNotBe(state, state);
        }

        // The Fetch now row holds a running run's state or a queued sync job's; a job is no other state while it holds the dedup key.
        AdminAssistantToolTexts.Value(AdminWriteFields.NewRun, RunStates.Running).ShouldBe("Running");
        AdminAssistantToolTexts.Value(AdminWriteFields.NewRun, JobStates.Queued).ShouldBe("Waiting");
        // A running run's phases; done is not shown (the phase row holds a running run's only until it ends) and has no word.
        foreach (var phase in RunPhases.All.Where(p => p != RunPhases.Done))
        {
            AdminAssistantToolTexts.Value(AdminWriteFields.Phase, phase).ShouldNotBe(phase, phase);
        }

        (AdminAssistantToolTexts.Value(AdminWriteFields.State, SourceStates.Paused), AdminAssistantToolTexts.Value(AdminWriteFields.State, RunStates.Degraded),
                AdminAssistantToolTexts.Value(AdminWriteFields.Phase, RunPhases.Reconcile))
            .ShouldBe(("Paused", "Done with remarks", "Finishing up"));
        (AdminAssistantToolTexts.Value(AdminWriteFields.State, "new-state"), AdminAssistantToolTexts.Value(AdminWriteFields.Instructions, "active"),
                AdminAssistantToolTexts.Value(AdminWriteFields.State, null))
            .ShouldBe(("new-state", "active", (string?)null));
        AdminToolRegistry.CardTime(new DateTimeOffset(2026, 12, 5, 0, 10, 0, TimeSpan.Zero)).ShouldBe("5 Dec 2026, 01:10");
    }

    // ---- Refusals ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_departments_object_is_not_found_and_gives_no_card()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);
        foreach (var (tool, id) in new[]
                 {
                     ("pause_source", seed.ForeignSource), ("resume_source", seed.ForeignSource), ("sync_source", seed.ForeignSource), ("cancel_run", seed.ForeignRun),
                     ("save_assistant_draft", seed.ForeignAssistant),
                 })
        {
            await RefusedAsync(client, seed, tool, id, AdminToolErrors.NotFound);
        }
    }

    [Fact]
    public async Task A_routes_refusal_is_the_previews_and_gives_no_card()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);

        await RefusedAsync(client, seed, "pause_source", seed.Upload, AdminErrorCodes.SourceNotPausable.Code);
        await RefusedAsync(client, seed, "sync_source", seed.Paused, AdminErrorCodes.SourcePaused.Code);
        await RefusedAsync(client, seed, "cancel_run", seed.Finished, AdminErrorCodes.RunNotActive.Code);
        // A draft save that changes nothing (FakeGateway's propose mode gives the id only) is no proposal.
        await RefusedAsync(client, seed, "save_assistant_draft", seed.Drafted, AdminToolErrors.InvalidArguments);

        // The routes answer the same.
        (await ProblemCode(await client.PostAsJsonAsync($"/api/sources/{seed.Upload}/pause", new { version = await SourceVersionAsync(client, seed.Upload) }, Ct)))
            .ShouldBe(AdminErrorCodes.SourceNotPausable.Code);
        (await ProblemCode(await client.PostAsync($"/api/sources/{seed.Paused}/sync", null, Ct))).ShouldBe(AdminErrorCodes.SourcePaused.Code);
        (await ProblemCode(await client.PostAsync($"/api/runs/{seed.Finished}/cancel", null, Ct))).ShouldBe(AdminErrorCodes.RunNotActive.Code);
    }

    [Fact]
    public async Task A_change_since_the_preview_is_concurrent_change_and_nothing_is_written()
    {
        await PrepareAsync();
        var seed = await SeedAsync();
        using var client = await UserAsync(seed);
        await using var db = TestPostgres.Context(database.Connection(null));

        var pause = await ProposeAsync(client, "pause_source", seed.Source, seed);
        var sync = await ProposeAsync(client, "sync_source", seed.Synced, seed);
        var cancel = await ProposeAsync(client, "cancel_run", seed.Running, seed);
        var drafted = await ProposeDraftAsync(client, seed, seed.Drafted, new { systemPrompt = "Ändrad." });
        var published = await ProposeDraftAsync(client, seed, seed.Published, new { systemPrompt = "Ändrad." });

        // Someone else changes each object (a save bumps its version; the run moves to its deletion decision).
        var now = DateTimeOffset.UtcNow;
        await db.Sources.Where(s => s.Id == seed.Source || s.Id == seed.Synced).ExecuteUpdateAsync(u => u.SetProperty(s => s.UpdatedAt, now), Ct);
        await db.Runs.Where(r => r.Id == seed.Running).ExecuteUpdateAsync(u => u.SetProperty(r => r.State, RunStates.AwaitingDeletionConfirmation), Ct);
        var draftId = (await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Drafted, Ct)).DraftVersionId;
        await db.AssistantVersions.Where(v => v.Id == draftId).ExecuteUpdateAsync(u => u.SetProperty(v => v.UpdatedAt, now), Ct);
        await db.Assistants.Where(a => a.Id == seed.Published).ExecuteUpdateAsync(u => u.SetProperty(a => a.UpdatedAt, now), Ct);
        var audits = await db.AuditLog.CountAsync(Ct);

        foreach (var turn in new[] { pause, sync, cancel, drafted, published })
        {
            using var response = await ConfirmAsync(client, turn.ActionId);
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict, turn.Card!.Data.GetProperty("tool").GetString());
            (await ProblemCode(response)).ShouldBe(AdminErrorCodes.ConcurrentChange.Code);
        }

        (await db.AuditLog.CountAsync(Ct)).ShouldBe(audits);
        (await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct)).State.ShouldBe(SourceStates.Active);
        (await db.Jobs.CountAsync(j => j.DedupKey == JobDedupKeys.Sync(seed.Synced) || j.DedupKey == $"cancel:{seed.Running}", Ct)).ShouldBe(0);
        (await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == draftId, Ct)).SystemPrompt.ShouldBe("Utkast.");
        (await db.Assistants.AsNoTracking().SingleAsync(a => a.Id == seed.Published, Ct)).DraftVersionId.ShouldBeNull();
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------------------

    private static string Code() => "x" + Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);

    private static string Links(AssistantVersion version) => string.Join(";", version.CollectionLinks.Select(l => $"{l.CollectionId}:{string.Join(",", l.Tags)}"));

    /// <summary>A time as the admin pages write it (<c>formatDateTime</c>): <c>5 Dec 2026, 01:10</c>.</summary>
    private const string PageTime = @"^\d{1,2} (Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) \d{4}, \d{2}:\d{2}$";

    private static string? Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, StockholmTime.Zone).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A card's rows as shown: label, before, after.</summary>
    private static List<(string Label, string? Before, string? After)> Rows(TurnResult turn) =>
        [.. turn.Card!.Data.GetProperty("changes").EnumerateArray().Select(c => (c.GetProperty("label").GetString()!, c.GetProperty("before").GetString(), c.GetProperty("after").GetString()))];

    /// <summary>A proposal of <paramref name="tool"/> for <paramref name="id"/> by FakeGateway's propose mode; the turn ends with a card.</summary>
    private async Task<TurnResult> ProposeAsync(HttpClient client, string tool, Guid id, Seed seed)
    {
        var turn = await ChatAsync(client, $"fake-tools:propose {tool} {id} {seed.Code}");
        turn.Status.ShouldBe(HttpStatusCode.OK, turn.Body);
        turn.Outcome.ShouldBe(AdminAssistantOutcomes.Proposed, turn.Body);
        return turn;
    }

    /// <summary>A proposal of <c>save_assistant_draft</c> for <paramref name="id"/> with the fields of <paramref name="fields"/>, by a script.</summary>
    private async Task<TurnResult> ProposeDraftAsync(HttpClient client, Seed seed, Guid id, object fields)
    {
        var arguments = JsonSerializer.SerializeToNode(fields)!.AsObject();
        arguments["id"] = id.ToString();
        var name = "d-" + Code();
        host.Scripts.Set($"FakeGateway:ChatScripts:{name}", new JsonArray(new JsonArray(new JsonObject { ["name"] = "save_assistant_draft", ["arguments"] = arguments }), "Proposed.").ToJsonString());
        var turn = await ChatAsync(client, $"fake-tools:{name} {seed.Code}");
        turn.Status.ShouldBe(HttpStatusCode.OK, turn.Body);
        turn.Outcome.ShouldBe(AdminAssistantOutcomes.Proposed, turn.Body);
        return turn;
    }

    /// <summary>The card's fixed texts: the tool's title and these labels, in order.</summary>
    private static void AssertCard(TurnResult turn, string tool, string[] labels)
    {
        var card = turn.Card.ShouldNotBeNull().Data;
        (card.GetProperty("tool").GetString(), card.GetProperty("title").GetString()).ShouldBe((tool, AdminAssistantToolTexts.Title(tool)));
        card.GetProperty("title").GetString().ShouldNotBe(AdminAssistantToolTexts.Title("unknown"));
        card.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("label").GetString()).ShouldBe(labels);
    }

    /// <summary>Applies <paramref name="turn"/>'s action and returns the audit entry it wrote on the object.</summary>
    private async Task<AuditLogEntry> ApplyAsync(HttpClient client, TurnResult turn, string type, Guid id)
    {
        var count = await AuditCountAsync(type, id);
        using var applied = await ConfirmAsync(client, turn.ActionId);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(Ct));
        var body = await applied.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("summary").GetString().ShouldBe(AdminAssistantToolTexts.Applied(turn.Card!.Data.GetProperty("tool").GetString()!));
        body.GetProperty("summary").GetString().ShouldNotBe(AdminAssistantToolTexts.Applied("unknown"));
        return await LatestAuditAsync(type, id, count);
    }

    /// <summary>The same request through the route; with <paramref name="type"/>, the audit entry it wrote on the object.</summary>
    private async Task<AuditLogEntry> RouteAsync(HttpClient client, HttpMethod method, string path, object? body, string? type = null, Guid id = default)
    {
        var count = type is null ? 0 : await AuditCountAsync(type, id);
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request, Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return type is null ? null! : await LatestAuditAsync(type, id, count);
    }

    private async Task<int> AuditCountAsync(string type, Guid id)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.AuditLog.CountAsync(a => a.EntityType == type && a.EntityId == id.ToString(), Ct);
    }

    private async Task<AuditLogEntry> LatestAuditAsync(string type, Guid id, int before)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var entries = await db.AuditLog.AsNoTracking().Where(a => a.EntityType == type && a.EntityId == id.ToString()).OrderBy(a => a.Id).ToListAsync(Ct);
        entries.Count.ShouldBe(before + 1);
        return entries[^1];
    }

    /// <summary>
    /// Two entries alike apart from <c>Origin</c> (the tool's <c>admin-assistant</c>, the page's none), the action's id in the tool's
    /// <c>Details</c>, and a job's id; the request's own facts (its id, time, config version) are not compared.
    /// </summary>
    private static void AssertSameEntry(AuditLogEntry tool, AuditLogEntry route, Guid actionId)
    {
        (tool.Origin, route.Origin).ShouldBe((AuditOrigins.AdminAssistant, (string?)null));
        (tool.Actor, tool.ActorName, tool.ActorRoles, tool.ActorDepartments, tool.SessionId, tool.Action, tool.EntityType, tool.EntityId, tool.DepartmentId,
                tool.Classification, tool.Service, tool.Reason)
            .ShouldBe((route.Actor, route.ActorName, route.ActorRoles, route.ActorDepartments, route.SessionId, route.Action, route.EntityType, route.EntityId,
                route.DepartmentId, route.Classification, route.Service, route.Reason));
        var details = JsonNode.Parse(tool.Details!)!.AsObject();
        details["actionId"]!.GetValue<Guid>().ShouldBe(actionId);
        details.Remove("actionId");
        var page = JsonNode.Parse(route.Details!)!.AsObject();
        page.ContainsKey("actionId").ShouldBeFalse();
        foreach (var side in new[] { details, page })
        {
            if (side["after"] is JsonObject after)
            {
                if (after.ContainsKey("jobId"))
                {
                    after["jobId"] = "job";
                }

                // A jsonb column's text in a snapshot is as the request wrote it (the route's body is re-serialized by the client), so it is
                // compared as JSON: the stored values are the same.
                foreach (var name in after.Where(m => m.Value is JsonValue v && v.TryGetValue<string>(out var text) && text.StartsWith('{')).Select(m => m.Key).ToList())
                {
                    after[name] = JsonNode.Parse(after[name]!.GetValue<string>())!.ToJsonString();
                }
            }
        }

        JsonNode.DeepEquals(details, page).ShouldBeTrue($"{details.ToJsonString()} vs {page.ToJsonString()}");
    }

    private async Task<SourceRow> SourceRowAsync(Guid id)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        return await db.Sources.AsNoTracking().Where(s => s.Id == id).Select(s => new SourceRow(s.State, s.Name, s.Schedule, s.Settings, s.UpdatedBy)).SingleAsync(Ct);
    }

    private sealed record SourceRow(string State, string Name, string? Schedule, string Settings, string? UpdatedBy);

    private async Task<DraftRow> DraftRowAsync(Guid assistantId)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var draftId = await db.Assistants.AsNoTracking().Where(a => a.Id == assistantId).Select(a => a.DraftVersionId).SingleAsync(Ct);
        var v = await db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == draftId, Ct);
        return new DraftRow(v.Id, v.Number, v.State, v.GatewayModel, v.SystemPrompt, v.QuerySteps, v.NotFound, string.Join(",", v.CollectionLinks.Select(l => l.CollectionId)),
            v.UpdatedBy, v.Version);
    }

    /// <summary>A draft's row; <see cref="Version"/> is left out of equality, since each save moves it.</summary>
    private sealed record DraftRow(Guid Id, int Number, string State, string? GatewayModel, string SystemPrompt, string QuerySteps, string NotFound, string Links, string? UpdatedBy,
        uint Version)
    {
        public bool Equals(DraftRow? other) => other is not null && (Id, Number, State, GatewayModel, SystemPrompt, QuerySteps, NotFound, Links, UpdatedBy) ==
            (other.Id, other.Number, other.State, other.GatewayModel, other.SystemPrompt, other.QuerySteps, other.NotFound, other.Links, other.UpdatedBy);

        public override int GetHashCode() => HashCode.Combine(Id, Number, SystemPrompt);
    }

    /// <summary>The job with <paramref name="dedup"/>, removed so that the next request enqueues its own; its id is left out.</summary>
    private async Task<JobRow> TakeJobAsync(string dedup)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == dedup, Ct);
        await db.Jobs.Where(j => j.Id == job.Id).ExecuteDeleteAsync(Ct);
        return new JobRow(job.Class, job.Priority, job.DepartmentId, job.TeamId, job.Classification, job.DedupKey, JsonNode.Parse(job.Payload)!.ToJsonString(), job.State,
            job.RunId);
    }

    private sealed record JobRow(string Class, short Priority, Guid? DepartmentId, Guid? TeamId, string Classification, string? DedupKey, string Payload, string State, Guid? RunId);

    private async Task<string> SourceVersionAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/sources/{id}", Ct)).GetProperty("version").GetString()!;

    /// <summary>A refused proposal: the tool result is the code, no card is shown and no action is stored.</summary>
    private async Task RefusedAsync(HttpClient client, Seed seed, string tool, Guid id, string code)
    {
        var marker = $"{seed.Code}-{tool}-{code}";
        var turn = await ChatAsync(client, $"fake-tools:propose {tool} {id} {marker}");
        turn.Status.ShouldBe(HttpStatusCode.OK, turn.Body);
        turn.Card.ShouldBeNull(tool);
        turn.Outcome.ShouldBe(AdminAssistantOutcomes.Answered, tool);
        var calls = host.Calls.Where(c => c.Body.Contains(marker, StringComparison.Ordinal)).ToList();
        var result = JsonDocument.Parse(calls[1].Body).RootElement.GetProperty("messages").EnumerateArray()
            .Where(m => m.GetProperty("role").GetString() == "tool").Select(m => m.GetProperty("content").GetString()!).ShouldHaveSingleItem();
        result.Contains($"\"error\":\"{code}\"", StringComparison.Ordinal).ShouldBeTrue($"{tool}: {result}");
        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.PendingAdminActions.CountAsync(a => a.ConversationId == turn.Conversation, Ct)).ShouldBe(0, tool);
    }

    /// <summary>What a preview could change: the config version, the audit log, the jobs, and the department's sources, runs, assistants and versions.</summary>
    private async Task<string> SnapshotAsync(Seed seed)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = await db.Departments.AsNoTracking().Where(d => d.CostCenterCode == seed.Code).Select(d => d.Id).SingleAsync(Ct);
        // Only this test's own department and subject: the shard's classes share the database, and another class's write
        // (or a sync of the host) moves the config version and the totals while this one runs.
        var audits = await db.AuditLog.CountAsync(a => a.DepartmentId == department, Ct);
        var jobs = await db.Jobs.CountAsync(j => j.DepartmentId == department, Ct);
        var actions = await db.PendingAdminActions.CountAsync(a => a.Actor == seed.Subject, Ct);
        var sources = await db.Sources.AsNoTracking().Where(s => s.CollectionId == seed.Collection).OrderBy(s => s.Id).Select(s => $"{s.Id}:{s.State}:{s.Version}").ToListAsync(Ct);
        var runs = await db.Runs.AsNoTracking().Where(r => db.Sources.Any(s => s.Id == r.SourceId && s.CollectionId == seed.Collection)).OrderBy(r => r.Id)
            .Select(r => $"{r.Id}:{r.State}").ToListAsync(Ct);
        var assistants = await db.Assistants.AsNoTracking().Where(a => a.DepartmentId == department).OrderBy(a => a.Id)
            .Select(a => $"{a.Id}:{a.Version}:{a.DraftVersionId}:{a.PublishedVersionId}").ToListAsync(Ct);
        var versions = await db.AssistantVersions.AsNoTracking().Where(v => db.Assistants.Any(a => a.Id == v.AssistantId && a.DepartmentId == department)).OrderBy(v => v.Id)
            .Select(v => $"{v.Id}:{v.Version}").ToListAsync(Ct);
        return string.Join("|", [audits.ToString(CultureInfo.InvariantCulture), jobs.ToString(CultureInfo.InvariantCulture),
            actions.ToString(CultureInfo.InvariantCulture), .. sources, .. runs, .. assistants, .. versions]);
    }

    /// <summary>A write tool's preview run as a turn runs it, in a request scope of the host, for <paramref name="user"/>.</summary>
    private async Task<AdminToolPreview> PreviewAsync(ClaimsPrincipal user, string tool, object arguments)
    {
        await using var scope = host.Admin.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider };
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<AdminToolRegistry>().PreviewAsync(http, tool, JsonSerializer.SerializeToElement(arguments), Ct);
            outcome.Refusal.ShouldBeNull(tool);
            return outcome.Proposal.ShouldNotBeNull().Preview;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    /// <summary>The seed's user as the OIDC mapping makes one: a department admin of the seed's department.</summary>
    private static ClaimsPrincipal User(Seed seed) => new(new ClaimsIdentity(
        [new("sub", seed.Subject), new("oid", seed.Subject), new("name", "Write user"), new("roles", RagRoles.DepartmentAdmin), new("departmentCodes", seed.Code)],
        "Test", "name", "roles"));

    private async Task<HttpClient> UserAsync(Seed seed)
    {
        var client = host.Admin.CreateHttpsClient();
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.RoleHeader, RagRoles.DepartmentAdmin);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.DepartmentHeader, seed.Code);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.SubjectHeader, seed.Subject);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.SessionHeader, seed.Session);
        return await client.WithXsrfTokenAsync();
    }

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient client, Guid action) =>
        client.PostAsJsonAsync($"/api/admin-assistant/actions/{action}", new { decision = "apply" }, Ct);

    private static async Task<TurnResult> ChatAsync(HttpClient client, string question)
    {
        using var response = await client.PostAsJsonAsync("/api/admin-assistant/chat", new { messages = new[] { new { role = "user", content = question } } }, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return new TurnResult(response.StatusCode, text, []);
        }

        List<Event> events = [];
        foreach (var block in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            events.Add(new Event(lines[0]["event: ".Length..], JsonDocument.Parse(lines[1]["data: ".Length..]).RootElement.Clone()));
        }

        return new TurnResult(response.StatusCode, text, events);
    }

    private static async Task<string?> ProblemCode(HttpResponseMessage response)
    {
        using (response)
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            return json.TryGetProperty("code", out var code) ? code.GetString()
                : json.TryGetProperty("errorCodes", out var fields) ? fields.EnumerateObject().First().Value[0].GetProperty("code").GetString() : null;
        }
    }

    /// <summary>
    /// <c>Settings.AdminAssistant</c> on at <c>Eu</c> with the test model and writes on, and the model's mirror row with tool support and
    /// a price; the published versions' model as a chat row.
    /// </summary>
    private async Task PrepareAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var row = await db.GatewayModels.SingleOrDefaultAsync(m => m.Name == Model, Ct);
        if (row is null)
        {
            row = new GatewayModel { Name = Model, Source = GatewayModelSources.Catalog };
            db.GatewayModels.Add(row);
            host.AddedModel = true;
        }
        else if (!host.AddedModel)
        {
            host.OriginalModel ??= new GatewayModel
            {
                Name = Model, Residencies = row.Residencies, SupportsTools = row.SupportsTools, SupportsToolsSource = row.SupportsToolsSource,
                InputPerMillionUsd = row.InputPerMillionUsd, CachedInputPerMillionUsd = row.CachedInputPerMillionUsd, OutputPerMillionUsd = row.OutputPerMillionUsd,
            };
        }

        (row.Residencies, row.SupportsTools, row.SupportsToolsSource) = (["Eu"], true, GatewayModelSources.Catalog);
        (row.InputPerMillionUsd, row.CachedInputPerMillionUsd, row.OutputPerMillionUsd) = (0.15m, 0.15m, 0.60m);
        var settings = await db.Settings.SingleOrDefaultAsync(Ct);
        if (settings is null)
        {
            settings = new PlatformSettings { UpdatedAt = DateTimeOffset.UtcNow };
            db.Settings.Add(settings);
        }

        host.OriginalSettings ??= settings.AdminAssistant;
        settings.AdminAssistant = JsonSerializer.Serialize(new
        {
            model = Model, ceiling = "Eu", limits = new { maxToolCalls = 8, maxSeconds = 60, maxCostUsd = 0.05m }, writes = "on",
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<Seed> SeedAsync()
    {
        var code = Code();
        await using var db = TestPostgres.Context(database.Connection(null));
        var now = DateTimeOffset.UtcNow;
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Skrivavdelning " + code, CostCenterCode = code, SyncedAt = now };
        var elsewhere = new Department { Id = Guid.CreateVersion7(), Name = "Annan " + code, CostCenterCode = "O" + code, SyncedAt = now };
        db.Departments.AddRange(department, elsewhere);
        await db.SaveChangesAsync(Ct);
        host.Departments.Add(department.Id);
        host.Departments.Add(elsewhere.Id);

        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "writes-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = now,
            };
            db.EmbeddingProfiles.Add(created);
            profile = created.Id;
        }

        Collection Kb(Department owner, string name) => new()
        {
            Slug = "skriv-" + Guid.NewGuid().ToString("N")[..10], Name = name, DepartmentId = owner.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, UpdatedAt = now,
        };
        var collection = Kb(department, "Kunskapsbas " + code);
        var foreignCollection = Kb(elsewhere, "Annans kunskapsbas " + code);
        var pipeline = new Pipeline { Name = "writes-" + code, TemplateId = "url-list", UpdatedAt = now };
        Source Src(Collection kb, string name, string type = SourceTypes.UrlList, string state = SourceStates.Active) => new()
        {
            CollectionId = kb.Id, Type = type, Name = name, Classification = Classification.Internal, PipelineId = pipeline.Id, State = state,
            Schedule = type == SourceTypes.Upload || state == SourceStates.Paused ? null : Schedule, UpdatedAt = now,
        };
        var source = Src(collection, "Sidor " + code);
        var synced = Src(collection, "Synkad " + code);
        var busy = Src(collection, "Pågår " + code);
        var paused = Src(collection, "Pausad " + code, state: SourceStates.Paused);
        var upload = Src(collection, "Uppladdat " + code, SourceTypes.Upload);
        var foreignSource = Src(foreignCollection, "Annans " + code);
        Run RunOf(Source s, string state, DateTimeOffset started) => new()
        {
            SourceId = s.Id, Classification = Classification.Internal, Kind = "sync", Trigger = "manual", State = state, StartedAt = started,
            Phase = state == RunStates.Running ? "fetch" : null, FinishedAt = state == RunStates.Running ? null : started.AddMinutes(5),
        };
        var finished = RunOf(synced, RunStates.Succeeded, now.AddHours(-2));
        var running = RunOf(busy, RunStates.Running, now.AddMinutes(-10));
        var foreignRun = RunOf(foreignSource, RunStates.Running, now.AddMinutes(-10));
        Assistant AssistantOf(Department owner, string name) => new()
        {
            Slug = "skriv-" + Guid.NewGuid().ToString("N")[..10], Name = name, DepartmentId = owner.Id, Classification = Classification.Internal, UpdatedAt = now,
        };
        var drafted = AssistantOf(department, "Med utkast " + code);
        var published = AssistantOf(department, "Publicerad " + code);
        var foreign = AssistantOf(elsewhere, "Annans assistent " + code);
        db.AddRange(collection, foreignCollection, pipeline, source, synced, busy, paused, upload, foreignSource, finished, running, foreignRun, drafted, published, foreign);
        await db.SaveChangesAsync(Ct);

        AssistantVersion Version(Assistant a, int number, string state, string prompt) => new()
        {
            AssistantId = a.Id, Number = number, State = state, GatewayModel = PublishedModel, SystemPrompt = prompt, QuerySteps = """{"retrieval": {"topK": 5}}""",
            NotFound = """{"sv": "Det vet jag inte."}""", CollectionLinks = [CollectionLink.Whole(collection.Id)], CreatedAt = now, UpdatedAt = now,
            PublishedAt = state == AssistantVersionStates.Published ? now : null, PublishedBy = state == AssistantVersionStates.Published ? "seed" : null,
        };
        var draftedPublished = Version(drafted, 1, AssistantVersionStates.Published, "Publicerad.");
        var draft = Version(drafted, 2, AssistantVersionStates.Draft, "Utkast.");
        var onlyPublished = Version(published, 1, AssistantVersionStates.Published, "Publicerad.");
        var foreignDraft = Version(foreign, 1, AssistantVersionStates.Draft, "Annans.");
        db.AssistantVersions.AddRange(draftedPublished, draft, onlyPublished, foreignDraft);
        await db.SaveChangesAsync(Ct);
        (drafted.PublishedVersionId, drafted.DraftVersionId) = (draftedPublished.Id, draft.Id);
        published.PublishedVersionId = onlyPublished.Id;
        foreign.DraftVersionId = foreignDraft.Id;
        await db.SaveChangesAsync(Ct);

        return new Seed(code, "wt-" + Code(), Guid.NewGuid().ToString("N"), collection.Id, collection.Name, source.Id, synced.Id, finished.Id, busy.Id, running.Id,
            paused.Id, upload.Id, drafted.Id, published.Id, foreignSource.Id, foreignRun.Id, foreign.Id);
    }
}
