using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Retrieval;
using Kalla.Domain.Tools;

namespace Kalla.Answering.Agent;

/// <summary>
/// A tool the agent loop can run (tools design §6.3): its definition as the model sees it, and the run. A run returns a
/// function that gives the <c>tool</c> message's text; the loop calls those in the model's call order once every call of the
/// step has finished (§6.6), so what depends on order (the run-wide source numbers of §6.8) is decided in that order even
/// when the calls ran in parallel. Arguments the tool cannot accept throw <see cref="AgentToolArgumentException"/>.
/// </summary>
public interface IAgentTool
{
    GatewayTool Definition { get; }

    Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct);

    /// <summary>
    /// One call with its id and run-wide index (tools design §6.11): a server tool passes them to the hub and reports the
    /// hub's outcome; a built-in runs <see cref="RunAsync"/> and is <c>ok</c> unless it throws.
    /// </summary>
    async Task<AgentToolRun> CallAsync(AgentToolCall call, CancellationToken ct) => new(await RunAsync(call.Arguments, ct));

    /// <summary>
    /// The status a client sees while the call runs (tools design §6.7): fixed per built-in, the approved title for a server
    /// tool; never arguments, queries or results. Null: <see cref="AgentLoop.DefaultStatus"/>.
    /// </summary>
    string? Status => null;
}

/// <summary>One call as the loop hands it to a tool: the model's call id, its index within the run (all steps) and the arguments.</summary>
public sealed record AgentToolCall(string Id, int Index, JsonElement Arguments);

/// <summary>
/// What a call came to: the function that gives the <c>tool</c> message's text (called in the model's call order, §6.6), the
/// outcome (<see cref="AgentCallOutcomes"/> or the hub's, §4.11) and, for a server tool, what <c>chat."ToolCalls"</c> records
/// of it (§6.11).
/// </summary>
public sealed record AgentToolRun(Func<string> Text, string Outcome = AgentCallOutcomes.Ok)
{
    public Guid? ToolServerId { get; init; }

    public Guid? ToolId { get; init; }

    public Guid? DefinitionId { get; init; }

    public Guid? SkillVersionId { get; init; }

    public int? DurationMs { get; init; }

    public int? ResultBytes { get; init; }

    /// <summary>The addresses of the result the answer may show (<see cref="ToolLinks"/>); none for a built-in tool or a failed call.</summary>
    public IReadOnlyList<string> Links { get; init; } = [];

    /// <summary>
    /// The tool capped its content itself before wrapping it (the hub's <c>&lt;tool_result&gt;</c>, <c>&lt;skill_file&gt;</c>;
    /// §4.8), so the loop leaves the text whole: a second cut would drop the closing tag.
    /// </summary>
    public bool Capped { get; init; }
}

/// <summary>
/// The tools of a run, step by step (tools design §5.2, §6.1 step 11): the list a step offers, decided from the state the step
/// starts with, and the end of a step, when the step's <c>load_skill</c> calls take effect (§3.8: from the next call).
/// </summary>
public interface IAgentToolSet
{
    IReadOnlyList<IAgentTool> ForStep();

    void StepEnded();
}

/// <summary>The same tools on every step (a run without skills to load).</summary>
public sealed class FixedToolSet(IReadOnlyList<IAgentTool> tools) : IAgentToolSet
{
    public IReadOnlyList<IAgentTool> ForStep() => tools;

    public void StepEnded()
    {
    }
}

/// <summary>Arguments a tool refuses (tools design §4.11 <c>invalid_arguments</c>); the message goes to the model as written.</summary>
public sealed class AgentToolArgumentException(string message) : Exception(message);

/// <summary>The fixed texts the model gets for a call that did not run as asked (tools design §4.11, §6.5, §6.6, §6.10).</summary>
public static class AgentToolTexts
{
    /// <summary>A call beyond the run's remaining call budget (§6.6).</summary>
    public const string LimitReached = "Gränsen för verktygsanrop är nådd.";

    /// <summary>The third identical call (§6.10).</summary>
    public const string Repeated = "Samma anrop har redan gjorts; använd tidigare resultat.";

    /// <summary>A tool that is not offered in this step (§4.11 <c>denied</c>).</summary>
    public const string Denied = "Verktyget är inte tillgängligt.";

    /// <summary>A call that failed for a reason of ours or of the system it reaches (§4.11 <c>unavailable</c>).</summary>
    public const string Unavailable = "Verktyget är inte tillgängligt just nu.";

    /// <summary>Arguments that are not a JSON object (§6.7).</summary>
    public const string InvalidJson = "Argumenten måste vara ett JSON-objekt.";

    /// <summary>Arguments over 8 KiB (§6.7).</summary>
    public const string TooLarge = "Argumenten är för stora (högst 8 KiB).";

    /// <summary>A call without a function name.</summary>
    public const string MissingName = "Anropet saknar verktygets namn.";

