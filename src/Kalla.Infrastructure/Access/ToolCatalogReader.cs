using System.Text.Json;
using Microsoft.Extensions.Logging;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Tools;

namespace Kalla.Infrastructure.Access;

/// <summary>
/// The tool part of the config snapshot (tools design §4.1; data-model §5): servers, tools, their pinned and pre-registered
/// definitions with approvals, and department grants, read in the snapshot's transaction with the grants api and admin
/// both have. Skills stay empty here (B-88 adds them). A server or definition that does not parse is left out and logged,
/// so its tools are not usable (fail closed).
/// </summary>
public static partial class ToolCatalogReader
{
    public static async Task<ToolCatalog> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var servers = new Dictionary<Guid, ToolServerEntry>();
        await PolicySnapshotStore.ReadAsync(connection, transaction, """
            SELECT "Id", "Slug", "Name", "State", "Clearance", "ResultClassification", "Residency", "ContainsThirdPartyText", "Url", "Hosting",
                   "AuthMode", "AuthSettings"::text, "TimeoutMs", "MaxResponseBytes", "MaxConcurrentCalls", "InstructionsHash"
            FROM config."ToolServers"
            """, r =>
        {
            var id = r.GetGuid(0);
            if (!ResidencyCeiling.TryParse(r.GetString(6), out var residency) || !TryScope(r.GetString(11), out var scope))
            {
                LogUnparsable(logger, "ToolServers", id);
                return;
            }

            servers[id] = new ToolServerEntry(id, r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), residency, r.GetBoolean(7))
            {
                Url = r.GetString(8),
                Hosting = r.GetString(9),
                AuthMode = r.GetString(10),
                AuthScope = scope,
                TimeoutMs = r.GetInt32(12),
                MaxResponseBytes = r.GetInt32(13),
                MaxConcurrentCalls = r.GetInt16(14),
                InstructionsHash = r.IsDBNull(15) ? null : r.GetFieldValue<byte[]>(15),
            };
        }, cancellationToken);

        var grants = new Dictionary<Guid, HashSet<Guid>>();
        await PolicySnapshotStore.ReadAsync(connection, transaction, """SELECT "ToolId", "DepartmentId" FROM config."ToolDepartmentGrants" """, r =>
        {
            var tool = r.GetGuid(0);
            (grants.TryGetValue(tool, out var set) ? set : grants[tool] = []).Add(r.GetGuid(1));
        }, cancellationToken);

        var tools = new Dictionary<Guid, ToolEntry>();
        await PolicySnapshotStore.ReadAsync(connection, transaction, """
            SELECT "Id", "ToolServerId", "Name", "Title", "State", "RiskLevel", "IsAllowed", "AllDepartments", "PinnedDefinitionId", "CallsPerMinute",
                   "CallsPerMinutePerUser"
            FROM config."Tools"
            """, r =>
        {
            var id = r.GetGuid(0);
            var name = r.GetString(2);
            tools[id] = new ToolEntry(id, r.GetGuid(1), name, r.IsDBNull(3) ? name : r.GetString(3), r.GetString(4), r.GetString(5), r.GetBoolean(6),
                r.GetBoolean(7), grants.TryGetValue(id, out var set) ? set : new HashSet<Guid>(), r.IsDBNull(8) ? null : r.GetGuid(8))
            {
                CallsPerMinute = r.GetInt32(9),
                CallsPerMinutePerUser = r.GetInt32(10),
            };
        }, cancellationToken);

        var approvals = new Dictionary<Guid, List<ToolApprovalEntry>>();
        await PolicySnapshotStore.ReadAsync(connection, transaction, """SELECT "ToolDefinitionId", "ApproverKind", "Approver" FROM config."ToolApprovals" """, r =>
        {
            var definition = r.GetGuid(0);
            (approvals.TryGetValue(definition, out var list) ? list : approvals[definition] = []).Add(new ToolApprovalEntry(r.GetString(1), r.GetString(2)));
        }, cancellationToken);

        // Only the definitions a call or a verification can meet: the pinned ones and the pre-registered ones.
        var definitions = new Dictionary<Guid, ToolDefinitionEntry>();
        await PolicySnapshotStore.ReadAsync(connection, transaction, """
            SELECT d."Id", d."ToolId", d."DefinitionHash", d."Description", d."InputSchema"::text, d."Annotations"::text, d."PreRegistered"
            FROM config."ToolDefinitions" d JOIN config."Tools" t ON t."Id" = d."ToolId"
            WHERE d."PreRegistered" OR t."PinnedDefinitionId" = d."Id"
            """, r =>
        {
            var id = r.GetGuid(0);
            try
            {
                using var schema = JsonDocument.Parse(r.GetString(4));
                definitions[id] = new ToolDefinitionEntry(id, r.GetGuid(1), r.IsDBNull(3) ? "" : r.GetString(3), schema.RootElement.Clone(),
                    r.IsDBNull(5) ? ToolAnnotationsEntry.None : Annotations(r.GetString(5)), r.GetBoolean(6),
                    approvals.TryGetValue(id, out var list) ? list : [])
                {
                    Hash = r.GetFieldValue<byte[]>(2),
                };
            }
            catch (JsonException)
            {
                LogUnparsable(logger, "ToolDefinitions", id);
            }
        }, cancellationToken);

        return new ToolCatalog(servers, tools, definitions, new Dictionary<Guid, SkillEntry>(), new Dictionary<Guid, SkillVersionEntry>());
    }

    /// <summary>The MCP annotations object (<c>readOnlyHint</c>, …); a hint that is absent or not a boolean is null.</summary>
    public static ToolAnnotationsEntry Annotations(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return ToolAnnotationsEntry.None;
        }

        bool? Hint(string name) => document.RootElement.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

        return new ToolAnnotationsEntry(Hint("readOnlyHint"), Hint("destructiveHint"), Hint("idempotentHint"), Hint("openWorldHint"));
    }

    private static bool TryScope(string authSettings, out string? scope)
    {
        scope = null;
        try
        {
            using var document = JsonDocument.Parse(authSettings);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (document.RootElement.TryGetProperty("scope", out var value))
            {
                if (value.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                scope = value.GetString();
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    [LoggerMessage(LogLevel.Error, "A {Table} row ({Id}) does not parse and is left out of the tool catalog (its tools are not usable)")]
    private static partial void LogUnparsable(ILogger logger, string table, Guid id);
}
