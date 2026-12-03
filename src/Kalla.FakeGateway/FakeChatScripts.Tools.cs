using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kalla.FakeGateway;

/// <summary>One step of the fake's answer to a request with <c>tools</c>: a text answer, or function calls.</summary>
public abstract record FakeToolStep
{
    public sealed record Text(string Answer) : FakeToolStep;

    /// <summary>
    /// Function calls, after <paramref name="Preface"/> when the step writes text before them and followed by
    /// <paramref name="After"/> when it writes text after them (null: none).
    /// </summary>
    public sealed record Calls(IReadOnlyList<FakeToolCall> Items, string? Preface = null, string? After = null) : FakeToolStep;
}

/// <summary>A function call the fake makes: its id, the tool's name and the arguments string, sent as written (valid JSON or not).</summary>
public sealed record FakeToolCall(string Id, string Name, string Arguments);

/// <summary>
/// Scripted tool modes (tools design §11.2): a chat call that offers <c>tools</c> is answered step by step, so agent-loop tests
/// are deterministic. Which step the fake is on comes from the request alone, never from state kept here: the number of
/// assistant messages with <c>tool_calls</c> after the last user message. Past a script's end its last step repeats. A step of
/// calls asked for with <c>tool_choice: "none"</c> (a loop's final step) is answered with <see cref="FinalAnswer"/> instead.
/// <para>The script is chosen by, in this order:</para>
/// <list type="number">
/// <item>the marker <c>fake-tools:&lt;name&gt;</c> in the last user message (<see cref="ToolMarker"/>): the configured script
/// <c>FakeGateway:ChatScripts:&lt;name&gt;</c>, else the built-in mode of that name (<see cref="BuiltIn"/>);</item>
/// <item>the configured script <c>FakeGateway:ChatScripts:&lt;family&gt;</c>, the family being <c>x-fors-step</c> without its
/// trailing <c>-&lt;n&gt;</c> (<c>admin-assistant-2</c> → <c>admin-assistant</c>), as the other steps' scripts are keyed;</item>
/// <item>otherwise the demo answer (<see cref="DemoStep"/>).</item>
/// </list>
/// <para>A configured script is one JSON array string, a step per item: a string is a text answer, an array is one step of
/// calls <c>{"name": "…", "arguments": …}</c> (arguments as a JSON value, or a string sent as it is, so invalid JSON can be
/// scripted), and an object <c>{"text": "…", "calls": [ … ]}</c> is a step that writes the text and then makes the calls
/// (with <c>"after": "…"</c> it writes that text after the calls; with <c>"final": true</c> it is played as written even when
/// asked with <c>tool_choice: "none"</c>, a model that calls anyway).
/// Example: <c>[[{"name":"get_overview","arguments":{}}],[{"name":"list_assistants","arguments":"{\"q\":"}],"Done."]</c>.</para>
/// </summary>
public sealed partial class FakeChatScripts
{
    /// <summary>The text of a scripted step after <paramref name="steps"/> steps of calls.</summary>
    public static string ScriptedAnswer(int steps) => $"Scripted answer after {steps} tool steps.";

    /// <summary>The text of a step of calls asked for with <c>tool_choice: "none"</c>.</summary>
    public static string FinalAnswer(int steps) => $"Scripted final answer after {steps} tool steps.";

    /// <summary>The name of the built-in <c>unknown-tool</c> mode's call.</summary>
    public const string UnknownToolName = "no_such_tool";

    /// <summary>The built-in <c>invalid-arguments</c> mode's arguments: not valid JSON.</summary>
    public const string InvalidArguments = """{"broken": """;

    /// <summary>The text of the built-in <c>propose</c> mode's step after its write call (the loop's final step).</summary>
    public const string ProposedAnswer = "I have proposed the change on a card. It is made only when you apply it.";

    /// <summary>
    /// The fake's step for a chat request, or null when it offers no <c>tools</c> (then the other scripts and the echo answer
    /// apply as before).
    /// </summary>
    public FakeToolStep? ToolStep(string? stepHeader, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body["tools"] is not JsonArray { Count: > 0 } offered)
        {
            return null;
        }

        var tools = offered.OfType<JsonObject>().Select(t => t["function"]).OfType<JsonObject>()
            .Select(f => new OfferedTool(f["name"]?.GetValue<string>() ?? "", f["parameters"]))
            .Where(t => t.Name.Length > 0).ToList();
        var turn = Turn.Of(body);
        var marker = ToolMarker().Match(turn.Question);
        List<JsonNode?>? script;
        if (marker.Success)
        {
            var name = marker.Groups[1].Value;
            script = Configured(name) ?? BuiltIn(name, tools, turn.Question);
            if (script is null)
            {
                return new FakeToolStep.Text($"FakeGateway has no tool script named '{name}'.");
            }
        }
        else
        {
            script = StepFamily(stepHeader) is { } family ? Configured(family) : null;
        }

