using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Settings;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// <c>Settings.AdminAssistant</c> (admin design §18.6), the <c>jsonb</c> group of <c>config."Settings"</c>: the model, the ceiling
/// (<c>Eu</c>, <c>OnPrem</c> or none; never <c>External</c>, and no default), the gateway key the calls run as (none:
/// kalla-admin's credential key), the limits per user message and whether it may propose changes (<see cref="Writes"/>, §18.11;
/// off by default). The assistant is on only when the model and the ceiling are both set. A stored value this code cannot read
/// counts as unset, so a damaged group switches the assistant off, and a <c>writes</c> value other than <c>on</c> is off.
/// <see cref="Handbook"/> (§19.1) is on by default, where the group has no value (or no <c>handbook</c> in it), and only a stored <c>off</c>
/// switches it off: off, the handbook search and Help's search box are absent; the handbook's knowledge base is kept in step with the
/// release either way.
/// </summary>
public sealed record AdminAssistantConfig(string? Model, string? Ceiling, Guid? GatewayKeyId, AdminAssistantLimits Limits, bool Writes, bool Handbook = true)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static AdminAssistantConfig Off { get; } = new(null, null, null, AdminAssistantLimits.Defaults, false);

    /// <summary>Whether the assistant is on: a model and a ceiling are both set (§18.6).</summary>
    public bool Enabled => !string.IsNullOrWhiteSpace(Model) && CeilingResidency is not null;

    /// <summary>Whether write tools are listed and confirmations run: the assistant is on and <see cref="Writes"/> is on (§18.11).</summary>
    public bool WritesOn => Enabled && Writes;

    /// <summary>The ceiling as a residency; null when unset (or not one of the two allowed values).</summary>
    public Residency? CeilingResidency => AdminAssistantCeilings.Parse(Ceiling);

    /// <summary>The stored group; null, empty or unreadable is <see cref="Off"/>.</summary>
    public static AdminAssistantConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Off;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json, Json);
            if (stored is null)
            {
                return Off;
            }

            var limits = stored.Limits is { } l
                ? new AdminAssistantLimits(l.MaxToolCalls ?? AdminAssistantLimits.Defaults.MaxToolCalls, l.MaxSeconds ?? AdminAssistantLimits.Defaults.MaxSeconds,
                    l.MaxCostUsd ?? AdminAssistantLimits.Defaults.MaxCostUsd)
                : AdminAssistantLimits.Defaults;
            return new AdminAssistantConfig(string.IsNullOrWhiteSpace(stored.Model) ? null : stored.Model.Trim(),
                AdminAssistantCeilings.Parse(stored.Ceiling) is { } ceiling ? ResidencyCeiling.ToHeader(ceiling) : null, stored.GatewayKeyId, limits,
                stored.Writes == AdminAssistantWrites.On, stored.Handbook != AdminAssistantHandbook.Off);
        }
        catch (JsonException)
        {
            return Off;
        }
    }

    /// <summary>The group as stored.</summary>
    public string ToJson() => JsonSerializer.Serialize(new Stored(Model, Ceiling, GatewayKeyId,
        new StoredLimits(Limits.MaxToolCalls, Limits.MaxSeconds, Limits.MaxCostUsd), Writes ? AdminAssistantWrites.On : AdminAssistantWrites.Off,
        Handbook ? AdminAssistantHandbook.On : AdminAssistantHandbook.Off), Json);

    private sealed record Stored(string? Model, string? Ceiling, Guid? GatewayKeyId, StoredLimits? Limits, string? Writes, string? Handbook);

    private sealed record StoredLimits(int? MaxToolCalls, int? MaxSeconds, decimal? MaxCostUsd);
}

/// <summary>
/// The admin assistant's limits per user message (admin design §18.5; Decisions "Tools and MCP"): tool calls, seconds until the
/// final answer starts, estimated model cost. The defaults and hard caps are the agent loop's (<see cref="AgentLimits"/>).
/// </summary>
public sealed record AdminAssistantLimits(int MaxToolCalls, int MaxSeconds, decimal MaxCostUsd)
{
    /// <summary>The hard caps as constants for the request's ranges (V30); <see cref="AgentLimits.HardCaps"/> holds the same.</summary>
    public const int MaxToolCallsCap = 20;

    public const int MaxSecondsCap = 120;

    public const double MaxCostUsdCap = 0.25;

    /// <summary>Calls run at once in one step (§18.5).</summary>
    public const int MaxParallelCalls = 4;

    public static AdminAssistantLimits Defaults { get; } = new(AgentLimits.Defaults.MaxToolCalls, AgentLimits.Defaults.MaxSeconds, AgentLimits.Defaults.MaxCostUsd);

