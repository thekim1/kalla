using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Schemas;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Documents, holds and deletion decisions (admin design §4.5, §4.6 V26 and V28, P1b item 9): the list with its filters
/// and keyset, a document's chunk sets and PII state, the live chunks, and the decisions as <c>command</c> jobs whose
/// payloads match the worker's contracts (<c>contracts/jobs/v1</c>).
/// </summary>
[Collection(AdminDatabaseGroup4.Name)]
public sealed class DocumentEndpointsTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seed(string Code, Guid Source, Guid Flagged, Guid Clean, Guid Held, Guid Deleted, Guid Awaiting, Guid Finished,
        IReadOnlyList<Guid> CleanChunks);

    private async Task<Seed> SeedAsync()
    {
        var code = "D" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Dok " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = new EmbeddingProfile
        {
            Name = "doc-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
            CanaryText = EmbeddingCanaryText.Default, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var collection = new Collection
        {
            Slug = "doc-" + code.ToLowerInvariant(), Name = "Dok " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = profile.Id, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "doc-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Webb", Classification = Classification.Public, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://www.umea.se/{{code}}"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, profile, collection, pipeline, version, source);
        await db.SaveChangesAsync(Ct);

        Document NewDocument(string path, string? title = null) => new()
        {
            SourceId = source.Id, Classification = Classification.Public, IdentityKind = "url", CanonicalIdentity = $"https://www.umea.se/{code}/{path}",
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{code}/{path}")), Title = title ?? path, Url = $"https://www.umea.se/{code}/{path}",
            ParseOutcome = "ok", LastSeenAt = DateTimeOffset.UtcNow,
        };
        var flagged = NewDocument("kontakt", "Kontakta oss");
        var clean = NewDocument("taxor", "Taxor och avgifter");
        var held = NewDocument("arkiv", "=HYPERLINK(\"x\")"); // a formula-like title: the CSV must not run it
        held.HeldAt = DateTimeOffset.UtcNow.AddDays(-1);
        held.HeldBy = "o-earlier";
        var deleted = NewDocument("borta");
        deleted.DeletedAt = DateTimeOffset.UtcNow;
        db.AddRange(flagged, clean, held, deleted);
        await db.SaveChangesAsync(Ct);

        ChunkSet NewSet(Document document, bool piiFlagged, string? counts) => new()
        {
            DocumentId = document.Id, Classification = Classification.Public, CollectionId = collection.Id, PipelineVersionId = version.Id,
            EmbeddingProfileId = profile.Id, ContentHash = RandomNumberGenerator.GetBytes(32), InputHash = RandomNumberGenerator.GetBytes(32),
            State = ChunkSetStates.Live, PiiFlagged = piiFlagged, PiiCounts = counts, ChunkCount = 2, CreatedAt = DateTimeOffset.UtcNow, LiveAt = DateTimeOffset.UtcNow,
        };
        var flaggedSet = NewSet(flagged, true, """{"email":2,"emailExternal":1,"phone":1,"rules":1,"typesFired":["emailExternal"]}""");
        var cleanSet = NewSet(clean, false, null);
        db.AddRange(flaggedSet, cleanSet);
        await db.SaveChangesAsync(Ct);
        flagged.LiveChunkSetId = flaggedSet.Id;
        clean.LiveChunkSetId = cleanSet.Id;
        Chunk NewChunk(int ordinal, string text) => new()
        {
            ChunkSetId = cleanSet.Id, DocumentId = clean.Id, CollectionId = collection.Id, Classification = Classification.Public, Ordinal = ordinal,
            HeadingPath = "Taxor › Avfall", Text = text, SearchText = text, TextHash = SHA256.HashData(Encoding.UTF8.GetBytes(text)), TokenCount = 5,
            DeletedAt = null,
        };
        var second = NewChunk(1, "Avgiften för tömning är 1 200 kronor.");
        var first = NewChunk(0, "Avfallstaxan gäller från januari.");
        db.AddRange(second, first);

        var now = DateTimeOffset.UtcNow;
        var awaiting = new Run
        {
            SourceId = source.Id, Classification = Classification.Public, Kind = "sync", Trigger = "schedule", State = RunStates.AwaitingDeletionConfirmation,
            StartedAt = now.AddHours(-1), ProposedDeletions = 2,
        };
        var finished = new Run
        {
            SourceId = source.Id, Classification = Classification.Public, Kind = "sync", Trigger = "schedule", State = RunStates.Succeeded,
            StartedAt = now.AddDays(-1), FinishedAt = now.AddDays(-1),
        };
        db.Runs.AddRange(awaiting, finished);
        await db.SaveChangesAsync(Ct);
        db.DeletionProposals.AddRange(
            new DeletionProposal { RunId = awaiting.Id, DocumentId = held.Id, SourceId = source.Id, Classification = Classification.Public, Reason = "not-found" },
            new DeletionProposal { RunId = awaiting.Id, DocumentId = clean.Id, SourceId = source.Id, Classification = Classification.Public, Reason = "gone" });
        db.RunItems.Add(new RunItem
        {
            RunId = finished.Id, CreatedAt = now.AddHours(-2), Classification = Classification.Public, DocumentId = clean.Id, Identity = clean.CanonicalIdentity,
            Outcome = "updated", Strategy = "html",
        });
        await db.SaveChangesAsync(Ct);
        return new Seed(code, source.Id, flagged.Id, clean.Id, held.Id, deleted.Id, awaiting.Id, finished.Id, [first.Id, second.Id]);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static IEnumerable<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("id").GetGuid());

    private async Task<Job> JobAsync(string dedupKey)
    {
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        return await db.Jobs.AsNoTracking().SingleAsync(j => j.DedupKey == dedupKey, Ct);
    }

    private static string? Field(Job job, string name)
    {
        using var payload = JsonDocument.Parse(job.Payload);
        return payload.RootElement.GetProperty(name).GetString();
    }

    private static void Valid<T>(Job job)
    {
        using var payload = JsonDocument.Parse(job.Payload);
        ContractSchemas.Validator(typeof(T)).Validate(payload.RootElement).ShouldBeEmpty(job.Payload);
    }

    [Fact]
    public async Task The_list_filters_pages_and_keeps_to_the_caller_s_departments()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "X" + seed.Code);

        var all = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}", Ct);
        Ids(all).ShouldBe([seed.Flagged, seed.Clean, seed.Held], ignoreOrder: true); // the soft-deleted one is not listed
        var flagged = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&pii=flagged", Ct);
        Ids(flagged).ShouldBe([seed.Flagged]);
        var summary = flagged.GetProperty("items")[0];
        (summary.GetProperty("piiFlagged").GetBoolean(), summary.GetProperty("live").GetBoolean(), summary.GetProperty("held").GetBoolean()).ShouldBe((true, true, false));
        Ids(await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&q=avgift", Ct)).ShouldBe([seed.Clean]);
        (await viewer.GetAsync($"/api/documents?pii=maybe", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Keyset: one per page, three pages, then no next.
        var seen = new List<Guid>();
        string? next = null;
        do
        {
            var page = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&limit=1{(next is null ? "" : "&after=" + next)}", Ct);
            seen.AddRange(Ids(page));
            next = page.GetProperty("next").ValueKind == JsonValueKind.Null ? null : page.GetProperty("next").GetString();
        }
        while (next is not null);
        seen.ShouldBe([seed.Flagged, seed.Clean, seed.Held], ignoreOrder: true);

        Ids(await stranger.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}", Ct)).ShouldBeEmpty();
        (await stranger.GetAsync($"/api/documents/{seed.Clean}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_document_shows_its_sets_pii_counts_and_run_items_and_its_chunks_need_edit_or_edit_pipelines()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.Code);
        using var pipelines = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PipelineEditor, seed.Code);

        var flagged = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Flagged}", Ct);
        var pii = flagged.GetProperty("livePii");
        pii.GetProperty("flagged").GetBoolean().ShouldBeTrue();
        pii.GetProperty("counts").EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())).ShouldBe([("email", 2), ("emailExternal", 1), ("phone", 1)], ignoreOrder: true);
        pii.GetProperty("typesFired").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]); // #217: the stored fired types
        flagged.GetProperty("chunkSets").GetArrayLength().ShouldBe(1);
        flagged.GetProperty("chunkSets")[0].GetProperty("pii").GetProperty("typesFired").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]);

        var clean = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Clean}", Ct);
        clean.GetProperty("runItems").EnumerateArray().Select(i => (i.GetProperty("runId").GetGuid(), i.GetProperty("outcome").GetString()))
            .ShouldBe([(seed.Finished, "updated")]);
        (await viewer.GetAsync($"/api/documents/{seed.Deleted}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // #283: Edit or EditPipelines; an editor reads chunk text too, a viewer does not.
        (await editor.GetAsync($"/api/documents/{seed.Clean}/chunks", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var chunks = await pipelines.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Clean}/chunks", Ct);
        chunks.GetProperty("chunks").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe(seed.CleanChunks); // ordinal order
        chunks.GetProperty("chunks")[0].GetProperty("headingPath").GetString().ShouldBe("Taxor › Avfall");
        chunks.GetProperty("truncated").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_document_shows_its_latest_five_parse_observations_newest_first()
    {
        var seed = await SeedAsync();
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        async Task<JsonElement[]> ObservationsAsync(Guid document) =>
            [.. (await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{document}", Ct)).GetProperty("parseObservations").EnumerateArray()];

        (await ObservationsAsync(seed.Clean)).ShouldBeEmpty();

        var now = DateTimeOffset.UtcNow;
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            ParseObservation Observation(Guid document, int hoursAgo) => new()
            {
                DocumentId = document, Classification = Classification.Public, Domain = "www.umea.se", PathPattern = "/*", DocumentType = "application/pdf",
                Strategy = "text-layer", ParseRule = $"protokoll@{hoursAgo}", ParserBuild = "sha256:b", Score = 0.8125m, ObservedAt = now.AddHours(-hoursAgo),
                Metrics = """{"strategy.text-layer":0.75,"strategy.docling-ocr":0.25,"tables":3,"note":"ordet ur texten"}""",
            };
            db.AddRange(new[] { 3, 1, 6, 2, 5, 4 }.Select(h => Observation(seed.Clean, h)));
            db.Add(Observation(seed.Flagged, 0));
            db.Add(new ParseObservation
            {
                DocumentId = seed.Held, Classification = Classification.Public, Domain = "www.umea.se", PathPattern = "/*", DocumentType = "text/html",
                Strategy = "parse=html(profile=www.umea.se@3)", Score = 1, ObservedAt = now,
            });
            await db.SaveChangesAsync(Ct);
        }

        var latest = await ObservationsAsync(seed.Clean);
        latest.Select(o => o.GetProperty("parseRule").GetString()).ShouldBe(["protokoll@1", "protokoll@2", "protokoll@3", "protokoll@4", "protokoll@5"]);
        var first = latest[0];
        first.EnumerateObject().Select(p => p.Name).ShouldBe(["observedAt", "strategy", "parseRule", "parserBuild", "score", "metrics"]);
        first.GetProperty("observedAt").GetDateTimeOffset().ShouldBe(now.AddHours(-1), TimeSpan.FromMilliseconds(1));
        (first.GetProperty("strategy").GetString(), first.GetProperty("parserBuild").GetString(), first.GetProperty("score").GetDecimal())
            .ShouldBe(("text-layer", "sha256:b", 0.8125m));
        first.GetProperty("metrics").EnumerateObject().Select(m => (m.Name, m.Value.GetDouble()))
            .ShouldBe([("strategy.docling-ocr", 0.25), ("strategy.text-layer", 0.75), ("tables", 3)]); // numbers only, no text of the document

        var html = (await ObservationsAsync(seed.Held)).ShouldHaveSingleItem();
        html.GetProperty("strategy").GetString().ShouldBe("parse=html(profile=www.umea.se@3)");
        html.GetProperty("parseRule").ValueKind.ShouldBe(JsonValueKind.Null);
        html.GetProperty("metrics").EnumerateObject().ShouldBeEmpty();
    }

    [Fact]
    public async Task Clearing_pii_needs_manage_a_reason_of_ten_and_a_flagged_document_and_enqueues_clear_pii_flag()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.Code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "X" + seed.Code);
        var reason = new { reason = "Kontaktuppgifterna är publicerade avsiktligt.", verdict = "approved" };

        using (var short_ = await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", new { reason = "  för kort ", verdict = "approved" }, Ct))
        {
            short_.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var code = (await Json(short_)).GetProperty("errorCodes").GetProperty("reason")[0];
            (code.GetProperty("code").GetString(), code.GetProperty("params").GetProperty("min").GetString()).ShouldBe(("reason_too_short", "10"));
        }

        (await editor.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", reason, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await stranger.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", reason, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using (var clean = await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-clear", reason, Ct))
        {
            clean.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(clean)).GetProperty("code").GetString().ShouldBe("pii_not_flagged");
        }

        using var cleared = await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", reason, Ct);
        cleared.StatusCode.ShouldBe(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync(Ct));
        var job = await JobAsync($"pii-clear:{seed.Flagged}");
        (await Json(cleared)).GetProperty("jobId").GetGuid().ShouldBe(job.Id);
        Valid<ClearPiiFlagCommand>(job);
        await using var db = TestPostgres.Context(database.Connection(null));
        var audit = await db.AuditLog.AsNoTracking().SingleAsync(a => a.EntityType == "document" && a.EntityId == seed.Flagged.ToString() && a.Action == "pii.clear", Ct);
        audit.Reason.ShouldBe("Kontaktuppgifterna är publicerade avsiktligt.");
        using (var details = JsonDocument.Parse(audit.Details!))
        {
            details.RootElement.GetProperty("after").GetProperty("verdict").GetString().ShouldBe("approved");
        }

        using var payload = JsonDocument.Parse(job.Payload);
        payload.RootElement.GetProperty("decidedBy").GetString().ShouldBe(audit.Actor);
        payload.RootElement.GetProperty("verdict").GetString().ShouldBe("approved");
        payload.RootElement.TryGetProperty("falsePositiveTypes", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(JobStates.Queued)]
    [InlineData(JobStates.Running)]
    public async Task A_second_clear_while_the_first_is_not_applied_is_refused_and_leaves_no_trace(string state)
    {
        var seed = await SeedAsync();
        var logs = new FakeLogCollector();
        await using var factory = host.Factory.WithWebHostBuilder(web => web.ConfigureServices(services =>
            services.AddLogging(b => b.AddProvider(new FakeLoggerProvider(logs)))));
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);
        var approve = new { reason = "Kontaktuppgifterna är publicerade avsiktligt.", verdict = "approved" };
        var falsePositive = new { reason = "Adressen är kommunens funktionsbrevlåda.", verdict = "false_positive", falsePositiveTypes = new[] { "emailExternal" } };
        await using var db = TestPostgres.Context(database.Connection(null));
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", approve, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var first = await JobAsync($"pii-clear:{seed.Flagged}");
        await SetJobAsync(first.Id, state);

        using (var second = await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", falsePositive, Ct))
        {
            second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(second)).GetProperty("code").GetString().ShouldBe("decision_pending");
        }

        (await JobAsync($"pii-clear:{seed.Flagged}")).Id.ShouldBe(first.Id);
        (await VerdictsAsync()).ShouldBe(["approved"], "a refused decision is not in the audit log");
        SecurityEvents().ShouldBe(1, "nor a security event 6001");

        // Once the first has run, the same decision is taken.
        await SetJobAsync(first.Id, JobStates.Succeeded);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear", falsePositive, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await VerdictsAsync()).ShouldBe(["approved", "false_positive"]);
        SecurityEvents().ShouldBe(2);

        int SecurityEvents() => SetupHosts.Events(logs, 6001).Count(e => e.Message.Contains(seed.Flagged.ToString(), StringComparison.Ordinal));

        async Task<string?[]> VerdictsAsync()
        {
            var entries = await db.AuditLog.AsNoTracking().Where(a => a.EntityId == seed.Flagged.ToString() && a.Action == "pii.clear")
                .OrderBy(a => a.Id).Select(a => a.Details!).ToListAsync(Ct);
            return [.. entries.Select(details =>
            {
                using var json = JsonDocument.Parse(details);
                return json.RootElement.GetProperty("after").GetProperty("verdict").GetString();
            })];
        }

        Task SetJobAsync(Guid id, string to) =>
            db.Jobs.Where(j => j.Id == id).ExecuteUpdateAsync(u => u.SetProperty(j => j.State, to), Ct);
    }

    [Theory]
    [InlineData(JobStates.Queued)]
    [InlineData(JobStates.Running)]
    public async Task A_second_reject_while_the_first_is_not_applied_is_refused_also_after_an_approval_between_them(string state)
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        var reject = new { reason = "Sidan visar en privatpersons uppgifter." };
        await using var db = TestPostgres.Context(database.Connection(null));
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-reject", reject, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var first = await JobAsync($"pii-reject:{seed.Flagged}");
        await SetJobAsync(state);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear",
            new { reason = "Kontaktuppgifterna är publicerade avsiktligt.", verdict = "approved" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var second = await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-reject", reject, Ct))
        {
            second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(second)).GetProperty("code").GetString().ShouldBe("decision_pending");
        }

        (await JobAsync($"pii-reject:{seed.Flagged}")).Id.ShouldBe(first.Id);
        (await ActionsAsync()).ShouldBe(["pii.reject", "pii.clear"], "the audit log ends with the decision that wins");

        await SetJobAsync(JobStates.Succeeded);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-reject", reject, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ActionsAsync()).ShouldBe(["pii.reject", "pii.clear", "pii.reject"]);

        Task<List<string>> ActionsAsync() => db.AuditLog.AsNoTracking().Where(a => a.EntityId == seed.Flagged.ToString())
            .OrderBy(a => a.Id).Select(a => a.Action).ToListAsync(Ct);

        Task SetJobAsync(string to) => db.Jobs.Where(j => j.Id == first.Id).ExecuteUpdateAsync(u => u.SetProperty(j => j.State, to), Ct);
    }

    [Fact]
    public async Task A_second_reprocess_while_the_first_is_queued_is_answered_as_before()
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);

        (await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/reprocess", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/reprocess", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await JobAsync($"reprocess:{seed.Clean}");
    }

    [Theory]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"false_positive"}""", "pii_false_positive_types", "no types")]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"false_positive","falsePositiveTypes":[]}""", "pii_false_positive_types", "no types")]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"false_positive","falsePositiveTypes":["phone"]}""", "pii_false_positive_types",
        "counted but did not fire")]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"false_positive","falsePositiveTypes":["emailExternal","address"]}""",
        "pii_false_positive_types", "not a type")]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"approved","falsePositiveTypes":["emailExternal"]}""", "pii_false_positive_types",
        "an approve names no types")]
    [InlineData("""{"reason":"Det är inte personuppgifter."}""", "invalid_value", "no verdict")]
    [InlineData("""{"reason":"Det är inte personuppgifter.","verdict":"rejected"}""", "invalid_value", "a reject is its own command")]
    public async Task A_clear_is_refused_without_a_verdict_and_a_false_positive_without_its_fired_types(string body, string code, string why)
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);

        using var refused = await admin.PostAsync($"/api/documents/{seed.Flagged}/pii-clear", new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, why);
        (await refused.Content.ReadAsStringAsync(Ct)).ShouldContain(code, Case.Sensitive, why);
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        (await db.Jobs.AsNoTracking().AnyAsync(j => j.DedupKey == $"pii-clear:{seed.Flagged}", Ct)).ShouldBeFalse(why);
    }

    [Fact]
    public async Task A_false_positive_names_the_fired_types_that_were_wrong_and_the_list_and_page_show_the_decision()
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);

        using var cleared = await admin.PostAsJsonAsync($"/api/documents/{seed.Flagged}/pii-clear",
            new { reason = "Adressen är kommunens funktionsbrevlåda.", verdict = "false_positive", falsePositiveTypes = new[] { "emailExternal" } }, Ct);

        cleared.StatusCode.ShouldBe(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync(Ct));
        var job = await JobAsync($"pii-clear:{seed.Flagged}");
        Valid<ClearPiiFlagCommand>(job);
        using (var payload = JsonDocument.Parse(job.Payload))
        {
            payload.RootElement.GetProperty("verdict").GetString().ShouldBe("false_positive");
            payload.RootElement.GetProperty("falsePositiveTypes").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]);
        }

        await using var db = TestPostgres.Context(database.Connection(null));
        var audit = await db.AuditLog.AsNoTracking().SingleAsync(a => a.EntityId == seed.Flagged.ToString() && a.Action == "pii.clear", Ct);
        using (var details = JsonDocument.Parse(audit.Details!))
        {
            details.RootElement.GetProperty("after").GetProperty("verdict").GetString().ShouldBe("false_positive");
            details.RootElement.GetProperty("after").GetProperty("falsePositiveTypes").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]);
        }

        // The worker stores the decision (PiiClearCommandTests); here the API reads it back on the list and the page.
        string[] wrong = ["emailExternal"];
        var at = DateTimeOffset.UtcNow;
        await db.Documents.Where(d => d.Id == seed.Flagged).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiDecision, PiiDecisions.FalsePositive)
            .SetProperty(d => d.PiiDecidedAt, at).SetProperty(d => d.PiiDecidedBy, audit.Actor).SetProperty(d => d.PiiFalsePositiveTypes, wrong)
            .SetProperty(d => d.PiiClearedAt, at), Ct);
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&pii=flagged", Ct);
        list.GetProperty("items").EnumerateArray().Single().GetProperty("piiDecision").GetString().ShouldBe("false_positive");
        var page = await admin.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Flagged}", Ct);
        (page.GetProperty("piiDecision").GetString(), page.GetProperty("piiDecidedBy").GetString()).ShouldBe(("false_positive", audit.Actor));
        page.GetProperty("piiFalsePositiveTypes").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]);
        var clean = await admin.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Clean}", Ct);
        clean.GetProperty("piiDecision").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Rejecting_needs_manage_and_a_reason_of_ten_and_enqueues_reject_pii_document_for_any_document()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.Code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "X" + seed.Code);
        var reason = new { reason = "Sidan visar en privatpersons uppgifter." };

        using (var short_ = await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-reject", new { reason = "  för kort " }, Ct))
        {
            short_.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var code = (await Json(short_)).GetProperty("errorCodes").GetProperty("reason")[0];
            (code.GetProperty("code").GetString(), code.GetProperty("params").GetProperty("min").GetString()).ShouldBe(("reason_too_short", "10"));
        }

        (await editor.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-reject", reason, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await stranger.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-reject", reason, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Deleted}/pii-reject", reason, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // A document with no flagged set can be rejected too: a reject holds it in every collection (processing §9.5).
        using var rejected = await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-reject", reason, Ct);
        rejected.StatusCode.ShouldBe(HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync(Ct));
        var job = await JobAsync($"pii-reject:{seed.Clean}");
        (await Json(rejected)).GetProperty("jobId").GetGuid().ShouldBe(job.Id);
        job.Class.ShouldBe(JobClasses.Command);
        Valid<RejectPiiDocumentCommand>(job);
        Field(job, "kind").ShouldBe("reject-pii-document");
        await using var db = TestPostgres.Context(database.Connection(null));
        var audit = await db.AuditLog.AsNoTracking().SingleAsync(a => a.EntityType == "document" && a.EntityId == seed.Clean.ToString() && a.Action == "pii.reject", Ct);
        audit.Reason.ShouldBe("Sidan visar en privatpersons uppgifter.");
        Field(job, "decidedBy").ShouldBe(audit.Actor);
        // The admin's decision time orders it against the document's other decisions in the worker (a stale one is skipped).
        var decidedAt = DateTimeOffset.Parse(Field(job, "decidedAt")!, CultureInfo.InvariantCulture);
        (decidedAt - audit.Timestamp).Duration().ShouldBeLessThan(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_rejected_document_cleared_before_reads_as_not_cleared_and_a_clear_undoes_it_though_no_set_is_flagged()
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        await using var db = TestPostgres.Context(database.Connection(null));

        // Approved earlier: the clean document reads as cleared.
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        await db.Documents.Where(d => d.Id == seed.Clean).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiDecision, PiiDecisions.Approved)
            .SetProperty(d => d.PiiDecidedAt, at).SetProperty(d => d.PiiDecidedBy, "o-earlier").SetProperty(d => d.PiiClearedAt, at)
            .SetProperty(d => d.PiiClearedBy, "o-earlier").SetProperty(d => d.PiiClearedCounts, "{}"), Ct);
        Ids(await admin.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&pii=cleared", Ct)).ShouldBe([seed.Clean]);

        // The reject as the worker records it (PiiRejectCommandTests): the decision, no clearance, the live set held.
        await db.Documents.Where(d => d.Id == seed.Clean).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiDecision, PiiDecisions.Rejected)
            .SetProperty(d => d.PiiDecidedAt, DateTimeOffset.UtcNow).SetProperty(d => d.PiiDecidedBy, "o-admin").SetProperty(d => d.PiiClearedAt, (DateTimeOffset?)null)
            .SetProperty(d => d.PiiClearedBy, (string?)null).SetProperty(d => d.PiiClearedCounts, (string?)null), Ct);
        await db.ChunkSets.Where(cs => cs.DocumentId == seed.Clean).ExecuteUpdateAsync(u => u.SetProperty(cs => cs.State, ChunkSetStates.Held), Ct);

        Ids(await admin.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&pii=cleared", Ct)).ShouldBeEmpty("not in pii=cleared");
        // The stored URL is a redirect's final address; the list also gives the canonical identity the crawler's exclude
        // patterns match, for the reject dialog's exclude offer.
        var canonical = await db.Documents.Where(d => d.Id == seed.Clean).Select(d => d.CanonicalIdentity).SingleAsync(Ct);
        await db.Documents.Where(d => d.Id == seed.Clean).ExecuteUpdateAsync(u => u.SetProperty(d => d.Url, canonical + "/?utm_source=nyhetsbrev"), Ct);
        var row = (await admin.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}", Ct)).GetProperty("items").EnumerateArray()
            .Single(d => d.GetProperty("id").GetGuid() == seed.Clean);
        (row.GetProperty("piiCleared").GetBoolean(), row.GetProperty("piiDecision").GetString(), row.GetProperty("live").GetBoolean())
            .ShouldBe((false, "rejected", false), "the held set keeps the pointer, and is not in the search");
        (row.GetProperty("canonicalUrl").GetString(), row.GetProperty("url").GetString()).ShouldBe((canonical, canonical + "/?utm_source=nyhetsbrev"));
        var page = await admin.GetFromJsonAsync<JsonElement>($"/api/documents/{seed.Clean}", Ct);
        page.GetProperty("piiClearedAt").ValueKind.ShouldBe(JsonValueKind.Null, "no Cleared for public");
        page.GetProperty("piiDecision").GetString().ShouldBe("rejected");

        // A false positive names fired types; none fired on this document, so only an approve undoes its reject.
        using (var wrong = await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-clear",
            new { reason = "Det var inga personuppgifter.", verdict = "false_positive", falsePositiveTypes = new[] { "email" } }, Ct))
        {
            wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await wrong.Content.ReadAsStringAsync(Ct)).ShouldContain("pii_false_positive_types");
        }

        // The PiiNotFlagged guard lets a rejected document through: a clear is its undo.
        using var cleared = await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/pii-clear", new { reason = "Uppgifterna är kommunens egna.", verdict = "approved" }, Ct);
        cleared.StatusCode.ShouldBe(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync(Ct));
        Valid<ClearPiiFlagCommand>(await JobAsync($"pii-clear:{seed.Clean}"));
    }

    /// <summary>
    /// The state of the document's current set, as the worker leaves it (PiiRejectCommandTests, PiiClearCommandTests): a held
    /// set keeps <c>LiveChunkSetId</c>, since the clear releases it.
    /// </summary>
    private async Task SetStateAsync(Guid document, string state, bool flagged, string? decision)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.ChunkSets.Where(cs => cs.DocumentId == document).ExecuteUpdateAsync(u => u.SetProperty(cs => cs.State, state).SetProperty(cs => cs.PiiFlagged, flagged), Ct);
        await db.Documents.Where(d => d.Id == document).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiDecision, decision), Ct);
    }

    [Theory]
    [InlineData(PiiDecisions.Rejected, false)]
    [InlineData(null, true)]
    public async Task A_held_document_is_not_searchable_in_the_lists_the_attachments_and_the_counts_until_a_clear(string? decision, bool flagged)
    {
        var seed = await SeedAsync();
        var mail = await SeedMailAsync(seed);
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        await using var db = TestPostgres.Context(database.Connection(null));
        var collection = await db.Sources.Where(s => s.Id == seed.Source).Select(s => s.CollectionId).SingleAsync(Ct);

        db.Uploads.Add(new Upload
        {
            SourceId = seed.Source, Classification = Classification.Public, BatchId = Guid.CreateVersion7(), FileName = "taxa.pdf", Bytes = 1, State = UploadStates.Indexed,
            Sha256 = RandomNumberGenerator.GetBytes(32), DocumentId = seed.Clean, UploadedBy = "anna", UploadedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);

        async Task<(bool Clean, bool Pdf, bool Attachment, bool File, int Source, int Collection, int Listed)> SeenAsync()
        {
            var rows = (await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&limit=200", Ct)).GetProperty("items").EnumerateArray()
                .ToDictionary(d => d.GetProperty("id").GetGuid(), d => d.GetProperty("live").GetBoolean());
            var attachment = (await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{mail.Email}", Ct)).GetProperty("attachments").EnumerateArray()
                .Single(a => a.GetProperty("id").GetGuid() == mail.Pdf);
            var file = (await viewer.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Source}/files", Ct)).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
            var source = (await viewer.GetFromJsonAsync<JsonElement[]>($"/api/collections/{collection}/sources", Ct))!.ShouldHaveSingleItem();
            var detail = await viewer.GetFromJsonAsync<JsonElement>($"/api/collections/{collection}", Ct);
            var listed = (await viewer.GetFromJsonAsync<JsonElement>("/api/collections?pageSize=200", Ct)).GetProperty("items").EnumerateArray()
                .Single(c => c.GetProperty("id").GetGuid() == collection);
            return (rows[seed.Clean], rows[mail.Pdf], attachment.GetProperty("live").GetBoolean(), file.GetProperty("live").GetBoolean(),
                source.GetProperty("documents").GetInt32(),
                detail.GetProperty("documentCount").GetInt32(), listed.GetProperty("documentCount").GetInt32());
        }

        (await SeenAsync()).ShouldBe((true, true, true, true, 3, 3, 3)); // the flagged live one is the third

        await SetStateAsync(seed.Clean, ChunkSetStates.Held, flagged, decision);
        await SetStateAsync(mail.Pdf, ChunkSetStates.Held, flagged, decision);
        (await SeenAsync()).ShouldBe((false, false, false, false, 1, 1, 1));

        // The clear releases the held set (PiiClearCommandTests).
        await SetStateAsync(seed.Clean, ChunkSetStates.Live, flagged, PiiDecisions.Approved);
        await SetStateAsync(mail.Pdf, ChunkSetStates.Live, flagged, PiiDecisions.Approved);
        (await SeenAsync()).ShouldBe((true, true, true, true, 3, 3, 3));
    }

    [Fact]
    public async Task Reprocess_and_release_hold_enqueue_their_commands()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);

        (await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/reprocess", new { fromStage = "cook" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync($"/api/documents/{seed.Clean}/reprocess", new { fromStage = "chunk" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var reprocess = await JobAsync($"reprocess:{seed.Clean}");
        Valid<ReprocessDocumentCommand>(reprocess);
        Field(reprocess, "fromStage").ShouldBe("chunk");

        var held = await viewer.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Source}/held", Ct);
        held.GetProperty("items").EnumerateArray().Select(d => (d.GetProperty("id").GetGuid(), d.GetProperty("heldBy").GetString()))
            .ShouldBe([(seed.Held, "o-earlier")]);
        (await admin.PostAsync($"/api/sources/{seed.Source}/held/release", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Valid<ReleaseHoldCommand>(await JobAsync($"release-hold:{seed.Source}"));
    }

    [Fact]
    public async Task Deletion_decisions_need_the_waiting_run_and_the_count_seen_and_the_csv_is_safe()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.Code);

        var proposals = await editor.GetFromJsonAsync<JsonElement>($"/api/runs/{seed.Awaiting}/deletions", Ct);
        proposals.GetProperty("items").EnumerateArray().Select(p => (p.GetProperty("documentId").GetGuid(), p.GetProperty("reason").GetString()))
            .ShouldBe([(seed.Held, "not-found"), (seed.Clean, "gone")], ignoreOrder: true);
        // The configured guard for the card's text, readable by an editor (B-23; Settings itself is platform admin only).
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(Ct) ?? new PlatformSettings();
            var guard = proposals.GetProperty("guard");
            (guard.GetProperty("percent").GetInt32(), guard.GetProperty("minCount").GetInt32(), guard.GetProperty("maxCount").GetInt32())
                .ShouldBe((settings.DeletionGuardPercent, settings.DeletionGuardMinCount, settings.DeletionGuardMaxCount));
        }

        var csv = await editor.GetStringAsync($"/api/runs/{seed.Awaiting}/deletions?format=csv", Ct);
        csv.ShouldStartWith("documentId,title,url,reason,exempt,decision,lastSeenAt\r\n");
        csv.ShouldContain("\"'=HYPERLINK(\"\"x\"\")\""); // quoted, and the formula prefixed with '
        csv.ShouldNotContain(",=HYPERLINK");

        foreach (var (run, count) in new[] { (seed.Awaiting, 3), (seed.Finished, 0) })
        {
            using var superseded = await admin.PostAsJsonAsync($"/api/runs/{run}/deletions/confirm", new { proposedCount = count }, Ct);
            superseded.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await Json(superseded)).GetProperty("code").GetString().ShouldBe("deletion_superseded");
        }

        (await admin.PostAsJsonAsync($"/api/runs/{seed.Awaiting}/deletions/confirm", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var confirmed = await admin.PostAsJsonAsync($"/api/runs/{seed.Awaiting}/deletions/confirm", new { proposedCount = 2 }, Ct);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync(Ct));
        var job = await JobAsync($"deletion:{seed.Awaiting}");
        (job.Class, job.RunId).ShouldBe((JobClasses.Command, seed.Awaiting));
        Valid<ConfirmDeletionCommand>(job);
    }

    [Fact]
    public async Task A_rejected_deletion_enqueues_reject_deletion()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var admin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.Code);

        (await admin.PostAsJsonAsync($"/api/runs/{seed.Awaiting}/deletions/reject", new { proposedCount = 2 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var job = await JobAsync($"deletion:{seed.Awaiting}");
        Valid<RejectDeletionCommand>(job);
        Field(job, "kind").ShouldBe("reject-deletion");
    }

    private sealed record Mail(Guid Email, Guid Pdf, Guid Zip, Guid Removed);

    /// <summary>
    /// An e-mail in the seed's source with three attachments (connectors design §10): a searchable PDF whose newest run item is
    /// <c>added</c> (an older one <c>failed</c>), a zip ended <c>unsupported</c> <c>upload.archive</c>, and one removed from the e-mail.
    /// The PDF carries a hold, which a child never gets from the worker, so the held list is seen to leave it out.
    /// </summary>
    private async Task<Mail> SeedMailAsync(Seed seed)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var source = await db.Sources.AsNoTracking().SingleAsync(s => s.Id == seed.Source, Ct);
        var collection = await db.Collections.AsNoTracking().SingleAsync(c => c.Id == source.CollectionId, Ct);
        var version = await db.PipelineVersions.AsNoTracking().SingleAsync(v => v.PipelineId == source.PipelineId, Ct);
        var identity = $"https://www.umea.se/{seed.Code}/kallelse.eml";
        var email = new Document
        {
            SourceId = seed.Source, Classification = Classification.Public, IdentityKind = IdentityKinds.Url, CanonicalIdentity = identity,
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes(identity)), Title = "Kallelse till sammanträde", Url = identity, MediaType = "message/rfc822",
            ParseOutcome = "ok", LastSeenAt = DateTimeOffset.UtcNow,
        };
        db.Documents.Add(email);
        await db.SaveChangesAsync(Ct);
        Document Child(short ordinal, string name, DateTimeOffset? deleted = null) => new()
        {
            SourceId = seed.Source, Classification = Classification.Public, IdentityKind = IdentityKinds.Attachment, CanonicalIdentity = $"{identity}#att/{ordinal}",
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{identity}#att/{ordinal}")), DisplayName = name, ParentDocumentId = email.Id,
            AttachmentOrdinal = ordinal, Depth = 1, LastSeenAt = DateTimeOffset.UtcNow, DeletedAt = deleted,
        };
        var zip = Child(2, "arkiv.zip");
        var pdf = Child(1, "Protokoll 2026-10-15.pdf");
        pdf.MediaType = "application/pdf";
        pdf.HeldAt = DateTimeOffset.UtcNow;
        var removed = Child(3, "borttagen.pdf", DateTimeOffset.UtcNow);
        db.Documents.AddRange(zip, pdf, removed);
        await db.SaveChangesAsync(Ct);
        var set = new ChunkSet
        {
            DocumentId = pdf.Id, Classification = Classification.Public, CollectionId = collection.Id, PipelineVersionId = version.Id,
            EmbeddingProfileId = collection.EmbeddingProfileId, ContentHash = RandomNumberGenerator.GetBytes(32), InputHash = RandomNumberGenerator.GetBytes(32),
            State = ChunkSetStates.Live, ChunkCount = 3, CreatedAt = DateTimeOffset.UtcNow, LiveAt = DateTimeOffset.UtcNow,
        };
        db.ChunkSets.Add(set);
        await db.SaveChangesAsync(Ct);
        pdf.LiveChunkSetId = set.Id;
        var now = DateTimeOffset.UtcNow;
        RunItem Item(Document d, string outcome, string? reason, DateTimeOffset at) => new()
        {
            RunId = seed.Finished, CreatedAt = at, Classification = Classification.Public, DocumentId = d.Id, Identity = d.CanonicalIdentity, Outcome = outcome, Reason = reason,
        };
        db.RunItems.AddRange(Item(pdf, "failed", "parser.timeout", now.AddHours(-3)), Item(pdf, "added", null, now.AddHours(-2)),
            Item(zip, "unsupported", "upload.archive", now.AddHours(-2)));
        await db.SaveChangesAsync(Ct);
        return new Mail(email.Id, pdf.Id, zip.Id, removed.Id);
    }

    [Fact]
    public async Task An_attachment_names_its_e_mail_in_the_list_and_the_e_mail_s_page_lists_its_attachments()
    {
        // B-104, connectors design §10 "In the admin": a child is a document of the source like any other, with its e-mail.
        var seed = await SeedAsync();
        var mail = await SeedMailAsync(seed);
        using var viewer = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);

        var list = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents?sourceId={seed.Source}&limit=200", Ct);
        Ids(list).ShouldBe([seed.Flagged, seed.Clean, seed.Held, mail.Email, mail.Pdf, mail.Zip], ignoreOrder: true); // the removed one is not listed
        var rows = list.GetProperty("items").EnumerateArray().ToDictionary(d => d.GetProperty("id").GetGuid());
        foreach (var child in new[] { mail.Pdf, mail.Zip })
        {
            (rows[child].GetProperty("parentDocumentId").GetGuid(), rows[child].GetProperty("parentTitle").GetString()).ShouldBe((mail.Email, "Kallelse till sammanträde"));
        }

        rows[mail.Email].GetProperty("parentDocumentId").ValueKind.ShouldBe(JsonValueKind.Null);
        rows[mail.Email].GetProperty("parentTitle").ValueKind.ShouldBe(JsonValueKind.Null);

        // The e-mail's page: its attachments in their order, each with its name, whether it is searchable and its newest outcome.
        var email = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{mail.Email}", Ct);
        email.GetProperty("parentDocumentId").ValueKind.ShouldBe(JsonValueKind.Null);
        email.GetProperty("depth").GetInt32().ShouldBe(0);
        email.GetProperty("attachments").EnumerateArray()
            .Select(a => (a.GetProperty("id").GetGuid(), a.GetProperty("ordinal").GetInt32(), a.GetProperty("displayName").GetString(), a.GetProperty("live").GetBoolean(),
                a.GetProperty("outcome").GetString(), a.GetProperty("reason").GetString()))
            .ShouldBe([(mail.Pdf, 1, "Protokoll 2026-10-15.pdf", true, "added", null), (mail.Zip, 2, "arkiv.zip", false, "unsupported", "upload.archive")]);

        // The attachment's page names its e-mail and its place there, and has no attachments of its own.
        var pdf = await viewer.GetFromJsonAsync<JsonElement>($"/api/documents/{mail.Pdf}", Ct);
        (pdf.GetProperty("parentDocumentId").GetGuid(), pdf.GetProperty("parentTitle").GetString(), pdf.GetProperty("attachmentOrdinal").GetInt32(),
            pdf.GetProperty("depth").GetInt32(), pdf.GetProperty("identityKind").GetString()).ShouldBe((mail.Email, "Kallelse till sammanträde", 1, 1, "attachment"));
        pdf.GetProperty("attachments").GetArrayLength().ShouldBe(0);
        (await viewer.GetAsync($"/api/documents/{mail.Removed}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_child_is_never_held_on_its_own_and_the_deletion_guard_s_count_leaves_children_out()
    {
        // Connectors design §10: a child can't be held on its own, and deletion-guard counts leave children out.
        var seed = await SeedAsync();
        await SeedMailAsync(seed);
        var factory = host.Factory;
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.Code);

        var held = await viewer.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Source}/held", Ct);
        Ids(held).ShouldBe([seed.Held]); // the held child is not listed: it follows its e-mail

        // The impact of a settings change counts the documents a scope change may remove: the e-mail, not its attachments.
        using var impact = await editor.PostAsJsonAsync($"/api/sources/{seed.Source}/impact",
            new { settings = new { urls = new[] { $"https://www.umea.se/{seed.Code}" } } }, Ct);
        impact.StatusCode.ShouldBe(HttpStatusCode.OK, await impact.Content.ReadAsStringAsync(Ct));
        (await Json(impact)).GetProperty("liveDocuments").GetInt32().ShouldBe(4); // flagged, clean, held and the e-mail
        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.Documents.CountAsync(d => d.SourceId == seed.Source && d.DeletedAt == null, Ct)).ShouldBe(6);
    }
}
