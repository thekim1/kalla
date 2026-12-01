using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Infrastructure.Security;
using Kalla.Pipelines.Json;
using Kalla.ServiceDefaults;

namespace Kalla.AdminApi;

/// <summary>
/// Marks a method of <see cref="AdminToolRegistry"/> as an admin assistant tool (admin design §18.3): <see cref="Policy"/> is the
/// <see cref="AdminPolicies"/> name of the route it mirrors, <see cref="Mirrors"/> the endpoint names (<c>WithName</c>) of those
/// routes. A tool's policy comes from here only, so a registered method without it cannot become a tool.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AdminToolAttribute(string policy, params string[] mirrors) : Attribute
{
    public string Policy { get; } = policy;

    public IReadOnlyList<string> Mirrors { get; } = mirrors;
}

/// <summary>A link for the panel: an object's name and its admin UI path.</summary>
public sealed record AdminToolLink(string Name, string Route);

/// <summary>
/// A tool's answer (admin design §18.3): <see cref="Content"/> is what the model sees before normalisation, <see cref="Level"/>
/// the highest <see cref="Classification"/> value among the objects returned (<c>internal</c> when none is classified, §18.7),
/// <see cref="Links"/> the objects read, for the panel.
/// </summary>
public sealed record AdminToolResult(JsonElement Content, string Level, IReadOnlyList<AdminToolLink> Links);

/// <summary>The fixed results a tool call can end in instead of the tool's own answer (admin design §18.3).</summary>
public static class AdminToolErrors
{
    /// <summary>A name the caller may not call, or no tool of that name; 6006 was raised and nothing ran.</summary>
    public const string Denied = "denied";

    /// <summary>The arguments don't match the tool's schema (nothing ran), or the route's query refuses them as its 400.</summary>
    public const string InvalidArguments = "invalid_arguments";

    /// <summary>The object doesn't exist or is outside the caller's departments, as its route's 404.</summary>
    public const string NotFound = "not_found";
}

/// <summary>
/// One tool call's end: <see cref="Error"/> is null when the tool answered, else one of <see cref="AdminToolErrors"/>, and
/// <see cref="Result"/> is always what to give the model (for a fixed result <c>{ error, message }</c>, level <c>internal</c>,
/// no links).
/// </summary>
public sealed record AdminToolOutcome(string? Error, AdminToolResult Result)
{
    public static AdminToolOutcome Denied { get; } = Fixed(AdminToolErrors.Denied, "This tool is not available to the user.");

    public static AdminToolOutcome InvalidArguments { get; } = Fixed(AdminToolErrors.InvalidArguments, "The arguments do not match the tool's parameters.");

    public static AdminToolOutcome NotFound { get; } = Fixed(AdminToolErrors.NotFound, "It does not exist, or the user has no access to it.");

    public bool Succeeded => Error is null;

    private static AdminToolOutcome Fixed(string error, string message) =>
        new(error, new AdminToolResult(JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["error"] = error, ["message"] = message }),
            Classification.Internal, []));
}

/// <summary>A tool's handler: runs in the caller's request with arguments already valid against the tool's schema.</summary>
public delegate Task<AdminToolResult> AdminToolHandler(AdminToolCall call, CancellationToken ct);

/// <summary>
/// A registered tool (admin design §18.3): its model name, English description, closed JSON Schema for its arguments
/// (<see cref="Parameters"/>), and the policy and mirrored routes of its method's <see cref="AdminToolAttribute"/>.
/// </summary>
public sealed partial class AdminTool
{
    private AdminTool(string name, string description, JsonElement parameters, AdminToolAttribute attribute, AdminToolHandler handler)
    {
        Name = name;
        Description = description;
        Parameters = parameters;
        Policy = attribute.Policy;
        Mirrors = attribute.Mirrors;
        Handler = handler;
        Validator = SchemaValidator.Compile(parameters);
    }

    public string Name { get; }

    public string Description { get; }

    /// <summary>The arguments' JSON Schema, an object with <c>additionalProperties: false</c>.</summary>
    public JsonElement Parameters { get; }

    public string Policy { get; }

    /// <summary>The endpoint names of the routes the tool mirrors.</summary>
    public IReadOnlyList<string> Mirrors { get; }

    /// <summary>The method that answers, which carries the <see cref="AdminToolAttribute"/>.</summary>
    public MethodInfo Method => Handler.Method;

    internal AdminToolHandler Handler { get; }

    internal SchemaValidator Validator { get; }