    /// <summary>The limits a turn uses: each value within the hard caps, as a stored value read back is never trusted further.</summary>
    public AgentLimits Effective() =>
        AgentLimits.Effective(new AgentLimits(MaxToolCalls, MaxSeconds, MaxCostUsd, MaxParallelCalls), AgentLimits.Defaults, AgentLimits.HardCaps);
}

/// <summary><c>Settings.AdminAssistant.Writes</c>' values (admin design §18.11): one switch for the platform, <c>off</c> by default.</summary>
public static class AdminAssistantWrites
{
    public const string Off = "off";
    public const string On = "on";
}

/// <summary>
/// <c>Settings.AdminAssistant.Handbook</c>' values (admin design §19.1): <c>on</c> by default (on from the release after 0.13.0, #1386);
/// <c>off</c> hides the handbook search and Help's search box. Platform admins.
/// </summary>
public static class AdminAssistantHandbook
{
    public const string Off = "off";
    public const string On = "on";
}

/// <summary>The ceilings the admin assistant may run at (admin design §18.6): <c>Eu</c> and <c>OnPrem</c>, never <c>External</c>.</summary>
public static class AdminAssistantCeilings
{
    public const string Eu = "Eu";
    public const string OnPrem = "OnPrem";

    /// <summary><c>Eu</c> or <c>OnPrem</c> (case as the header writes it); null for anything else, <c>External</c> included.</summary>
    public static Residency? Parse(string? value) => value switch
    {
        Eu => Residency.Eu,
        OnPrem => Residency.OnPrem,
        _ => null,
    };
}

/// <summary>
/// <c>GET /api/settings/admin-assistant</c>: the group with the limits in effect, the writes switch (<c>off</c> or <c>on</c>),
/// whether the assistant is on, and the row's version; <see cref="Handbook"/> is the handbook switch (<c>off</c> or <c>on</c>, §19.1).
/// </summary>
public sealed record AdminAssistantSettings(string? Model, string? Ceiling, Guid? GatewayKeyId, AdminAssistantLimits Limits, string Writes, bool Enabled, string Version)
{
    public string Handbook { get; init; } = AdminAssistantHandbook.On;

    public static AdminAssistantSettings Of(PlatformSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var config = AdminAssistantConfig.Parse(s.AdminAssistant);
        return new(config.Model, config.Ceiling, config.GatewayKeyId, config.Limits, config.Writes ? AdminAssistantWrites.On : AdminAssistantWrites.Off, config.Enabled,
            SettingsEndpoints.Version(s))
        {
            Handbook = config.Handbook ? AdminAssistantHandbook.On : AdminAssistantHandbook.Off,
        };
    }
}

/// <summary>
/// <c>PUT /api/settings/admin-assistant</c> (admin design §18.6, §18.11): an empty model or ceiling unsets it (and switches the
/// assistant off); the ceiling is <c>Eu</c> or <c>OnPrem</c>; the limits within the hard caps (V30); <c>writes</c> is <c>off</c>
/// (the default when left out) or <c>on</c>, anything else <c>invalid_value</c>; <c>handbook</c> is <c>on</c> (the default when left out) or
/// <c>off</c>. V32 runs on save (<see cref="AdminAssistantRules"/>).
/// </summary>
public sealed record AdminAssistantSettingsRequest : SettingsRequest
{
    [MaxLength(200)]
    public string? Model { get; init; }

    [AllowedValues(null, "", AdminAssistantCeilings.Eu, AdminAssistantCeilings.OnPrem)]
    public string? Ceiling { get; init; }

    public Guid? GatewayKeyId { get; init; }

    [Required]
    public AdminAssistantLimitsRequest Limits { get; init; } = new();

    [Required, AllowedValues(AdminAssistantWrites.Off, AdminAssistantWrites.On)]
    public string Writes { get; init; } = AdminAssistantWrites.Off;

    /// <summary>The handbook search and Help's search box (admin design §19.1): <c>off</c> or <c>on</c>.</summary>
    [Required, AllowedValues(AdminAssistantHandbook.Off, AdminAssistantHandbook.On)]
    public string Handbook { get; init; } = AdminAssistantHandbook.On;

    /// <summary>The group to store: blanks unset, the model trimmed.</summary>
    public AdminAssistantConfig ToConfig() => new(string.IsNullOrWhiteSpace(Model) ? null : Model.Trim(), string.IsNullOrEmpty(Ceiling) ? null : Ceiling,
        GatewayKeyId, new AdminAssistantLimits(Limits.MaxToolCalls, Limits.MaxSeconds, Limits.MaxCostUsd), Writes == AdminAssistantWrites.On,
        Handbook == AdminAssistantHandbook.On);
}

