using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Tools;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// B-88 (tools design §3.9, chat design §7.3): a chat turn of an assistant linking a know-how skill carries the served
/// version's body in the system message the FakeGateway receives, after the instructions, as <c>&lt;skill_content&gt;</c>.
/// </summary>
public sealed partial class ChatApiTests
{
    private const string SkillBody = "# Klarspråk\nSkriv korta meningar och förklara facktermer.";

    /// <summary>The chat host on a snapshot whose assistant links the skill <c>klarsprak</c>, served at 1.2.0; gateway requests recorded.</summary>
    private WebApplicationFactory<Program> SkillHost(ConcurrentQueue<RecordedRequest> calls)
    {
        var snapshot = Snapshot();
        var skill = Guid.NewGuid();
        var version = Guid.NewGuid();
        var assistant = snapshot.Assistants[db.AssistantId];
        snapshot = snapshot with
        {
            Assistants = new Dictionary<Guid, AssistantEntry>
            {
                [db.AssistantId] = assistant with { Published = assistant.Published! with { Skills = [new AssistantSkillLink(skill, [])] } },
            },
            ToolCatalog = ToolCatalog.Empty with
            {
                Skills = new Dictionary<Guid, SkillEntry> { [skill] = new(skill, "klarsprak", Classification.Public, version) },
                SkillVersions = new Dictionary<Guid, SkillVersionEntry> { [version] = new(version, skill, [], Label: "1.2.0", Instructions: SkillBody) },
            },
        };
        return db.ApiHost(snapshot).WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Roles", "knowledge,chat");
            web.ConfigureTestServices(services => services.UseGatewayCredentialCeiling().AddHttpClient(GatewayChatClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(db.Gateway.Server.CreateHandler(), calls)));
        });
    }

    private static JsonElement Last(JsonElement array) => array[array.GetArrayLength() - 1];

    [Fact]
    public async Task A_turn_of_an_assistant_linking_a_skill_carries_its_body_in_the_prompt()
    {
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = SkillHost(calls);
        using var client = Client(api, db.IntegrationKey);

        using var response = await Ask(client, "Behöver jag bygglov för en altan högre än 1,2 meter?");

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var answer = calls.Select(c => JsonDocument.Parse(c.Body).RootElement)
            .First(b => b.TryGetProperty("messages", out var m) && Last(m).GetProperty("content").GetString()!.StartsWith("<sources", StringComparison.Ordinal));
        var system = answer.GetProperty("messages")[0];
        system.GetProperty("role").GetString().ShouldBe("system");
        system.GetProperty("content").GetString()!
            .ShouldContain($"Var kortfattad.\n\n<skill_content name=\"klarsprak\">\n{SkillBody}\n</skill_content>\n\nAnvändarens språk: svenska.");
        // Skills are system text only: never in the user turn with the sources.
        Last(answer.GetProperty("messages")).GetProperty("content").GetString()!.ShouldNotContain("skill_content");
    }
}
