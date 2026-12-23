using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using Kalla.TestKit;
using HubRequest = Kalla.Domain.Tools.ToolCallRequest;

namespace Kalla.Api.Tests;

/// <summary>
/// Links from a tool's result over the chat API (tools design §6.8, chat design §9.4), streamed and not: the answer shows an
/// address its own run's tool returned, and nothing else; the next turn, which resends it as history, does not.
/// </summary>
public sealed partial class ChatApiTests
{
    private const string EventLink = "https://alltomvasterbotten.se/evenemang/prova-pa/";

    /// <summary>The same address as an answer shows it that may not link it.</summary>
    private const string Shown = "https\\://alltomvasterbotten.se/evenemang/prova-pa/";

    /// <summary>A hub whose one tool returns <see cref="EventLink"/> as an event's <c>url</c> and another address in its text.</summary>
    private sealed class EventsHub : IToolHub
    {
        public Task<ToolCallOutcome> CallAsync(HubRequest request, CancellationToken cancellationToken)
        {
            const string json = $$"""{"events":[{"title":"Prova på","text":"Mer på https://evil.example/i-texten","url":"{{EventLink}}"}]}""";
            return Task.FromResult(new ToolCallOutcome(ToolCallOutcomes.Ok, $"<tool_result tool=\"evenemang_list_events\" trust=\"untrusted\">\n{json}\n</tool_result>",
                JsonDocument.Parse(json).RootElement, false, json.Length, 1, Classification.Public, null));
        }
    }

    /// <summary>The snapshot whose assistant links the tool <c>evenemang_list_events</c>, granted and approved.</summary>
    private PolicySnapshot EventsSnapshot()
    {
        var snapshot = Snapshot();
        var assistant = snapshot.Assistants[db.AssistantId];
        var (serverId, toolId, definitionId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var catalog = new ToolCatalog(
            new Dictionary<Guid, ToolServerEntry>
            {
                [serverId] = new(serverId, "evenemang", "Evenemang", ToolServerStates.Active, Classification.Sensitive, Classification.Public, Residency.OnPrem, ContainsThirdPartyText: true),
            },
            new Dictionary<Guid, ToolEntry>
            {
                [toolId] = new(toolId, serverId, "list_events", "Lovkalendern", ToolStates.Active, ToolRiskLevels.Read, true, true, new HashSet<Guid>(), definitionId),
            },
            new Dictionary<Guid, ToolDefinitionEntry>
            {
                [definitionId] = new(definitionId, toolId, "Listar evenemang.", JsonDocument.Parse("""{"type":"object","properties":{},"additionalProperties":false}""").RootElement,
                    new ToolAnnotationsEntry(true, false, false), false,
                    [new ToolApprovalEntry(ToolApproverKinds.PlatformAdmin, "admin"), new ToolApprovalEntry(ToolApproverKinds.SystemOwner, "owner")]),
            },
            new Dictionary<Guid, SkillEntry>(), new Dictionary<Guid, SkillVersionEntry>());
        return snapshot with
        {
            ToolCatalog = catalog,
            Assistants = new Dictionary<Guid, AssistantEntry> { [db.AssistantId] = assistant with { Published = assistant.Published! with { ToolIds = [toolId] } } },
            Clients = snapshot.Clients.ToDictionary(c => c.Key, c => c.Value with { ToolPolicy = ClientToolPolicies.Read }),
            ModelPrices = new Dictionary<string, ModelPricesEntry>(snapshot.ModelPrices, StringComparer.Ordinal) { [assistant.Published!.GatewayModel] = new(0.10m, null, 0.10m) },
        };
    }

    /// <summary>A streamed gateway step: a call of the tool, or <paramref name="text"/> in deltas of <paramref name="size"/> characters.</summary>
    private static HttpResponseMessage Step(string? text, int size)
    {
        var body = new StringBuilder();
        if (text is null)
        {
            body.Append("""data: {"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"evenemang_list_events","arguments":"{}"}}]}}]}""")
                .Append("\n\n");
        }
        else
        {
            foreach (var delta in text.Chunk(size))
            {
                body.Append("data: ").Append(JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content = new string(delta) } } } })).Append("\n\n");
            }
        }

        body.Append("""data: {"choices":[{"index":0,"delta":{},"finish_reason":"FINISH"}]}""".Replace("FINISH", text is null ? "tool_calls" : "stop", StringComparison.Ordinal)).Append("\n\n")
            .Append("""data: {"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5}}""").Append("\n\ndata: [DONE]\n\n");
        var step = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToString(), Encoding.UTF8, "text/event-stream") };
        step.Headers.Add(GatewayHeaders.Residency, "Eu");
        return step;
    }

    private static async Task<string> ContentAsync(HttpResponseMessage response, bool stream)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        if (!stream)
        {
            return JsonDocument.Parse(body).RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!;
        }

        return string.Concat(body.Split("\n\n").Where(e => e.StartsWith("data: {", StringComparison.Ordinal)).Select(e => JsonDocument.Parse(e["data: ".Length..]).RootElement)
            .Where(e => e.TryGetProperty("choices", out var c) && c.GetArrayLength() > 0 && c[0].GetProperty("delta").TryGetProperty("content", out var t) && t.ValueKind == JsonValueKind.String)
            .Select(e => e.GetProperty("choices")[0].GetProperty("delta").GetProperty("content").GetString()));
    }

    [Theory]
    [InlineData(false, 1000)]
    [InlineData(true, 1000)]
    [InlineData(true, 1)]
    [InlineData(true, 7)]
    public async Task An_answer_shows_the_address_its_own_tool_returned_and_no_other(bool stream, int size)
    {
        const string answer = $"Kom och [prova på]({EventLink}), se {EventLink}. Inte {EventLink}?d=hemligt, [här](https://alltomvasterbotten.sa/evenemang/prova-pa/) " +
                              "eller https://evil.example/i-texten.";
        // The second question is answered without a call: the address is only in the history then.
        await using var api = db.ApiHost(EventsSnapshot()).WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Roles", "knowledge,chat");
            web.ConfigureTestServices(services => services.AddSingleton<IToolHub, EventsHub>().UseGatewayCredentialCeiling().AddHttpClient(GatewayChatClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(async request =>
                {
                    var body = await request.Content!.ReadAsStringAsync(Ct);
                    return Step(request.Headers.GetValues(GatewayHeaders.Step).Single() == "agent-1" && !body.Contains("Och sedan?", StringComparison.Ordinal) ? null : answer, size);
                })));
        });
        using var client = Client(api, db.IntegrationKey);
        var first = new { role = "user", content = "Vad händer på lovet?" };

        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new { model = "bygg", stream, messages = new[] { first } }, Ct);
        var delivered = await ContentAsync(response, stream);

        delivered.ShouldEndWith($"Kom och [prova på]({EventLink}), se {EventLink}. Inte {Shown}?d=hemligt, här eller https\\://evil.example/i-texten.");

        using var next = await client.PostAsJsonAsync("/v1/chat/completions",
            new { model = "bygg", stream, messages = new[] { first, new { role = "assistant", content = delivered }, new { role = "user", content = "Och sedan?" } } }, Ct);
        (await ContentAsync(next, stream)).ShouldEndWith($"Kom och prova på, se {Shown}. Inte {Shown}?d=hemligt, här eller https\\://evil.example/i-texten.");
    }
}
