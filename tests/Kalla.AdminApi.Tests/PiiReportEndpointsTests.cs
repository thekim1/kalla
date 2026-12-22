using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Processing;
using Kalla.TestKit;
using Kalla.AdminApi.Documents;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The web editors' report (issue #175; processing §9.5): held and flagged-but-live documents of every source in a
/// <c>public</c> collection, <c>hold</c> and <c>report</c> alike, with counts per type (numbers only), the decision and the
/// last <c>pii.flagged</c> run item; <c>notReviewed</c> keeps those waiting for a person.
/// </summary>
[Collection(AdminDatabaseGroup3.Name)]
public sealed class PiiReportEndpointsTests(AdminDatabaseFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seed(string Code, Guid ReportSource, Guid HoldSource, Guid Flagged, Guid Clean, Guid Held, Guid FlagRun, Guid HoldLive, Guid HoldHeld,
        Guid HoldNer, Guid Internal);

    private async Task<Seed> SeedAsync()
    {
        var code = "P" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Pii " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = new EmbeddingProfile
        {
            Name = "pii-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
            CanaryText = EmbeddingCanaryText.Default, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var collection = new Collection
        {
            Slug = "pii-" + code.ToLowerInvariant(), Name = "Webb " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = profile.Id, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "pii-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var version = new PipelineVersion { PipelineId = pipeline.Id, Number = 1, State = PipelineVersionStates.Published, Definition = "{}", PublishedAt = DateTimeOffset.UtcNow };
        Source NewSource(string mode) => new()
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = mode, Classification = Classification.Public, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://www.umea.se/{{code}}"],"piiMode":"{{mode}}"}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        var report = NewSource("report");
        var hold = NewSource("hold");
        var internalCollection = new Collection
        {
            Slug = "pii-int-" + code.ToLowerInvariant(), Name = "Intranät " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Id, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var internalSource = new Source
        {
            CollectionId = internalCollection.Id, Type = SourceTypes.UrlList, Name = "intern", Classification = Classification.Internal, PipelineId = pipeline.Id,
            Settings = $$"""{"urls":["https://intra.umea.se/{{code}}"]}""", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, profile, collection, pipeline, version, report, hold, internalCollection, internalSource);
        await db.SaveChangesAsync(Ct);

        Document NewDocument(Source source, string path) => new()
        {
            SourceId = source.Id, Classification = Classification.Public, IdentityKind = "url", CanonicalIdentity = $"https://www.umea.se/{code}/{path}",
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{code}/{path}")), Title = path, Url = $"https://www.umea.se/{code}/{path}",
        };
        ChunkSet NewSet(Document document, string state, bool flagged, string? counts) => new()
        {
            DocumentId = document.Id, Classification = Classification.Public, CollectionId = collection.Id, PipelineVersionId = version.Id,
            EmbeddingProfileId = profile.Id, ContentHash = RandomNumberGenerator.GetBytes(32), InputHash = RandomNumberGenerator.GetBytes(32),
            State = state, PiiFlagged = flagged, PiiCounts = counts, CreatedAt = DateTimeOffset.UtcNow, LiveAt = state == ChunkSetStates.Live ? DateTimeOffset.UtcNow : null,
        };
        var flaggedDoc = NewDocument(report, "kontakt");
        var cleanDoc = NewDocument(report, "taxor");
        var heldDoc = NewDocument(report, "personal");
        var holdDoc = NewDocument(hold, "kontakt");
        var holdHeldDoc = NewDocument(hold, "ansokan");
        var holdNerDoc = NewDocument(hold, "lista");
        db.AddRange(flaggedDoc, cleanDoc, heldDoc, holdDoc, holdHeldDoc, holdNerDoc);
        await db.SaveChangesAsync(Ct);
        const string Counts = """{"personnummer":0,"samordningsnummer":0,"email":3,"emailExternal":2,"phone":1,"name":0,"ner":"skipped","rules":1,"typesFired":["emailExternal"]}""";
        var flaggedSet = NewSet(flaggedDoc, ChunkSetStates.Live, true, Counts);
        var cleanSet = NewSet(cleanDoc, ChunkSetStates.Live, false, """{"email":1,"rules":0}""");
        var heldSet = NewSet(heldDoc, ChunkSetStates.Held, true, Counts);
        var holdSet = NewSet(holdDoc, ChunkSetStates.Live, true, Counts);
        // taxor's next version came back flagged and held; its clean older version stays live.
        var cleanNextHeld = NewSet(cleanDoc, ChunkSetStates.Held, true, """{"personnummer":1,"rules":1,"typesFired":["personnummer"]}""");
        // The hold source: a flagged set held for a person, and a set held while its names are unchecked (not flagged).
        var holdHeldSet = NewSet(holdHeldDoc, ChunkSetStates.Held, true, """{"personnummer":1,"rules":1,"typesFired":["personnummer"]}""");
        var holdNerSet = NewSet(holdNerDoc, ChunkSetStates.Held, false, """{"name":0,"ner":"pending","rules":0}""");
        db.AddRange(flaggedSet, cleanSet, heldSet, holdSet, cleanNextHeld, holdHeldSet, holdNerSet);
        await db.SaveChangesAsync(Ct);
        holdHeldDoc.LiveChunkSetId = holdHeldSet.Id;
        holdNerDoc.LiveChunkSetId = holdNerSet.Id;
        flaggedDoc.LiveChunkSetId = flaggedSet.Id;
        cleanDoc.LiveChunkSetId = cleanSet.Id;
        holdDoc.LiveChunkSetId = holdSet.Id; // heldDoc has no live set: its flagged set is held

        var now = DateTimeOffset.UtcNow;
        var older = new Run { SourceId = report.Id, Classification = Classification.Public, Kind = "sync", Trigger = "schedule", State = RunStates.Succeeded, StartedAt = now.AddDays(-2), FinishedAt = now.AddDays(-2) };
        var newer = new Run { SourceId = report.Id, Classification = Classification.Public, Kind = "sync", Trigger = "schedule", State = RunStates.Succeeded, StartedAt = now.AddHours(-1), FinishedAt = now.AddHours(-1) };
        db.Runs.AddRange(older, newer);
        await db.SaveChangesAsync(Ct);
        db.RunItems.AddRange(
            new RunItem { RunId = older.Id, CreatedAt = now.AddDays(-2), Classification = Classification.Public, DocumentId = flaggedDoc.Id, Identity = flaggedDoc.CanonicalIdentity, Outcome = "updated", Reason = PiiReportEndpoints.FlaggedReason },
            new RunItem { RunId = newer.Id, CreatedAt = now.AddHours(-1), Classification = Classification.Public, DocumentId = flaggedDoc.Id, Identity = flaggedDoc.CanonicalIdentity, Outcome = "updated", Reason = PiiReportEndpoints.FlaggedReason },
            new RunItem { RunId = newer.Id, CreatedAt = now.AddHours(-1), Classification = Classification.Public, DocumentId = cleanDoc.Id, Identity = cleanDoc.CanonicalIdentity, Outcome = "unchanged" });
        await db.SaveChangesAsync(Ct);
        return new Seed(code, report.Id, hold.Id, flaggedDoc.Id, cleanDoc.Id, heldDoc.Id, newer.Id, holdDoc.Id, holdHeldDoc.Id, holdNerDoc.Id, internalSource.Id);
    }

    [Fact]
    public async Task A_report_source_lists_its_held_then_flagged_live_documents_with_counts_only()
    {
        var seed = await SeedAsync();
        await using var factory = database.HeaderFactory();
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, "X" + seed.Code);

        var report = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.ReportSource}/pii-report", Ct);
        (report.GetProperty("applies").GetBoolean(), report.GetProperty("piiMode").GetString(), report.GetProperty("truncated").GetBoolean())
            .ShouldBe((true, "report", false));
        var documents = report.GetProperty("documents").EnumerateArray().ToList();
        // Held first (by title), then the live flagged page; the clean live set itself is never listed.
        documents.Select(d => (d.GetProperty("documentId").GetGuid(), d.GetProperty("state").GetString(), d.GetProperty("previousVersionLive").GetBoolean()))
            .ShouldBe([(seed.Held, "held", false), (seed.Clean, "held", true), (seed.Flagged, "live", false)]);
        documents[1].GetProperty("counts").EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())).ShouldBe([("personnummer", 1)]);
        documents[1].GetProperty("typesFired").EnumerateArray().Select(t => t.GetString()).ShouldBe(["personnummer"]);
        var document = documents[2];
        document.GetProperty("title").GetString().ShouldBe("kontakt");
        document.GetProperty("counts").EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())).ShouldBe([("email", 3), ("emailExternal", 2), ("phone", 1)]);
        document.GetProperty("rulesFired").GetInt32().ShouldBe(1);
        // The types the worker stored as fired (#217): the external address fired; own-domain e-mail and the phone did not.
        document.GetProperty("typesFired").EnumerateArray().Select(t => t.GetString()).ShouldBe(["emailExternal"]);
        // Numbers and type names only: the stored JSON had no values, and nothing in the answer is one.
        document.EnumerateObject().Select(p => p.Name).ShouldBe(
            ["documentId", "title", "url", "displayName", "state", "previousVersionLive", "counts", "rulesFired", "typesFired", "liveAt", "lastFlaggedAt", "lastFlaggedRunId",
                "piiClearedAt", "flagged", "nerPending", "piiDecision", "piiDecidedAt", "piiDecidedBy", "piiDecidedByName", "piiFalsePositiveTypes", "canonicalUrl"],
            ignoreOrder: true);
        // A crawled page's canonical identity, which the reject dialog's exclude offer matches it by.
        document.GetProperty("canonicalUrl").GetString().ShouldBe(document.GetProperty("url").GetString());
        document.GetProperty("lastFlaggedRunId").GetGuid().ShouldBe(seed.FlagRun);
        document.GetProperty("lastFlaggedAt").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddDays(-1));
        document.GetProperty("piiClearedAt").ValueKind.ShouldBe(JsonValueKind.Null);

        // B-63: a cleared document says when it was cleared, so the page shows it cleared and offers no Clear.
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Documents.Where(d => d.Id == seed.Flagged).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiClearedAt, DateTimeOffset.UtcNow).SetProperty(d => d.PiiClearedBy, "anna"), Ct);
        }

        var after = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.ReportSource}/pii-report", Ct);
        after.GetProperty("documents").EnumerateArray().Single(d => d.GetProperty("documentId").GetGuid() == seed.Flagged)
            .GetProperty("piiClearedAt").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-5));

        // A source outside a public collection: the report does not apply.
        var outside = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Internal}/pii-report", Ct);
        (outside.GetProperty("applies").GetBoolean(), outside.GetProperty("collectionClassification").GetString(), outside.GetProperty("documents").GetArrayLength())
            .ShouldBe((false, "internal", 0));

        // Another department's admin does not see the source at all.
        (await stranger.GetAsync($"/api/sources/{seed.ReportSource}/pii-report", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_hold_source_lists_its_held_documents_with_the_decision_and_not_reviewed_keeps_those_waiting_for_a_person()
    {
        var seed = await SeedAsync();
        await using var factory = database.HeaderFactory();
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.Code);
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            // Under hold a live flagged set is a cleared one: here a false positive on the phone numbers.
            string[] wrong = [PiiTypes.Phone];
            var at = DateTimeOffset.UtcNow;
            await db.Documents.Where(d => d.Id == seed.HoldLive).ExecuteUpdateAsync(u => u.SetProperty(d => d.PiiClearedAt, at).SetProperty(d => d.PiiClearedBy, "anna")
                .SetProperty(d => d.PiiDecision, PiiDecisions.FalsePositive).SetProperty(d => d.PiiDecidedAt, at).SetProperty(d => d.PiiDecidedBy, "anna")
                .SetProperty(d => d.PiiFalsePositiveTypes, wrong), Ct);
            db.AuditLog.Add(new AuditLogEntry
            {
                Timestamp = at, Actor = "anna", ActorName = "Anna Andersson", Action = DocumentEndpoints.PiiClearAction, EntityType = "document",
                EntityId = seed.HoldLive.ToString(), Service = "kalla-admin",
            });
            await db.SaveChangesAsync(Ct);
        }

        var report = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.HoldSource}/pii-report", Ct);
        (report.GetProperty("applies").GetBoolean(), report.GetProperty("piiMode").GetString(), report.GetProperty("truncated").GetBoolean())
            .ShouldBe((true, "hold", false));
        var documents = report.GetProperty("documents").EnumerateArray().ToList();
        documents.Select(d => (d.GetProperty("documentId").GetGuid(), d.GetProperty("state").GetString(), d.GetProperty("flagged").GetBoolean(),
                d.GetProperty("nerPending").GetBoolean(), d.GetProperty("piiDecision").GetString()))
            .ShouldBe([(seed.HoldHeld, "held", true, false, null), (seed.HoldNer, "held", false, true, null), (seed.HoldLive, "live", true, false, "false_positive")]);
        var decided = documents[2];
        // The held sets are the documents' current ones: no earlier version is served.
        documents.ShouldAllBe(d => !d.GetProperty("previousVersionLive").GetBoolean());
        decided.GetProperty("piiDecidedBy").GetString().ShouldBe("anna");
        decided.GetProperty("piiDecidedByName").GetString().ShouldBe("Anna Andersson", "the name from the document's audit entry");
        decided.GetProperty("piiDecidedAt").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-5));
        decided.GetProperty("piiFalsePositiveTypes").EnumerateArray().Select(t => t.GetString()).ShouldBe(["phone"]);
        documents[0].GetProperty("typesFired").EnumerateArray().Select(t => t.GetString()).ShouldBe(["personnummer"]);

        // Not reviewed: a flagged set, held or live, with no current decision. The NER-pending set waits for the worker.
        var notReviewed = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.HoldSource}/pii-report?notReviewed=true", Ct);
        notReviewed.GetProperty("documents").EnumerateArray().Select(d => d.GetProperty("documentId").GetGuid()).ShouldBe([seed.HoldHeld]);

        // The report source's not-reviewed rows: its three flagged documents, none decided.
        var reportSource = await editor.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.ReportSource}/pii-report?notReviewed=true", Ct);
        reportSource.GetProperty("documents").EnumerateArray().Select(d => d.GetProperty("documentId").GetGuid()).ShouldBe([seed.Held, seed.Clean, seed.Flagged]);
    }

    [Fact]
    public void Counts_are_numbers_per_type_and_never_values()
    {
        var counts = PiiReportEndpoints.Counts(
            """{"personnummer":2,"name":4,"ner":"done","rules":2,"model":"kb-ner@1","typesFired":["name","personnummer","19121212-1212"]}""", out var rules, out var fired);
        counts.ShouldBe(new Dictionary<string, int> { ["personnummer"] = 2, ["name"] = 4 });
        rules.ShouldBe(2);
        fired.ShouldBe(["personnummer", "name"]); // known type names only, in PiiTypes order; anything else is dropped
        PiiReportEndpoints.Counts(null, out rules, out fired).ShouldBeEmpty();
        rules.ShouldBe(0);
        fired.ShouldBeEmpty();
    }
}
