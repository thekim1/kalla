using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kalla.Answering.Chat;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;

namespace Kalla.Answering.Agent;

/// <summary>
/// What an agent run needs beyond the model to run server tools and skills (tools design §2.3, §3.3): the hub, the tools this
/// process has disabled in memory after drift (§4.4), and the skill file reader. Absent (a process without the hub): the run
/// offers built-ins and skills only.
/// </summary>
public sealed record AgentToolServices(IToolHub Hub, Func<ToolCatalog, IReadOnlySet<Guid>> Disabled, ISkillFileReader Files);

/// <summary>
/// The tools of one agent run (tools design §5.2, §6.1 step 11): before every step <see cref="ToolPolicy.Visible"/> over the
/// run's state, with the active skills (statically included ∪ loaded, §3.9), decides the list, and each binding becomes a tool:
/// <c>search_knowledge</c> and <c>current_date</c> from the caller, <c>load_skill</c> and <c>read_skill_file</c> here (§3.8),
/// and a server tool through the hub with the state the step started with (the hub repeats <c>Authorize</c> over it, §5.2).
/// A <c>load_skill</c> of a step takes effect when the step ends (<see cref="StepEnded"/>): a tool of a skill loaded in the
/// same step is not in that step's list, so it is answered <c>denied</c> and offered from the next step (§6.6).
/// </summary>
public sealed class AgentRunTools : IAgentToolSet
{
    private readonly RunPolicyState _state;
    private readonly PolicySnapshot _config;
    private readonly IReadOnlyList<IncludedSkill> _skills;
    private readonly Func<BuiltInTool, IAgentTool?> _builtIns;
    private readonly AgentToolServices? _services;
    private readonly Guid _runId;
    private readonly Guid? _conversationId;
    private readonly Func<DateTimeOffset> _deadline;
    private readonly HashSet<Guid> _active;
    private readonly List<Guid> _loaded = [];
    private readonly HashSet<Guid> _pending = [];