        if (script is null)
        {
            return DemoStep(tools, turn);
        }

        var step = script.Count == 0 ? null : script[Math.Min(turn.StepsDone, script.Count - 1)];
        string? preface = null, after = null;
        var callsAnyway = false;
        if (step is JsonObject { } withText && withText["calls"] is JsonArray listed)
        {
            preface = withText["text"] is JsonValue t && t.TryGetValue<string>(out var written) ? written : null;
            after = withText["after"] is JsonValue a && a.TryGetValue<string>(out var later) ? later : null;
            callsAnyway = withText["final"] is JsonValue f && f.TryGetValue<bool>(out var anyway) && anyway;
            step = listed;
        }

        if (step is not JsonArray calls)
        {
            return new FakeToolStep.Text(step is JsonValue v && v.TryGetValue<string>(out var text) ? text : ScriptedAnswer(turn.StepsDone));
        }

        if (turn.ToolChoiceNone && !callsAnyway)
        {
            return new FakeToolStep.Text(FinalAnswer(turn.StepsDone));
        }

        return new FakeToolStep.Calls([.. calls.OfType<JsonObject>().Select((c, i) => new FakeToolCall(turn.CallId(i), c["name"]?.GetValue<string>() ?? "",
            c["arguments"] switch
            {
                JsonValue a when a.TryGetValue<string>(out var raw) => raw,
                null => "{}",
                var a => a.ToJsonString(),
            }))], preface, after);
    }

    /// <summary>
    /// The built-in modes, over the offered tools (a tool "without arguments" is one whose schema requires none; the first such,
    /// else the first offered, is the mode's tool; every call's arguments are <c>{}</c> unless named):
    /// <c>steps-N</c> (N 1–20): N steps of one call each, cycling through the tools without arguments, then text;
    /// <c>parallel-N</c> (N 1–8): one step of N calls cycling the same way, then text;
    /// <c>repeat</c>: the same call in three steps, then text; <c>always</c>: the same call in every step;
    /// <c>invalid-arguments</c>: one call with <see cref="InvalidArguments"/>, then text;
    /// <c>unknown-tool</c>: one call of <see cref="UnknownToolName"/>, then text;
    /// <c>propose</c> (admin design §18.11): one call of a write tool, then <see cref="ProposedAnswer"/>: the offered tool whose name
    /// is a word of the question, else the first offered one whose name does not start with a read verb (<c>get_</c>, <c>list_</c>,
    /// <c>explain_</c>, <c>search_</c>), with <c>{"id": …}</c> the first UUID of the question (<c>{}</c> without one), e.g.
    /// <c>fake-tools:propose pause_source 0190…</c>. Null for any other name.
    /// </summary>
    private static List<JsonNode?>? BuiltIn(string name, IReadOnlyList<OfferedTool> tools, string question)
    {
        var plain = tools.Where(t => !t.RequiresArguments).ToList();
        if (plain.Count == 0)
        {
            plain = [.. tools];
        }

        JsonNode Call(string tool, string arguments = "{}") => new JsonObject { ["name"] = tool, ["arguments"] = arguments };
        JsonNode Step(params JsonNode[] calls) => new JsonArray(calls);
        var first = plain.Count > 0 ? plain[0].Name : UnknownToolName;
        var count = CountSuffix().Match(name) is { Success: true } m ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return name switch
        {
            _ when name.StartsWith("steps-", StringComparison.Ordinal) && count is >= 1 and <= 20 =>
                [.. Enumerable.Range(0, count).Select(i => Step(Call(plain.Count > 0 ? plain[i % plain.Count].Name : first))), null],
            _ when name.StartsWith("parallel-", StringComparison.Ordinal) && count is >= 1 and <= 8 =>
                [Step([.. Enumerable.Range(0, count).Select(i => Call(plain.Count > 0 ? plain[i % plain.Count].Name : first))]), null],
            "repeat" => [Step(Call(first)), Step(Call(first)), Step(Call(first)), null],
            "always" => [Step(Call(first))],
            "invalid-arguments" => [Step(Call(first, InvalidArguments)), null],
            "unknown-tool" => [Step(Call(UnknownToolName)), null],
            "propose" => [Step(Call(ProposedTool(tools, question), Uuid().Match(question) is { Success: true } id ? new JsonObject { ["id"] = id.Value }.ToJsonString() : "{}")),
                ProposedAnswer],
            _ => null,
        };
    }

    /// <summary>The <c>propose</c> mode's tool: one named in the question, else the first offered tool that does not read.</summary>
    private static string ProposedTool(IReadOnlyList<OfferedTool> tools, string question)
    {
        var words = WordPattern().Matches(question).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        return tools.FirstOrDefault(t => words.Contains(t.Name))?.Name
               ?? tools.FirstOrDefault(t => !ReadVerb().IsMatch(t.Name))?.Name
               ?? UnknownToolName;
    }

    private List<JsonNode?>? Configured(string name)
    {
        var value = configuration[$"{SectionName}:{name}"];
        if (string.IsNullOrWhiteSpace(value) || !value.TrimStart().StartsWith('['))
        {
            return null;
        }

        return JsonNode.Parse(value) is JsonArray steps
            ? [.. steps.Select(s => s?.DeepClone())]
            : null;
    }

    private static string? StepFamily(string? stepHeader) =>
        string.IsNullOrEmpty(stepHeader) ? null : StepNumber().Replace(stepHeader, "");

    // ---- The demo answer: the fake's behaviour when no script is chosen, so a person can try an agent loop on the
    // ---- FakeGateway stack in a browser. Deliberately small and deterministic; not a model.

    /// <summary>
    /// The demo step. Once the turn holds a tool result, or on a <c>tool_choice: "none"</c> step, a short Markdown summary that
    /// names the tools used and links up to three <c>"route":"/…"</c> paths found in the results. Before that, one call with
    /// <c>{}</c> of a tool that requires no arguments, picked from the last user message: a question about attention, today or
    /// an overview (English or Swedish) → <c>get_overview</c>; about assistants → <c>list_assistants</c>; else a tool whose name
    /// (its verb left out) shares a word stem with the question; else, for a question about a sync, a run, a failure or an
    /// error, <c>get_overview</c> (Home lists the failing sources and runs); else the first such tool. With none, the summary.
    /// </summary>
    private static FakeToolStep DemoStep(IReadOnlyList<OfferedTool> tools, Turn turn)
    {
        if (turn.ToolResults.Count > 0 || turn.ToolChoiceNone)
        {
            return new FakeToolStep.Text(DemoSummary(turn));
        }

        var plain = tools.Where(t => !t.RequiresArguments).ToList();
        var question = turn.Question.ToLowerInvariant();
        string? Offered(string name) => plain.Any(t => t.Name == name) ? name : null;
        var pick = (OverviewWords().IsMatch(question) ? Offered("get_overview") : null)
                   ?? (question.Contains("assist", StringComparison.Ordinal) ? Offered("list_assistants") : null)
                   ?? plain.FirstOrDefault(t => NameStems(t.Name).Any(s => question.Contains(s, StringComparison.Ordinal)))?.Name
                   ?? (SyncWords().IsMatch(question) ? Offered("get_overview") : null)
                   ?? plain.FirstOrDefault()?.Name;
        return pick is null ? new FakeToolStep.Text(DemoSummary(turn)) : new FakeToolStep.Calls([new FakeToolCall(turn.CallId(0), pick, "{}")]);
    }

    /// <summary>The words of a tool name after its verb, each cut to its first five letters (<c>list_sources</c> → <c>sourc</c>).</summary>
    private static IEnumerable<string> NameStems(string name)
    {
        var parts = name.ToLowerInvariant().Split('_', '-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Skip(parts.Length > 1 && parts[0] is "get" or "list" or "find" or "search" or "read" or "show" ? 1 : 0)
            .Where(p => p.Length >= 4).Select(p => p.Length > 5 ? p[..5] : p);
    }

    private static string DemoSummary(Turn turn)
    {
        var used = turn.CalledTools.Distinct(StringComparer.Ordinal).ToList();
        // A route with the name written just before it ("name":"…","route":"/…") is linked by that name, else by its path.
        var routes = turn.ToolResults.SelectMany(r => RouteField().Matches(r).Select(m => (Route: m.Groups[2].Value, Name: LinkLabel(m.Groups[1].Value))))
            .DistinctBy(l => l.Route, StringComparer.Ordinal).Take(3).ToList();
        var lines = new List<string> { "**Summary** (FakeGateway demo answer)", "" };
        lines.Add(used.Count == 0 ? "- No tool was used." : "- Looked at: " + string.Join(", ", used.Select(u => $"`{u}`")) + ".");
        if (turn.ToolResults.Count > 0)
        {
            lines.Add($"- The results hold {turn.ToolResults.Sum(r => r.Length)} characters of data.");
        }

        if (routes.Count > 0)
        {
            lines.Add("");
            lines.AddRange(routes.Select(r => $"- [{(r.Name.Length > 0 ? r.Name : r.Route)}]({r.Route})"));
        }

        return string.Join('\n', lines);
    }

    private sealed record OfferedTool(string Name, JsonNode? Parameters)
    {
        public bool RequiresArguments => Parameters?["required"] is JsonArray { Count: > 0 };
    }

    /// <summary>What the request says about the turn: its question, the steps of calls so far and their results.</summary>
    private sealed record Turn(string Question, int UserMessages, int StepsDone, bool ToolChoiceNone, IReadOnlyList<string> CalledTools, IReadOnlyList<string> ToolResults)
    {
        /// <summary>A call id unique within the conversation and the same for the same request.</summary>
        public string CallId(int index) => $"call_{UserMessages}_{StepsDone}_{index}";

        public static Turn Of(JsonObject body)
        {
            var messages = body["messages"] is JsonArray a ? a.OfType<JsonObject>().ToList() : [];
            var lastUser = messages.FindLastIndex(m => Role(m) == "user");
            var since = messages.Skip(lastUser + 1).ToList();
            var steps = since.Where(m => Role(m) == "assistant" && m["tool_calls"] is JsonArray { Count: > 0 }).ToList();
            return new Turn(
                lastUser < 0 ? "" : FakeContent.TextOf(messages[lastUser]["content"]),
                messages.Count(m => Role(m) == "user"),
                steps.Count,
                body["tool_choice"] is JsonValue c && c.TryGetValue<string>(out var choice) && choice == "none",
                [.. steps.SelectMany(m => m["tool_calls"]!.AsArray().OfType<JsonObject>()).Select(c => c["function"]?["name"]?.GetValue<string>() ?? "")],
                [.. since.Where(m => Role(m) == "tool").Select(m => FakeContent.TextOf(m["content"]))]);
        }

        private static string? Role(JsonObject message) => message["role"] is JsonValue r && r.TryGetValue<string>(out var role) ? role : null;
    }

    [GeneratedRegex(@"\bfake-tools:([a-z0-9-]+)")]
    private static partial Regex ToolMarker();

    [GeneratedRegex(@"-\d+$")]
    private static partial Regex StepNumber();

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Uuid();

    [GeneratedRegex(@"[a-z][a-z_]*")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"^(get|list|explain|search)_")]
    private static partial Regex ReadVerb();

    [GeneratedRegex(@"^(steps|parallel)-(\d{1,2})$")]
    private static partial Regex CountSuffix();

    [GeneratedRegex(@"attention|today|overview|what's new|behöver|idag|i dag|översikt|uppmärksamhet")]
    private static partial Regex OverviewWords();

    [GeneratedRegex(@"\bsync|\brun\b|\bruns\b|fail|error|synk|körning|misslyck|fel\b")]
    private static partial Regex SyncWords();

    [GeneratedRegex(@"(?:""name""\s*:\s*""([^""\\]{1,80})""\s*,\s*)?""route""\s*:\s*""(/[^""\s]*)""")]
    private static partial Regex RouteField();

    /// <summary>A name as a Markdown link's label: without the characters that would end the label.</summary>
    private static string LinkLabel(string name) => name.Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Trim();
}