/// <summary>V30 for the admin assistant's limits: at least one call and one second, and each value at most its hard cap (§18.5).</summary>
public sealed record AdminAssistantLimitsRequest : AdminRequest
{
    [Range(1, AdminAssistantLimits.MaxToolCallsCap)]
    public int MaxToolCalls { get; init; } = AdminAssistantLimits.Defaults.MaxToolCalls;

    [Range(1, AdminAssistantLimits.MaxSecondsCap)]
    public int MaxSeconds { get; init; } = AdminAssistantLimits.Defaults.MaxSeconds;

    [Range(0.0, AdminAssistantLimits.MaxCostUsdCap)]
    public decimal MaxCostUsd { get; init; } = AdminAssistantLimits.Defaults.MaxCostUsd;
}

/// <summary>
/// V32 for <c>Settings.AdminAssistant.Model</c> (admin design §4.6, §18.6): a <c>chat</c> row of <c>GatewayModels</c> with
/// <c>SupportsTools</c>, servable at the chosen ceiling (the platform ceiling while none is chosen) and listed by the gateway's
/// <c>/v1/models</c> there, as the chosen key while the gateway acts as keys. A chosen key is checked as V39 checks an object's
/// key, without the department (the assistant belongs to none): a mirrored key that is active, its owner active and usable, a
/// residency within the ceiling, and the model among its models (the mirror's list until the gateway acts as keys).
/// </summary>
public static class AdminAssistantRules
{
    public const string ModelSetting = "Settings.AdminAssistant.Model";

    public static async Task EnsureAsync(AdminAssistantSettingsRequest request, RagDbContext db, GatewayModelCheck models, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(request);
        var config = request.ToConfig();
        var ceiling = config.CeilingResidency ?? PlatformModelRules.Ceiling;
        if (config.GatewayKeyId is { } keyId)
        {
            await EnsureKeyAsync(db, models, keyId, ceiling, config.Model, ct);
        }

        if (config.Model is not { } model)
        {
            return;
        }

        var row = await db.GatewayModels.AsNoTracking().SingleOrDefaultAsync(m => m.Name == model, ct);
        if (row is null || row.ModelKind != GatewayModelModelKinds.Chat ||
            !row.Residencies.Any(r => ResidencyCeiling.TryParse(r, out var residency) && residency <= ceiling))
        {
            throw AdminFaults.Of(AdminErrorCodes.SettingsModelResidency, new Dictionary<string, string>
            {
                ["model"] = model, ["setting"] = ModelSetting, ["kind"] = GatewayModelModelKinds.Chat, ["ceiling"] = ResidencyCeiling.ToHeader(ceiling),
            });
        }

        if (!row.SupportsTools)
        {
            throw AdminFaults.Of(AdminErrorCodes.ModelNoTools, new Dictionary<string, string> { ["model"] = model });
        }

        await models.EnsureServableAsync(model, ceiling, ct, config.GatewayKeyId);
    }

    private static async Task EnsureKeyAsync(RagDbContext db, GatewayModelCheck models, Guid keyId, Residency ceiling, string? model, CancellationToken ct)
    {
        var key = await db.GatewayKeys.AsNoTracking().SingleOrDefaultAsync(k => k.Id == keyId, ct);
        var name = key?.Name ?? keyId.ToString();
        if ((key is null ? GatewayKeyRules.Reasons.Unknown : GatewayKeyRules.UnusableReason(key)) is { } reason)
        {
            throw AdminFaults.Of(AdminErrorCodes.GatewayKeyInvalid, new Dictionary<string, string> { ["key"] = name, ["reason"] = reason });
        }

        if (key!.AllowedResidencies.Length > 0 && !key.AllowedResidencies.Any(r => ResidencyCeiling.TryParse(r, out var residency) && residency <= ceiling))
        {
            throw AdminFaults.Of(AdminErrorCodes.GatewayKeyResidency, new Dictionary<string, string> { ["key"] = name, ["ceiling"] = ResidencyCeiling.ToHeader(ceiling) });
        }

        // While the gateway acts as keys, EnsureServableAsync lists the models as the key; before that the mirror's list decides.
        if (model is not null && !models.ActsAsKeys && key.AllowedModels.Length > 0 && !key.AllowedModels.Contains(model, StringComparer.Ordinal))
        {
            throw AdminFaults.Of(AdminErrorCodes.GatewayKeyModel, new Dictionary<string, string> { ["key"] = name });
        }
    }
}