    /// <summary>An older tool result replaced to keep the prompt within the context (§6.9).</summary>
    public const string Omitted = "[tidigare resultat utelämnat för att spara plats]";

    /// <summary>The marker of a result cut at <c>Tools:MaxResultChars</c> (§4.8).</summary>
    public const string Cut = "[…resultatet avkortat…]";
}

/// <summary>
/// <c>current_date</c> (tools design §6.3): today's date, weekday, ISO week and time in Stockholm, whether today is a working
/// day (<see cref="SwedishCalendar"/>), and with <c>add_working_days</c> (−60..250) the date that many working days away.
/// </summary>
public sealed class CurrentDateTool(TimeProvider time) : IAgentTool
{
    private const int MinDays = -60;
    private const int MaxDays = 250;

    private static readonly string[] Weekdays = ["söndag", "måndag", "tisdag", "onsdag", "torsdag", "fredag", "lördag"];

    public string Status => "Kontrollerar datumet …";

    public GatewayTool Definition { get; } = new(BuiltInToolNames.CurrentDate,
        "Ger dagens datum, veckodag, veckonummer och klockslag i Sverige och om dagen är en arbetsdag. Med add_working_days: datumet " +
        "så många arbetsdagar fram (eller bakåt), utan helger och svenska helgdagar.",
        Schema("""{"type":"object","properties":{"add_working_days":{"type":"integer","minimum":-60,"maximum":250,"description":"Antal arbetsdagar att lägga till (negativt: bakåt)."}},"additionalProperties":false}"""));

    public Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
    {
        int? add = null;
        foreach (var member in arguments.EnumerateObject())
        {
            if (member.Name != "add_working_days")
            {
                throw new AgentToolArgumentException($"Okänt argument: {Short(member.Name)}.");
            }

            if (member.Value.ValueKind != JsonValueKind.Number || !member.Value.TryGetInt32(out var days) || days is < MinDays or > MaxDays)
            {
                throw new AgentToolArgumentException($"add_working_days måste vara ett heltal mellan {MinDays} och {MaxDays}.");
            }

            add = days;
        }

        var text = Result(time.GetUtcNow(), add);
        return Task.FromResult<Func<string>>(() => text);
    }

    /// <summary>The result object of §6.3 at <paramref name="now"/>, compact JSON; <c>result_date</c> only with <paramref name="addWorkingDays"/>.</summary>
    public static string Result(DateTimeOffset now, int? addWorkingDays)
    {
        var local = TimeZoneInfo.ConvertTime(now, StockholmTime.Zone);
        var today = DateOnly.FromDateTime(local.DateTime);
        var json = new JsonObject
        {
            ["date"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["weekday"] = Weekdays[(int)today.DayOfWeek],
            ["iso_week"] = ISOWeek.GetWeekOfYear(local.DateTime),
            ["time"] = local.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["time_zone"] = "Europe/Stockholm",
            ["is_working_day"] = SwedishCalendar.IsWorkingDay(today),
        };
        if (addWorkingDays is { } days)
        {
            json["result_date"] = SwedishCalendar.AddWorkingDays(today, days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return json.ToJsonString();
    }

    internal static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    internal static string Short(string text) => text.Length > 40 ? text[..40] + "…" : text;
}

/// <summary>
/// <c>search_knowledge</c> (tools design §6.3, §6.8): a search of the assistant's knowledge bases as the RAG path searches
/// (hybrid, sections expanded, degraded allowed, the run id as <c>x-fors-run-id</c>), narrowed to the asked knowledge bases
/// (slugs of the assistant's scope), <c>top_k</c> 1–10 (default 6), document types and a modified-after date. The result is a
/// <c>&lt;sources&gt;</c> block with run-wide numbers (<see cref="RunSources"/>), at most 4,000 estimated tokens.
/// </summary>
public sealed class SearchKnowledgeTool : IAgentTool
{
    /// <summary>The longest query (§6.3).</summary>
    public const int MaxQueryChars = 2_000;

    /// <summary>The default and the largest <c>top_k</c>.</summary>
    public const int DefaultTopK = 6;

    public const int MaxTopK = 10;

    /// <summary>A result's estimated tokens at most (§6.3, §6.9).</summary>
    public const int MaxResultTokens = 4_000;

    private readonly Func<RetrievalRequest, CancellationToken, Task<RetrievalResult>> _retrieve;
    private readonly RunSources _sources;
    private readonly IReadOnlyDictionary<string, Guid> _collections;
    private readonly Guid _assistantId;
    private readonly Guid _runId;

    /// <param name="retrieve">The search as the caller is allowed it (the knowledge role in process, its usage recorded).</param>
    /// <param name="sources">The run's numbering.</param>
    /// <param name="collections">The assistant's live knowledge bases by slug: the <c>collections</c> enum.</param>
    /// <param name="assistantId">The assistant whose published knowledge bases are searched.</param>
    /// <param name="runId">The run (the message id), sent as <c>x-fors-run-id</c>.</param>
    public SearchKnowledgeTool(Func<RetrievalRequest, CancellationToken, Task<RetrievalResult>> retrieve, RunSources sources,
        IReadOnlyDictionary<string, Guid> collections, Guid assistantId, Guid runId)
    {
        ArgumentNullException.ThrowIfNull(retrieve);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(collections);
        (_retrieve, _sources, _collections, _assistantId, _runId) = (retrieve, sources, collections, assistantId, runId);
        var properties = new JsonObject
        {
            ["query"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = MaxQueryChars, ["description"] = "Vad du söker, med egna ord." },
        };
        if (collections.Count > 0)
        {
            properties["collections"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. collections.Keys.Order(StringComparer.Ordinal).Select(s => (JsonNode)s)]) },
                ["description"] = "Sök bara i dessa kunskapsbanker (utelämna: alla).",
            };
        }

        properties["top_k"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = MaxTopK, ["description"] = "Antal träffar (standard 6)." };
        properties["document_types"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Bara dessa dokumenttyper." };
        properties["modified_after"] = new JsonObject { ["type"] = "string", ["format"] = "date", ["description"] = "Bara dokument ändrade efter detta datum (ÅÅÅÅ-MM-DD)." };
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray("query"), ["additionalProperties"] = false };
        Definition = new GatewayTool(BuiltInToolNames.SearchKnowledge,
            "Söker i kommunens kunskapsbank och ger utdrag ur dokument med källnummer. Sök igen med andra ord om underlaget inte räcker.",
            CurrentDateTool.Schema(schema.ToJsonString()));
    }