    /// <summary>
    /// A tool on <paramref name="handler"/>'s method. Throws when the method has no <see cref="AdminToolAttribute"/>, when its
    /// policy is not an <see cref="AdminPolicies"/> name or it mirrors no route, when the name is not lower-case with
    /// underscores, and when <paramref name="parameters"/> is not a closed object schema.
    /// </summary>
    public static AdminTool Of(string name, string description, string parameters, AdminToolHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var attribute = handler.Method.GetCustomAttribute<AdminToolAttribute>()
            ?? throw new InvalidOperationException($"The admin tool {name}'s method {handler.Method.Name} has no [AdminTool].");
        if (!NamePattern().IsMatch(name))
        {
            throw new InvalidOperationException($"The admin tool name {name} is not lower-case with underscores.");
        }

        if (!AdminPolicies.All.Contains(attribute.Policy, StringComparer.Ordinal) || attribute.Mirrors.Count == 0)
        {
            throw new InvalidOperationException($"The admin tool {name} needs an admin policy and the route it mirrors.");
        }

        using var document = JsonDocument.Parse(parameters);
        var schema = document.RootElement.Clone();
        if (!schema.TryGetProperty("type", out var type) || !type.ValueEquals("object") ||
            !schema.TryGetProperty("additionalProperties", out var additional) || additional.ValueKind != JsonValueKind.False)
        {
            throw new InvalidOperationException($"The admin tool {name}'s parameters are not a closed object schema.");
        }

        return new AdminTool(name, description, schema, attribute, handler);
    }

    [GeneratedRegex("^[a-z][a-z_]{0,63}$")]
    private static partial Regex NamePattern();
}

/// <summary>
/// One call in the caller's request: the request (<see cref="Http"/>, its user), the caller's <see cref="AdminContext"/>, the
/// arguments, valid against the tool's schema, and the services of the call's scope (<paramref name="services"/>; null: the
/// request's). A loop that runs calls in parallel gives each its own scope, so each has its own database context.
/// </summary>
public sealed class AdminToolCall(HttpContext http, AdminContext admin, JsonElement arguments, JsonSerializerOptions json, IServiceProvider? services = null)
{
    public HttpContext Http { get; } = http;

    public AdminContext Admin { get; } = admin;

    public JsonElement Arguments { get; } = arguments;

    /// <summary>The <c>limit</c> argument, <see cref="AdminToolRegistry.DefaultLimit"/> when it is missing.</summary>
    public int Limit => Number("limit") ?? AdminToolRegistry.DefaultLimit;

    public T Service<T>()
        where T : notnull => (services ?? Http.RequestServices).GetRequiredService<T>();

    public string? Text(string name) => Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>An integer argument; a JSON Schema integer may be written <c>20.0</c>.</summary>
    public int? Number(string name) =>
        !Arguments.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ? null
        : value.TryGetInt32(out var number) ? number : decimal.ToInt32(value.GetDecimal());

    /// <summary>A required <c>format: uuid</c> argument.</summary>
    public Guid Id(string name) => Guid.Parse(Arguments.GetProperty(name).GetString()!, CultureInfo.InvariantCulture);

    /// <summary>An optional <c>format: date</c> argument (RFC 3339 <c>full-date</c>, <c>yyyy-MM-dd</c>).</summary>
    public DateOnly? Date(string name) => Text(name) is { } date ? DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    /// <summary><paramref name="value"/> as the routes write it (the admin API's JSON options).</summary>
    public JsonElement Content<T>(T value) => JsonSerializer.SerializeToElement(value, json);
}

/// <summary>
/// The admin assistant's tools in this process (admin design §18.3, §18.4). <see cref="VisibleAsync"/> lists the caller's tools,
/// <see cref="CallAsync"/> runs one by name after <see cref="AdminToolPolicy"/> decides again, the arguments are valid against
/// the tool's schema, and in the caller's request, so a tool reads exactly what its route would. Nothing here writes, and no
/// argument or result reaches a log, a trace or a metric.
/// </summary>
public sealed partial class AdminToolRegistry(AdminToolPolicy policy, AccessDeniedThrottle denied, ILoggerFactory loggers)
{
    /// <summary>The rows a list returns without <c>limit</c>.</summary>
    public const int DefaultLimit = 20;

    /// <summary>The most rows a list returns.</summary>
    public const int MaxLimit = 50;

    /// <summary>The most characters of a long text field (instructions, a report).</summary>
    public const int MaxText = 8_000;

