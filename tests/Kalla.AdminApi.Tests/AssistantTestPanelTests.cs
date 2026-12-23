extern alias fakegateway;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using FakeGatewayProgram = fakegateway::Program;
using Kalla.AdminApi.Assistants;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The test panel (admin design §4.9): the draft is answered through Kalla.Answering's chat pipeline on FakeGateway,
/// over a collection that is not published; raw and delivered answers, candidates and the gateway call are shown;
/// nothing is stored.
/// </summary>
[Collection(AdminDatabaseGroup2.Name)]
public sealed class AssistantTestPanelTests(AdminDatabaseFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The rerank calls the panel sent (B-16), on the rerankers' gateway client.</summary>
    private int _rerankCalls;

    /// <summary>The panel's chat calls to the gateway, in order (B-32: their bodies are what the answer model was sent).</summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<RecordedRequest> _chatCalls = new();

    private WebApplicationFactory<Program> Admin(WebApplicationFactory<FakeGatewayProgram> gateway, Kalla.Domain.Tools.IToolHub? hub = null) =>
        database.HeaderFactory().AdminWith(gateway, [GatewayQueryEmbedder.HttpClientName], services =>
        {
            if (hub is not null)
            {
                services.AddSingleton(hub);
            }

            services.AddHttpClient(GatewayChatClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(gateway.Server.CreateHandler(), _chatCalls));
            services.AddHttpClient(Kalla.Retrieval.ChatModelReranker.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new CountingHandler(gateway.Server.CreateHandler(), counted: () => Interlocked.Increment(ref _rerankCalls)));
        });

    [Fact]
    public async Task The_draft_is_answered_over_an_unpublished_collection_and_nothing_is_stored()
    {
        var code = "P" + Random.Shared.Next(100_000, 999_999);
        var word = "tp" + code.ToLowerInvariant() + "kompost";
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Panel " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompost " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var assistant = new Assistant
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompostguiden " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var draft = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "fors/chat-eu", SystemPrompt = "Svara kort.", CollectionLinks = [CollectionLink.Whole(collection.Id)],
            // B-16: set to rerank with the gateway on a platform without a rerank model (the usual setup): plain retrieval.
            QuerySteps = """{"retrieval": {"rerank": "gateway"}}""",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "panel-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Internal, PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, collection, assistant, pipeline, source);
        await db.SaveChangesAsync(Ct);
        db.Add(draft);
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, draft.Id), Ct);
        var document = await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = collection.Id, EmbeddingProfileId = profile, SourceId = source.Id, Classification = Classification.Internal, Title = "Kompostering",
            Url = $"https://www.umea.se/{code}/kompost",
        }, [new FixtureChunk($"Så komposterar du {word} hemma i Umeå.") { HeadingPath = "Avfall › Kompost" }], Ct);

        await using var gateway = AdminGateway.Create();
        await using var factory = Admin(gateway);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        using var stranger = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, "X" + code);
        var path = $"/api/assistants/{assistant.Id}/test";
        var auditBefore = await db.AuditLog.AsNoTracking().CountAsync(Ct);

        using (var response = await editor.PostAsJsonAsync(path, new { question = $"Hur gör jag med {word}?" }, Ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            (result.GetProperty("target").GetString(), result.GetProperty("versionNumber").GetInt32()).ShouldBe(("Draft", 1));
            // Rerank fully unconfigured (B-16): no rerank call and no rerank_unavailable (this fixture's 8-dimension profile
            // degrades the embedding, which is not the rerank's).
            result.GetProperty("retrieval").GetProperty("degraded").GetString().ShouldNotBe("rerank_unavailable");
            _rerankCalls.ShouldBe(0);
            var searched = result.GetProperty("retrieval").GetProperty("collections").EnumerateArray().ShouldHaveSingleItem();
            (searched.GetProperty("id").GetGuid(), searched.GetProperty("published").GetBoolean()).ShouldBe((collection.Id, false));
            var candidate = result.GetProperty("retrieval").GetProperty("candidates").EnumerateArray().ShouldHaveSingleItem();
            (candidate.GetProperty("documentId").GetGuid(), candidate.GetProperty("title").GetString()).ShouldBe((document.Id, "Kompostering"));
            var answer = result.GetProperty("answer");
            answer.GetProperty("outcome").GetString().ShouldBe("answered");
            answer.GetProperty("raw").GetString().ShouldNotBeNullOrWhiteSpace();
            answer.GetProperty("delivered").GetString().ShouldNotBeNullOrWhiteSpace();
            var call = result.GetProperty("gateway");
            (call.GetProperty("model").GetString(), call.GetProperty("residency").GetString()).ShouldBe(("fors/chat-eu", "Eu"));
            call.GetProperty("inputTokens").GetInt32().ShouldBeGreaterThan(0);
            // B-31: the model's limit is unknown here, so max_tokens was left out and the provider's default applied.
            call.GetProperty("maxTokens").ValueKind.ShouldBe(JsonValueKind.Null);
            (call.GetProperty("maxTokensSource").GetString(), call.GetProperty("finishReason").GetString()).ShouldBe(("provider", "stop"));
        }

        // With the model's limits on its mirror row: its output limit (less the prompt within the window) is sent.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO config."GatewayModels" ("Name", "Kind", "ModelKind", "Residencies", "Source", "SupportsTools", "SupportsToolsSource", "ContextWindow", "MaxOutputTokens")
            VALUES ('fors/chat-eu', 'model', 'chat', ARRAY['Eu']::varchar(10)[], 'catalog', false, 'manual', 32768, 2000)
            ON CONFLICT ("Name") DO UPDATE SET "ContextWindow" = 32768, "MaxOutputTokens" = 2000
            """, Ct);
        try
        {
            using var limited = await editor.PostAsJsonAsync(path, new { question = $"Hur gör jag med {word}?" }, Ct);
            limited.StatusCode.ShouldBe(HttpStatusCode.OK, await limited.Content.ReadAsStringAsync(Ct));
            var call = (await limited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("gateway");
            (call.GetProperty("maxTokens").GetInt32(), call.GetProperty("maxTokensSource").GetString()).ShouldBe((2000, "model"));
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""UPDATE config."GatewayModels" SET "ContextWindow" = NULL, "MaxOutputTokens" = NULL WHERE "Name" = 'fors/chat-eu'""", Ct);
        }

        (await editor.PostAsJsonAsync(path, new { question = word, target = "Published" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        // #283: Edit or EditSkills; a skill editor runs the test panel too.
        using (var skills = await AdminDatabaseFixture.UserAsync(factory, RagRoles.SkillEditor, code))
        {
            (await skills.PostAsJsonAsync(path, new { question = $"Hur gör jag med {word}?" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        (await stranger.PostAsJsonAsync(path, new { question = word }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await db.AuditLog.AsNoTracking().CountAsync(Ct)).ShouldBe(auditBefore);
        (await db.Conversations.AsNoTracking().CountAsync(c => c.AssistantId == assistant.Id, Ct)).ShouldBe(0);

        // B-32: the platform's prompt texts apply to the test panel at once (chat §7.3): an edited identity line is what the model gets.
        using (var platform = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin))
        {
            var chat = await (await platform.GetAsync("/api/settings/chat", Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
            var original = System.Text.Json.Nodes.JsonNode.Parse(chat.GetProperty("value").GetRawText())!.AsObject();
            var edited = original.DeepClone().AsObject();
            edited["prompts"] = new System.Text.Json.Nodes.JsonObject { ["identity"] = "Hej, här svarar {assistant} i testpanelen." };
            using var saved = await platform.PutAsJsonAsync("/api/settings/chat", new { value = edited, version = chat.GetProperty("version").GetString() }, Ct);
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
            try
            {
                _chatCalls.Clear();
                using var answered = await editor.PostAsJsonAsync(path, new { question = $"Hur gör jag med {word}?" }, Ct);
                answered.StatusCode.ShouldBe(HttpStatusCode.OK, await answered.Content.ReadAsStringAsync(Ct));
                var system = _chatCalls.Where(c => c.Body.Length > 0).Select(c => JsonDocument.Parse(c.Body).RootElement).Single(b => b.GetProperty("stream").ValueKind is JsonValueKind.False)
                    .GetProperty("messages")[0].GetProperty("content").GetString()!;
                system.ShouldStartWith($"Hej, här svarar {assistant.Name} i testpanelen.\n");
                system.ShouldContain(PromptTexts.Locked.Citation); // the locked lines stay
            }
            finally
            {
                var now = await (await platform.GetAsync("/api/settings/chat", Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
                using var restored = await platform.PutAsJsonAsync("/api/settings/chat", new { value = original, version = now.GetProperty("version").GetString() }, Ct);
                restored.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        }

    }

    [Fact]
    public async Task The_panel_includes_the_drafts_usable_skills_at_their_served_versions_and_shows_them()
    {
        // B-88 (tools design §3.9, admin design §4.9): the draft's skills of its own department reach the prompt as
        // <skill_content> after the instructions, in link order; another department's unshared skill does not.
        var code = "K" + Random.Shared.Next(100_000, 999_999);
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Panel " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var other = new Department { Id = Guid.CreateVersion7(), Name = "Annan " + code, CostCenterCode = "O" + code, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompost " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var assistant = new Assistant
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompostguiden " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "panel-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Internal, PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, other, collection, assistant, pipeline, source);
        await db.SaveChangesAsync(Ct);
        var word = "tp" + code.ToLowerInvariant() + "kompost";
        await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = collection.Id, EmbeddingProfileId = profile, SourceId = source.Id, Classification = Classification.Internal, Title = "Kompostering",
            Url = $"https://www.umea.se/{code}/kompost",
        }, [new FixtureChunk($"Så komposterar du {word} hemma i Umeå.") { HeadingPath = "Avfall › Kompost" }], Ct);
        var slug = "klarsprak-" + code.ToLowerInvariant();
        var own = await AssistantSkillLinkTests.SkillAsync(db, slug, department.Id, "# Klarspråk\nSkriv korta meningar.");
        var foreign = await AssistantSkillLinkTests.SkillAsync(db, "annan-" + code.ToLowerInvariant(), other.Id, "Annan förvaltnings kunskap.");
        var draft = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "fors/chat-eu", SystemPrompt = "Svara kort.", CollectionLinks = [CollectionLink.Whole(collection.Id)],
            Skills = [new SkillLink(foreign, []), new SkillLink(own, [])], CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(draft);
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, draft.Id), Ct);

        await using var gateway = AdminGateway.Create();
        await using var factory = Admin(gateway);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        _chatCalls.Clear();
        using var response = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test", new { question = $"Hur gör jag med {word}?" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var included = result.GetProperty("skills").EnumerateArray().ShouldHaveSingleItem();
        (included.GetProperty("id").GetGuid(), included.GetProperty("name").GetString(), included.GetProperty("version").GetString(),
            included.GetProperty("estimatedTokens").GetInt32()).ShouldBe((own, slug, "1.0.0", 11));
        result.GetProperty("usesTools").GetBoolean().ShouldBeFalse();
        var system = _chatCalls.Where(c => c.Body.Length > 0).Select(c => JsonDocument.Parse(c.Body).RootElement)
            .Last(b => b.GetProperty("stream").ValueKind is JsonValueKind.False).GetProperty("messages")[0].GetProperty("content").GetString()!;
        system.ShouldContain($"Svara kort.\n\n<skill_content name=\"{slug}\">\n# Klarspråk\nSkriv korta meningar.\n</skill_content>\n\nAnvändarens språk:");
        system.ShouldNotContain("Annan förvaltnings kunskap.");
    }

    [Fact]
    public async Task A_weak_question_to_a_fallback_draft_shows_the_caveat_line_and_an_asked_level_only_tightens_it()
    {
        // P1b item 40 (admin design §5.5.4): the panel runs the draft's general-knowledge level. Embeddings as the FakeGateway
        // makes them, so the vector side works and an unrelated question gets coverage Low.
        var code = "G" + Random.Shared.Next(100_000, 999_999);
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin),
            (text, dims) => fakegateway::Kalla.FakeGateway.FakeContent.Vector(text, dims));
        var profile = await writer.AddEmbeddingProfileAsync(1024, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        await db.EmbeddingProfiles.Where(p => p.Id == profile).ExecuteUpdateAsync(u => u.SetProperty(p => p.GatewayModel, "bge-m3"), Ct);
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Panel " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompost " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var assistant = new Assistant
        {
            Slug = "panel-" + code.ToLowerInvariant(), Name = "Kompostguiden " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var draft = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "fors/chat-eu", SystemPrompt = "Svara kort.", CollectionLinks = [CollectionLink.Whole(collection.Id)],
            QuerySteps = """{"answer":{"generalKnowledge":"fallback"}}""", NotFound = """{"links":[{"title":"Kontaktcenter","url":"https://www.umea.se/kontakt"}]}""",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "panel-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Internal, PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, collection, assistant, pipeline, source);
        await db.SaveChangesAsync(Ct);
        db.Add(draft);
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, draft.Id), Ct);
        await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = collection.Id, EmbeddingProfileId = profile, SourceId = source.Id, Classification = Classification.Internal, Title = "Kompostering",
            Url = $"https://www.umea.se/{code}/kompost",
        }, [new FixtureChunk("Så komposterar du matavfall hemma i Umeå. Kompostbehållaren ska vara isolerad.") { HeadingPath = "Avfall › Kompost" }], Ct);

        await using var gateway = AdminGateway.Create();
        await using var factory = Admin(gateway);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);

        using var weak = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test", new { question = "Hur långt är det till månen i kilometer?" }, Ct);
        weak.StatusCode.ShouldBe(HttpStatusCode.OK, await weak.Content.ReadAsStringAsync(Ct));
        var result = await weak.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var answer = result.GetProperty("answer");
        answer.GetProperty("outcome").GetString().ShouldBe("answered-general", result.GetProperty("retrieval").GetRawText());
        var delivered = answer.GetProperty("delivered").GetString()!;
        delivered.ShouldStartWith(FixedTexts.GeneralCaveatSv + "\n\n");
        delivered.ShouldEndWith("\n\n- [Kontaktcenter](https://www.umea.se/kontakt)");
        answer.GetProperty("raw").GetString()!.ShouldNotContain("sources"); // the fake echoes the user message: only the question was sent
        answer.GetProperty("citations").GetArrayLength().ShouldBe(0);
        result.GetProperty("gateway").GetProperty("inputTokens").GetInt32().ShouldBeGreaterThan(0);
        result.GetProperty("generalKnowledge").GetString().ShouldBe("fallback"); // nothing asked: the version's level

        // #726 (§4.9): an asked level only tightens the version's, as a chat request's kalla.general_knowledge does (chat §3.8).
        foreach (var (asked, outcome, effective) in new[] { ("open", "answered-general", "fallback"), ("supplement", "not-found", "supplement"), ("off", "not-found", "off") })
        {
            using var tested = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test",
                new { question = "Hur långt är det till månen i kilometer?", generalKnowledge = asked }, Ct);
            tested.StatusCode.ShouldBe(HttpStatusCode.OK, await tested.Content.ReadAsStringAsync(Ct));
            var body = await tested.Content.ReadFromJsonAsync<JsonElement>(Ct);
            (body.GetProperty("answer").GetProperty("outcome").GetString(), body.GetProperty("generalKnowledge").GetString()).ShouldBe((outcome, effective), asked);
        }

        foreach (var invalid in new[] { "loose", "Fallback", "" })
        {
            using var refused = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test",
                new { question = "Hur långt är det till månen i kilometer?", generalKnowledge = invalid }, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, invalid);
            (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("generalKnowledge", out _).ShouldBeTrue(invalid);
        }
    }

    [Fact]
    public async Task A_version_that_uses_tools_is_answered_by_the_agent_loop_and_its_calls_are_shown()
    {
        // B-94 (admin design §4.9; tools design §6): a draft with a tool linked directly runs the agent loop in the panel; the
        // response says so, names the skill inclusion, and lists each call with its outcome, arguments and the start of its result.
        await AskToolAssistantAsync(_ => AdminGateway.Create(), null, "fake-tools:steps-2", (result, feeTool) =>
        {
            result.GetProperty("usesTools").GetBoolean().ShouldBeTrue();
            result.GetProperty("skillInclusion").GetString().ShouldBe("static");
            // The server tool is offered and its call goes through the hub (no server answers here, so the hub's outcome is not ok,
            // but it is the hub's: a tool the run could not see would be denied by the loop); then current_date.
            var calls = result.GetProperty("toolCalls").EnumerateArray().ToList();
            calls.Select(c => c.GetProperty("tool").GetString()).ShouldBe([feeTool, Kalla.Domain.Tools.BuiltInToolNames.CurrentDate]);
            calls[0].GetProperty("state").GetString().ShouldNotBe(ToolCallOutcomes.Denied);
            (calls[1].GetProperty("state").GetString(), calls[1].GetProperty("arguments").GetString()).ShouldBe(("ok", "{}"));
            calls[1].GetProperty("resultExcerpt").GetString()!.ShouldContain("Europe/Stockholm");
            result.GetProperty("answer").GetProperty("delivered").GetString()!.ShouldEndWith(fakegateway::Kalla.FakeGateway.FakeChatScripts.ScriptedAnswer(2)); // after the caveat when the search was degraded
            var agentSteps = _chatCalls.Where(c => c.Header("x-fors-step")?.StartsWith("agent-", StringComparison.Ordinal) == true).ToList();
            agentSteps.Select(c => c.Header("x-fors-step")).ShouldBe(["agent-1", "agent-2", "agent-3"]);
            JsonDocument.Parse(agentSteps[0].Body).RootElement.GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("function").GetProperty("name").GetString()).ShouldContain(feeTool);
        });
    }

    [Fact]
    public async Task The_panel_shows_a_link_a_tool_returned_and_removes_any_other_as_chat_does()
    {
        // Tools design §6.8: the address in the result's url field passes as a link and bare; one with a query added and one from the
        // result's text do not. The model's own text beside it is unfiltered.
        const string link = "https://alltomvasterbotten.se/evenemang/prova-pa/";
        const string answer = $"Kom och [prova på]({link}), se {link} eller [här]({link}?d=hemligt) och [mer](https://evil.example/i-texten).";
        await AskToolAssistantAsync(tool => AdminGateway.Create(web => web.UseSetting($"{(fakegateway::Kalla.FakeGateway.FakeChatScripts.SectionName)}:links",
            JsonSerializer.Serialize(new object[] { new[] { new { name = tool, arguments = new { } } }, answer }))), new LinkHub(link), "fake-tools:links", (result, _) =>
        {
            result.GetProperty("toolCalls").EnumerateArray().ShouldHaveSingleItem().GetProperty("state").GetString().ShouldBe("ok");
            var shown = result.GetProperty("answer");
            shown.GetProperty("raw").GetString().ShouldBe(answer);
            shown.GetProperty("delivered").GetString()!.ShouldEndWith($"Kom och [prova på]({link}), se {link} eller här och mer.");
            shown.GetProperty("filtered").GetProperty("link").GetInt32().ShouldBe(2);
        });
    }

    /// <summary>A hub whose every call returns <paramref name="link"/> in the field <c>url</c> and another address in a text.</summary>
    private sealed class LinkHub(string link) : Kalla.Domain.Tools.IToolHub
    {
        public Task<Kalla.Domain.Tools.ToolCallOutcome> CallAsync(Kalla.Domain.Tools.ToolCallRequest request, CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(new { text = "Mer på https://evil.example/i-texten", url = link });
            return Task.FromResult(new Kalla.Domain.Tools.ToolCallOutcome(ToolCallOutcomes.Ok, $"<tool_result>\n{json}\n</tool_result>", JsonDocument.Parse(json).RootElement, false,
                json.Length, 1, Classification.Public, null));
        }
    }

    /// <summary>
    /// Asks the panel <paramref name="script"/>'s question of a draft with one linked server tool, over <paramref name="hub"/> (null:
    /// the admin's own) and the gateway made for the tool's model name, and hands the answer and that name to <paramref name="check"/>.
    /// </summary>
    private async Task AskToolAssistantAsync(Func<string, WebApplicationFactory<FakeGatewayProgram>> gatewayFor, Kalla.Domain.Tools.IToolHub? hub, string script,
        Action<JsonElement, string> check)
    {
        var code = "G" + Random.Shared.Next(100_000, 999_999);
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Agent " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "agent-" + code.ToLowerInvariant(), Name = "Bygglov " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var assistant = new Assistant
        {
            Slug = "agent-" + code.ToLowerInvariant(), Name = "Bygglovsguiden " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "agent-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Internal, PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        // The loop needs the model's price (tools design §6.5: an unknown price goes straight to the final step).
        const string model = "fors/chat-eu"; // one the FakeGateway serves; its mirror row gets a price for this test and is put back after
        db.AddRange(department, collection, assistant, pipeline, source);
        var row = await db.GatewayModels.SingleOrDefaultAsync(m => m.Name == model, Ct);
        (decimal?, decimal?, bool)? before = row is null ? null : (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools);
        if (row is null)
        {
            row = new GatewayModel { Name = model, Residencies = ["Eu"] };
            db.GatewayModels.Add(row);
        }

        (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools) = (0.10m, 0.10m, true);
        await db.SaveChangesAsync(Ct);
        // A real server tool: an approved read definition granted to the department, through the admin's hub; the panel's client
        // is the admin-console row, whose tool policy is read for this test and put back after (§4.9).
        var server = new ToolServer
        {
            Name = "Kommunen " + code, Slug = "a" + code.ToLowerInvariant(), Url = "https://kalla-mcp-kommun:8080/mcp", Clearance = Classification.Internal,
            ResultClassification = Classification.Public, Residency = "OnPrem", OwnerDepartmentId = department.Id, State = ToolServerStates.Active,
            ContainsThirdPartyText = false, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var fee = new Tool { ToolServerId = server.Id, Name = "calculate_fee", IsAllowed = true };
        db.AddRange(server, fee);
        await db.SaveChangesAsync(Ct);
        var definition = new ToolDefinition
        {
            ToolId = fee.Id, DefinitionHash = System.Security.Cryptography.SHA256.HashData(fee.Id.ToByteArray()), Description = "Beräknar en avgift.",
            InputSchema = """{"type":"object","properties":{},"additionalProperties":false}""", Annotations = """{"readOnlyHint":true,"openWorldHint":false}""",
            CapturedAt = DateTimeOffset.UtcNow,
        };
        db.Add(definition);
        await db.SaveChangesAsync(Ct);
        db.AddRange(
            new ToolApproval { ToolDefinitionId = definition.Id, ApproverKind = ToolApproverKinds.PlatformAdmin, Approver = "admin-" + code, ApprovedAt = DateTimeOffset.UtcNow },
            new ToolApproval { ToolDefinitionId = definition.Id, ApproverKind = ToolApproverKinds.SystemOwner, Approver = "owner-" + code, ApprovedAt = DateTimeOffset.UtcNow },
            new ToolDepartmentGrant { ToolId = fee.Id, DepartmentId = department.Id, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow });
        (fee.PinnedDefinitionId, fee.State) = (definition.Id, ToolStates.Active);
        var console = await db.Clients.SingleOrDefaultAsync(c => c.Kind == ClientKinds.Internal && c.Name == AdminTestPanel.ClientName && c.IsManagedByDeployment, Ct);
        var policyBefore = console?.ToolPolicy ?? Kalla.Domain.Tools.ClientToolPolicies.None;
        if (console is null)
        {
            console = new Client
            {
                Name = AdminTestPanel.ClientName, Kind = ClientKinds.Internal, ClassificationCeiling = Classification.Sensitive, IsManagedByDeployment = true,
                UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = "test",
            };
            db.Clients.Add(console);
        }

        console.ToolPolicy = Kalla.Domain.Tools.ClientToolPolicies.Read;
        await db.SaveChangesAsync(Ct);
        var feeTool = Kalla.Domain.Tools.ToolModelNames.For(server.Slug, fee.Name)!;
        try
        {
        var word = "ag" + code.ToLowerInvariant() + "altan";
        await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = collection.Id, EmbeddingProfileId = profile, SourceId = source.Id, Classification = Classification.Internal, Title = "Altaner",
            Url = $"https://www.umea.se/{code}/altan",
        }, [new FixtureChunk($"En {word} kräver ibland bygglov.") { HeadingPath = "Bygga › Altan" }], Ct);
        var draft = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = model, SystemPrompt = "Svara kort.", CollectionLinks = [CollectionLink.Whole(collection.Id)],
            Tools = [new ToolLink(fee.Id)], CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(draft);
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, draft.Id), Ct);

        await using var gateway = gatewayFor(feeTool);
        await using var factory = Admin(gateway, hub);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        _chatCalls.Clear();
        using var response = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test", new { question = $"Vilket datum är det, och behövs bygglov för en {word}? {script}" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        check(result, feeTool);
        }
        finally
        {
            // The server goes too: an active one (client credentials, the default) fails the tool-credentials readiness check of
            // every later host on the collection's database whose tool identity has no credential (#1398).
            server.State = ToolServerStates.Disabled;
            console.ToolPolicy = policyBefore;
            if (before is { } was)
            {
                (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools) = was;
            }
            else
            {
                db.GatewayModels.Remove(row);
            }

            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