    public GatewayTool Definition { get; }

    public string Status => "Söker i kunskapsbanken …";

    /// <summary>
    /// The request's <c>kalla.topics</c> (chat design §3.8), passed to every search as the prefetch passes them: a request narrows
    /// the assistant's links and never widens them (Decisions "Topics per request"). Null: none asked.
    /// </summary>
    public IReadOnlyList<string>? Topics { get; init; }

    /// <summary>
    /// The search and its block. A search that is refused or fails throws (<see cref="RetrievalDeniedException"/> and the
    /// rest), so the loop answers the call <c>unavailable</c>, never <c>ok</c>.
    /// </summary>
    public async Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
    {
        var request = Parse(arguments);
        var result = await _retrieve(request, ct);
        return () => _sources.Add(result, MaxResultTokens * PromptBuilder.CharsPerToken);
    }

    private RetrievalRequest Parse(JsonElement arguments)
    {
        string? query = null;
        List<Guid>? collections = null;
        var topK = DefaultTopK;
        List<string>? documentTypes = null;
        DateTimeOffset? modifiedAfter = null;
        foreach (var member in arguments.EnumerateObject())
        {
            var value = member.Value;
            switch (member.Name)
            {
                case "query" when value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 and <= MaxQueryChars } q:
                    query = q;
                    break;
                case "query":
                    throw new AgentToolArgumentException($"query måste vara en text på 1–{MaxQueryChars} tecken.");
                case "collections" when value.ValueKind == JsonValueKind.Array:
                    collections = [];
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String || !_collections.TryGetValue(item.GetString()!, out var id))
                        {
                            throw new AgentToolArgumentException("collections får bara innehålla kunskapsbankerna i verktygets lista.");
                        }

                        if (!collections.Contains(id))
                        {
                            collections.Add(id);
                        }
                    }

                    break;
                case "top_k" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var k) && k is >= 1 and <= MaxTopK:
                    topK = k;
                    break;
                case "top_k":
                    throw new AgentToolArgumentException($"top_k måste vara ett heltal mellan 1 och {MaxTopK}.");
                case "document_types" when value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(t => t.ValueKind == JsonValueKind.String):
                    documentTypes = [.. value.EnumerateArray().Select(t => t.GetString()!).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Take(20)];
                    break;
                case "modified_after" when value.ValueKind == JsonValueKind.String &&
                                           DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date):
                    modifiedAfter = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                    break;
                case "collections" or "document_types" or "modified_after":
                    throw new AgentToolArgumentException($"{member.Name} har fel format.");
                default:
                    throw new AgentToolArgumentException($"Okänt argument: {CurrentDateTool.Short(member.Name)}.");
            }
        }

        if (query is null)
        {
            throw new AgentToolArgumentException("query saknas.");
        }

        var filters = documentTypes is { Count: > 0 } || modifiedAfter is not null ? new RetrievalFilters(DocumentTypes: documentTypes, ModifiedAfter: modifiedAfter) : null;
        return new RetrievalRequest(query, _assistantId, collections is { Count: > 0 } ? collections : null, topK, RetrievalMode.Hybrid, filters, ExpandMode.Section,
            RetrievalPurpose.Chat, AllowDegraded: true, RunId: _runId, Topics: Topics is { Count: > 0 } ? Topics : null);
    }
}