    /// <summary>The method and path 6006 carries for a refused tool call; an unknown name is not echoed.</summary>
    public const string RefusedMethod = "TOOL";

    public const string RefusedPathPrefix = "admin-assistant/tools/";
    public const string UnknownToolName = "(unknown)";

    private static readonly JsonElement NoArguments = JsonSerializer.SerializeToElement(new Dictionary<string, object>());

    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);

    /// <summary>The tools <paramref name="user"/> may call, sorted by name ordinally: the list a loop sends as <c>tools</c>.</summary>
    public Task<IReadOnlyList<AdminTool>> VisibleAsync(ClaimsPrincipal user) => policy.VisibleAsync(user);

    /// <summary>
    /// Runs the tool <paramref name="name"/> for <paramref name="http"/>'s user: <see cref="AdminToolOutcome.Denied"/> (and 6006)
    /// when it is not among the user's visible tools, <see cref="AdminToolOutcome.InvalidArguments"/> when
    /// <paramref name="arguments"/> fail its schema (missing arguments count as <c>{}</c>) or the route's query refuses them with
    /// its 400, <see cref="AdminToolOutcome.NotFound"/>
    /// when the object is outside the user's scope, else the tool's result. The handler's <see cref="AdminContext"/> and services
    /// come from <paramref name="services"/> (a scope of the caller's request), else from the request's own.
    /// </summary>
    public async Task<AdminToolOutcome> CallAsync(HttpContext http, string name, JsonElement arguments, CancellationToken ct, IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        services ??= http.RequestServices;
        var tool = (await policy.VisibleAsync(http.User)).FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        if (tool is null)
        {
            Refused(http, name);
            return AdminToolOutcome.Denied;
        }

        var instance = arguments.ValueKind == JsonValueKind.Undefined ? NoArguments : arguments;
        if (!tool.Validator.IsValid(instance))
        {
            return AdminToolOutcome.InvalidArguments;
        }

        var json = services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        try
        {
            return new AdminToolOutcome(null, await tool.Handler(new AdminToolCall(http, services.GetRequiredService<AdminContext>(), instance, json, services), ct));
        }
        catch (ApiFaultException e) when (e.Status == StatusCodes.Status404NotFound)
        {
            return AdminToolOutcome.NotFound;
        }
        catch (ApiFaultException e) when (e.Status == StatusCodes.Status400BadRequest)
        {
            // What the schema cannot say and the route's query refuses with its 400: a period that ends before it starts or is
            // too long, an unknown keyset cursor.
            return AdminToolOutcome.InvalidArguments;
        }
    }

    /// <summary>6006 through the same throttle as a refused route: at most one event per user and minute, with the count.</summary>
    private void Refused(HttpContext http, string name)
    {
        if (!denied.ShouldLog(AdminActor.SubjectOf(http.User), out var count))
        {
            return;
        }

        var actor = AdminActor.Of(http);
        var shown = Tools.Any(t => string.Equals(t.Name, name, StringComparison.Ordinal)) ? name : UnknownToolName;
        SecurityEvents.AdminAccessDenied(_security, actor.Subject, RefusedMethod, RefusedPathPrefix + shown, count, actor.SourceAddress, actor.Roles);
    }

    /// <summary>At most <paramref name="limit"/> of <paramref name="rows"/>, with their total.</summary>
    internal static AdminToolRows<T> Rows<T>(IReadOnlyList<T> rows, int limit) => new(rows.Count, [.. rows.Take(limit)]);

    /// <summary><paramref name="text"/> cut at <see cref="MaxText"/> characters with a marker saying how much is left out.</summary>
    public static string Cut(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= MaxText)
        {
            return text;
        }

        var end = char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText;
        return string.Create(CultureInfo.InvariantCulture, $"{text[..end]}\n[cut: {text.Length - end} more characters]");
    }

    /// <summary>
    /// The highest level among <paramref name="levels"/> and the stored levels of the assistants, knowledge bases and sources
    /// named; <c>internal</c> when there is none (admin design §18.7).
    /// </summary>
    internal static async Task<string> LevelAsync(AdminContext admin, IEnumerable<string> levels, List<Guid> assistants, List<Guid> collections, List<Guid> sources,
        CancellationToken ct)
    {
        List<string> all = [.. levels];
        if (assistants.Count > 0)
        {
            all.AddRange(await admin.Db.Assistants.AsNoTracking().Where(a => assistants.Contains(a.Id)).Select(a => a.Classification).ToListAsync(ct));
        }

        if (collections.Count > 0)
        {
            all.AddRange(await admin.Db.Collections.AsNoTracking().Where(c => collections.Contains(c.Id)).Select(c => c.Classification).ToListAsync(ct));
        }

        if (sources.Count > 0)
        {
            all.AddRange(await admin.Db.Sources.AsNoTracking().Where(s => sources.Contains(s.Id)).Select(s => s.Classification).ToListAsync(ct));
        }

        return Highest(all);
    }

    /// <summary>The highest of <paramref name="levels"/>; <c>internal</c> when there is none.</summary>
    public static string Highest(IEnumerable<string> levels) => levels.DefaultIfEmpty(Classification.Internal).MaxBy(Levels.Rank)!;

    /// <summary>The most routes of one result that go to the panel.</summary>
    public const int MaxRoutes = 500;

    /// <summary>
    /// Every admin route <paramref name="content"/> gives the model: the string values of its <c>route</c> and
    /// <c>objectRoute</c> members at any depth that start with <c>/</c>, each once, in order, at most <see cref="MaxRoutes"/>.
    /// They are the admin UI's paths the tools wrote (<see cref="AdminRoutes"/>), never text from the data.
    /// </summary>
    public static IReadOnlyList<string> Routes(JsonElement content)
    {
        List<string> routes = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        Walk(content);
        return routes;

        void Walk(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Walk(item);
                }
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in element.EnumerateObject())
                {
                    if (member.Value.ValueKind == JsonValueKind.String && (member.NameEquals("route") || member.NameEquals("objectRoute")))
                    {
                        if (member.Value.GetString() is { Length: > 0 } route && route[0] == '/' && routes.Count < MaxRoutes && seen.Add(route))
                        {
                            routes.Add(route);
                        }
                    }
                    else
                    {
                        Walk(member.Value);
                    }
                }
            }
        }
    }

    /// <summary>One link per route, in order.</summary>
    internal static List<AdminToolLink> Links(IEnumerable<AdminToolRef> objects) =>
        [.. objects.Where(o => o.Route is not null).DistinctBy(o => o.Route, StringComparer.Ordinal).Select(o => new AdminToolLink(o.Name, o.Route!))];
}

