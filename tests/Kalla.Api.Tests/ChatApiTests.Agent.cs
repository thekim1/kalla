using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering.Chat;
using Kalla.Domain.Access;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// B-92 (tools design §6.1, §6.2, §6.4): a turn of an assistant that uses tools (a tool linked directly) answers through the
/// agent loop: the prefetch's sources in the first prompt under the agent frame, the built-ins offered, each step as
/// <c>x-fors-step: agent-{n}</c> with the message id as run id, and the final text through the RAG answer's path.
/// </summary>
public sealed partial class ChatApiTests
{
    /// <summary>The chat host on a snapshot whose assistant links a tool directly (so it uses tools) and whose model has a price.</summary>
    private WebApplicationFactory<Program> AgentHost(ConcurrentQueue<RecordedRequest> calls)
    {
        var snapshot = Snapshot();
        var assistant = snapshot.Assistants[db.AssistantId];
        snapshot = snapshot with
        {
            Assistants = new Dictionary<Guid, AssistantEntry>
            {
                [db.AssistantId] = assistant with { Published = assistant.Published! with { ToolIds = [Guid.NewGuid()] } },
            },
            ModelPrices = new Dictionary<string, ModelPricesEntry>(snapshot.ModelPrices, StringComparer.Ordinal)
            {
                [assistant.Published!.GatewayModel] = new(0.10m, null, 0.10m),
            },
        };
        return db.ApiHost(snapshot).WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Roles", "knowledge,chat");
            web.ConfigureTestServices(services => services.UseGatewayCredentialCeiling().AddHttpClient(GatewayChatClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(db.Gateway.Server.CreateHandler(), calls)));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_turn_of_an_assistant_that_uses_tools_runs_the_agent_loop(bool stream)
    {
        var calls = new ConcurrentQueue<RecordedRequest>();
        await using var api = AgentHost(calls);
        using var client = Client(api, db.IntegrationKey);

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new
        {
            model = "bygg", stream, messages = new[] { new { role = "user", content = "Vilket datum är det idag? Behöver jag bygglov för en altan? fake-tools:steps-2" } },
        }, Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        var steps = calls.Where(c => c.Header(GatewayHeaders.Step)?.StartsWith("agent-", StringComparison.Ordinal) == true).ToList();
        steps.Select(c => c.Header(GatewayHeaders.Step)).ShouldBe(["agent-1", "agent-2", "agent-3"]);
        steps.Select(c => c.Header(GatewayHeaders.RunId)).Distinct().Count().ShouldBe(1);
        calls.ShouldNotContain(c => c.Header(GatewayHeaders.Step) == GatewayChatClient.AnswerStep);

        var first = JsonDocument.Parse(steps[0].Body).RootElement;
        first.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString())
            .ShouldBe([BuiltInToolNames.CurrentDate, BuiltInToolNames.SearchKnowledge]);
        var messages = first.GetProperty("messages");
        messages[0].GetProperty("content").GetString()!.ShouldStartWith("Du är ");
        messages[0].GetProperty("content").GetString()!.ShouldContain("Var kortfattad.");
        messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!.ShouldStartWith("<sources");
        // "steps-2" calls the tools without required arguments (current_date) twice, then answers.
        var last = JsonDocument.Parse(steps[2].Body).RootElement.GetProperty("messages");
        last.EnumerateArray().Count(m => m.GetProperty("role").GetString() == "tool").ShouldBe(2);
        last.EnumerateArray().First(m => m.GetProperty("role").GetString() == "tool").GetProperty("content").GetString()!.ShouldContain("\"time_zone\":\"Europe/Stockholm\"");
        text.ShouldContain("Scripted answer after 2 tool steps.");
    }
}