/// <summary>The fake's stream and JSON answer for a step of calls (OpenAI's shape, as the gateway passes it on).</summary>
public static class FakeToolCalls
{
    /// <summary>The size of each streamed piece of a call's arguments: small and odd, so a reader must join pieces.</summary>
    public const int ArgumentPiece = 7;

    /// <summary>
    /// The deltas of a step of calls after the role chunk: per call, a first fragment with its index, id, type and name and empty
    /// arguments, then its arguments in <see cref="ArgumentPiece"/>-character pieces carrying only the index.
    /// </summary>
    public static IEnumerable<object> Deltas(IReadOnlyList<FakeToolCall> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        for (var index = 0; index < calls.Count; index++)
        {
            var call = calls[index];
            yield return new { tool_calls = new[] { new { index, id = call.Id, type = "function", function = new { name = call.Name, arguments = "" } } } };
            for (var at = 0; at < call.Arguments.Length; at += ArgumentPiece)
            {
                var piece = call.Arguments.Substring(at, Math.Min(ArgumentPiece, call.Arguments.Length - at));
                yield return new { tool_calls = new[] { new { index, function = new { arguments = piece } } } };
            }
        }
    }

    /// <summary>The assistant message of a JSON answer, with the text the step wrote before its calls (null: none).</summary>
    public static object Message(IReadOnlyList<FakeToolCall> calls, string? preface = null)
    {
        ArgumentNullException.ThrowIfNull(calls);
        return new
        {
            role = "assistant",
            content = preface,
            tool_calls = calls.Select(c => new { id = c.Id, type = "function", function = new { name = c.Name, arguments = c.Arguments } }),
        };
    }

    /// <summary>The output tokens the fake charges for a step of calls.</summary>
    public static int Tokens(IReadOnlyList<FakeToolCall> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        return FakeContent.Tokens(string.Concat(calls.Select(c => c.Name + c.Arguments)));
    }
}