/// <summary>
/// The tool policy (admin design §18.3): one function for listing and calling. A tool is visible when the user holds
/// <see cref="AdminPolicies.Read"/>, as every <c>/api</c> route asks, and the tool's own policy, both decided by
/// <see cref="IAuthorizationService"/> over the policies built from <see cref="PermissionMatrix"/>, as the REST routes are.
/// </summary>
public sealed class AdminToolPolicy(IAuthorizationService authorization)
{
    public async Task<IReadOnlyList<AdminTool>> VisibleAsync(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var held = new Dictionary<string, bool>(StringComparer.Ordinal);
        async Task<bool> Holds(string name)
        {
            if (!held.TryGetValue(name, out var holds))
            {
                holds = held[name] = (await authorization.AuthorizeAsync(user, name)).Succeeded;
            }

            return holds;
        }

        List<AdminTool> visible = [];
        foreach (var tool in AdminToolRegistry.Tools.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            if (await Holds(AdminPolicies.Read) && await Holds(tool.Policy))
            {
                visible.Add(tool);
            }
        }

        return visible;
    }
}

/// <summary>The admin UI's paths (<c>src/admin-ui/src/router</c>) that tool results link to.</summary>
public static class AdminRoutes
{
    public const string Overview = "/";
    public const string Assistants = "/assistants";
    public const string Organisation = "/organisation";
    public const string Costs = "/costs";
    public const string Feedback = "/feedback";
    public const string PlatformModels = "/plattform/gateway-models";

    public static string Assistant(Guid id, string? tab = null) => WithTab($"/assistants/{id:D}", tab);

    public static string Collection(Guid id, string? tab = null) => WithTab($"/collections/{id:D}", tab);

    public static string Source(Guid id) => $"/sources/{id:D}";

    public static string Run(Guid id) => $"/runs/{id:D}";

    public static string PlatformSettings(string section) => "/plattform/settings/" + section;

    private static string WithTab(string path, string? tab) => tab is null ? path : path + "?tab=" + tab;
}

/// <summary>An object in a tool result: its id, name and admin UI path (null where no page of the admin UI shows it).</summary>
public sealed record AdminToolRef(Guid? Id, string Name, string? Route);

/// <summary>A list in a tool result: at most <c>limit</c> rows, and how many there are.</summary>
public sealed record AdminToolRows<T>(int Total, IReadOnlyList<T> Items);