    /// <param name="state">The run's policy state; its active skills are replaced by this run's.</param>
    /// <param name="config">The snapshot the turn was planned at.</param>
    /// <param name="skills">The linked skills' served versions in link order (<see cref="AssistantSkills.Served"/>).</param>
    /// <param name="builtIns">The caller's <c>search_knowledge</c> and <c>current_date</c> (null: not offered).</param>
    /// <param name="services">The hub and the skill files (null: no server tool, no file).</param>
    /// <param name="runId">The message id (<c>x-fors-run-id</c>, the audit's run).</param>
    /// <param name="conversationId">The conversation, when one is kept.</param>
    /// <param name="deadline">The run's deadline as a call starts (§4.7 step 4).</param>
    public AgentRunTools(RunPolicyState state, PolicySnapshot config, IReadOnlyList<IncludedSkill> skills, Func<BuiltInTool, IAgentTool?> builtIns,
        AgentToolServices? services, Guid runId, Guid? conversationId, Func<DateTimeOffset> deadline)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(builtIns);
        ArgumentNullException.ThrowIfNull(deadline);
        (_state, _config, _skills, _builtIns, _services, _runId, _conversationId, _deadline) = (state, config, skills, builtIns, services, runId, conversationId, deadline);
        _active = state.Inclusion == SkillInclusion.Static ? [.. skills.Select(s => s.VersionId)] : [];
    }

    /// <summary>The skill versions loaded in this run, in load order (§3.8; the test panel's skill inclusion, admin §4.9).</summary>
    public IReadOnlyList<Guid> Loaded => _loaded;

    /// <summary>The policy state of the next step: the run's, with the skills active now.</summary>
    public RunPolicyState Current => _state with { ActiveSkillVersionIds = new HashSet<Guid>(_active), DisabledToolIds = Disabled() };

    public IReadOnlyList<IAgentTool> ForStep()
    {
        var state = Current;
        var tools = new List<IAgentTool>();
        foreach (var binding in ToolPolicy.Visible(state, _config))
        {
            IAgentTool? tool = binding.BuiltIn switch
            {
                BuiltInTool.LoadSkill => new LoadSkillTool(this),
                BuiltInTool.ReadSkillFile when _services is not null => ReadSkillFileTool.For(_skills.Where(s => _active.Contains(s.VersionId) && s.Files.Count > 0).ToList(), _services.Files),
                BuiltInTool.ReadSkillFile => null,
                { } builtIn => _builtIns(builtIn),
                null when _services is not null && binding.ToolId is not null => new HubTool(binding, _services.Hub, state, _config, _runId, _conversationId, _deadline),
                null => null,
            };
            if (tool is not null)
            {
                tools.Add(tool);
            }
        }

        return tools;
    }

    public void StepEnded()
    {
        lock (_pending)
        {
            foreach (var version in _skills.Select(s => s.VersionId).Where(_pending.Contains))
            {
                if (_active.Add(version))
                {
                    _loaded.Add(version);
                }
            }

            _pending.Clear();
        }
    }

    private IReadOnlySet<Guid>? Disabled() => _services?.Disabled(_config.ToolCatalog) ?? _state.DisabledToolIds;

    /// <summary>
    /// <c>load_skill</c> (§3.8): the skill's body without frontmatter, its files listed (not read) and the tools it brings, in
    /// <c>&lt;skill_content&gt;</c>; a skill already active or loaded earlier in the step gives <c>loaded="true"</c>.
    /// </summary>
    private sealed class LoadSkillTool : IAgentTool
    {
        private readonly AgentRunTools _run;

        public LoadSkillTool(AgentRunTools run)
        {
            _run = run;
            var schema = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("name"),
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. run._skills.Select(s => (JsonNode)s.Name)]) },
                },
            };
            Definition = new GatewayTool(BuiltInToolNames.LoadSkill,
                "Läser in instruktionerna för en färdighet. Anropa när frågan matchar en färdighets beskrivning i <available_skills>. " +
                "Färdighetens verktyg blir tillgängliga efter anropet.",
                CurrentDateTool.Schema(schema.ToJsonString()));
        }

        public GatewayTool Definition { get; }

        public string Status => "Läser in en färdighet …";

        public Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
        {
            var name = Name(arguments);
            var skill = _run._skills.FirstOrDefault(s => s.Name == name) ?? throw new AgentToolArgumentException("name måste vara en av färdigheterna i listan.");
            // Decided in call order (§6.6), so a second load of the same skill in one step is the one that says loaded.
            return Task.FromResult<Func<string>>(() =>
            {
                lock (_run._pending)
                {
                    if (_run._active.Contains(skill.VersionId) || !_run._pending.Add(skill.VersionId))
                    {
                        return $"<skill_content name=\"{skill.Name}\" loaded=\"true\"/>";
                    }
                }

                return Content(skill, _run.ToolsOf(skill));
            });
        }

        private static string Name(JsonElement arguments)
        {
            if (arguments.ValueKind == JsonValueKind.Object && arguments.EnumerateObject().ToList() is [{ Name: "name", Value.ValueKind: JsonValueKind.String } only])
            {
                return only.Value.GetString()!;
            }

            throw new AgentToolArgumentException("Ange name, en av färdigheterna i listan.");
        }
    }

    /// <summary>The <c>&lt;skill_content&gt;</c> block of a loaded skill (§3.8).</summary>
    public static string Content(IncludedSkill skill, IReadOnlyList<string> tools)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(tools);
        var text = new StringBuilder("<skill_content name=\"").Append(skill.Name).Append('"');
        if (skill.Version is { Length: > 0 } version)
        {
            text.Append(" version=\"").Append(version).Append('"');
        }

        text.Append(">\n").Append(skill.Body.Trim()).Append('\n');
        if (skill.Files.Count > 0)
        {
            text.Append("<skill_resources>\n");
            foreach (var file in skill.Files)
            {
                text.Append("<file>").Append(file.Path).Append("</file>\n");
            }

            text.Append("</skill_resources>\n");
        }

        if (tools.Count > 0)
        {
            text.Append("<skill_tools>").Append(string.Join(", ", tools)).Append("</skill_tools>\n");
        }

        return text.Append("</skill_content>").ToString();
    }

    /// <summary>The model names of the server tools <paramref name="skill"/> brings to this run once active.</summary>
    private IReadOnlyList<string> ToolsOf(IncludedSkill skill)
    {
        var state = Current;
        var withSkill = state with { ActiveSkillVersionIds = new HashSet<Guid>(state.ActiveSkillVersionIds) { skill.VersionId } };
        return [.. ToolPolicy.Visible(withSkill, _config).Where(b => b.SkillVersionId == skill.VersionId).Select(b => b.ModelName)];
    }

    /// <summary>
    /// <c>read_skill_file</c> (§3.8): a file of an active skill by name and path (enums of those skills and their files), as
    /// <c>&lt;skill_file&gt;</c>, at most 16,000 characters.
    /// </summary>
    private sealed class ReadSkillFileTool(IReadOnlyList<IncludedSkill> skills, ISkillFileReader files, GatewayTool definition) : IAgentTool
    {
        /// <summary>A file's characters at most in the result (§3.8, §4.8).</summary>
        private const int MaxChars = 16_000;

        /// <summary>The content is capped before it is wrapped, so the loop keeps <c>&lt;/skill_file&gt;</c>.</summary>
        public async Task<AgentToolRun> CallAsync(AgentToolCall call, CancellationToken ct) => new(await RunAsync(call.Arguments, ct)) { Capped = true };

        public const string Truncated = "[…avkortat…]";

        public static ReadSkillFileTool? For(List<IncludedSkill> skills, ISkillFileReader files)
        {
            if (skills.Count == 0)
            {
                return null;
            }

            var schema = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("name", "path"),
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. skills.Select(s => (JsonNode)s.Name)]) },
                    ["path"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray([.. skills.SelectMany(s => s.Files).Select(f => f.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(p => (JsonNode)p)]),
                    },
                },
            };
            return new ReadSkillFileTool(skills, files, new GatewayTool(BuiltInToolNames.ReadSkillFile,
                "Läser en fil som hör till en inläst färdighet (se <skill_resources>).", CurrentDateTool.Schema(schema.ToJsonString())));
        }

        public GatewayTool Definition => definition;

        public string Status => "Läser en fil i en färdighet …";

        public async Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct)
        {
            string? name = null, path = null;
            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in arguments.EnumerateObject())
                {
                    switch (member.Name)
                    {
                        case "name" when member.Value.ValueKind == JsonValueKind.String:
                            name = member.Value.GetString();
                            break;
                        case "path" when member.Value.ValueKind == JsonValueKind.String:
                            path = member.Value.GetString();
                            break;
                        default:
                            throw new AgentToolArgumentException($"Okänt argument: {CurrentDateTool.Short(member.Name)}.");
                    }
                }
            }

            var skill = skills.FirstOrDefault(s => s.Name == name) ?? throw new AgentToolArgumentException("name måste vara en inläst färdighet med filer.");
            var file = skill.Files.FirstOrDefault(f => f.Path == path) ?? throw new AgentToolArgumentException("path måste vara en av färdighetens filer.");
            var content = await files.ReadAsync(skill.VersionId, file, ct) ?? throw new InvalidOperationException("A skill file in the snapshot is missing.");
            if (content.Length > MaxChars)
            {
                var room = MaxChars - Truncated.Length - 1;
                room -= char.IsHighSurrogate(content[room - 1]) ? 1 : 0;
                content = content[..room] + "\n" + Truncated;
            }

            var text = $"<skill_file name=\"{skill.Name}\" path=\"{file.Path}\">\n{content}\n</skill_file>";
            return () => text;
        }
    }

    /// <summary>
    /// A server tool through the hub (§2.3, §4.7): the pinned definition as the model sees it (description tag-neutralised, §6.4)
    /// and every call with the state its step started with, the skill version that brought it, the run and the call's index.
    /// </summary>
    private sealed class HubTool(ToolBinding binding, IToolHub hub, RunPolicyState state, PolicySnapshot config, Guid runId, Guid? conversationId,
        Func<DateTimeOffset> deadline) : IAgentTool
    {
        public GatewayTool Definition { get; } = new(binding.ModelName, PromptTags.Neutralise(binding.Description), binding.Parameters);

        /// <summary>§6.7: the tool's approved title (<c>Tools.Title</c>), never its arguments or result.</summary>
        public string? Status { get; } = config.ToolCatalog.Tools.TryGetValue(binding.ToolId!.Value, out var tool) && !string.IsNullOrWhiteSpace(tool.Title)
            ? "Använder " + tool.Title : null;

        public async Task<Func<string>> RunAsync(JsonElement arguments, CancellationToken ct) =>
            (await CallAsync(new AgentToolCall("call", 0, arguments), ct)).Text;

        public async Task<AgentToolRun> CallAsync(AgentToolCall call, CancellationToken ct)
        {
            var context = new ToolCallContext(state, config, binding.SkillVersionId, conversationId, runId, call.Index, deadline());
            var outcome = await hub.CallAsync(new Kalla.Domain.Tools.ToolCallRequest(call.Id, binding.ToolId!.Value, binding.DefinitionId!.Value, call.Arguments, context), ct);
            var text = outcome.ModelText;
            return new AgentToolRun(() => text, outcome.Outcome)
            {
                ToolServerId = config.ToolCatalog.Tools.TryGetValue(binding.ToolId!.Value, out var tool) ? tool.ServerId : null,
                Capped = true,
                ToolId = binding.ToolId,
                DefinitionId = binding.DefinitionId,
                SkillVersionId = binding.SkillVersionId,
                DurationMs = outcome.DurationMs,
                ResultBytes = outcome.ResultBytes,
                Links = outcome.Outcome == ToolCallOutcomes.Ok ? ToolLinks.In(outcome.Structured, outcome.ModelText) : [],
            };
        }
    }
}
