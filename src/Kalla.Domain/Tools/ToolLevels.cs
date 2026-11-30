using Kalla.Domain.Access;

namespace Kalla.Domain.Tools;

/// <summary>Clearance, result level and residency of a tool server (tools design §5.3), as code.</summary>
public static class ToolLevels
{
    /// <summary>
    /// <c>CK_ToolServers_Clearance</c>'s rule: clearance <c>sensitive</c> ⇒ <c>OnPrem</c>; <c>internal</c> ⇒ <c>OnPrem</c> or
    /// <c>Eu</c>; <c>External</c> ⇒ clearance <c>public</c> (platform plan §6). False for a value that is not a level.
    /// </summary>
    public static bool ResidencyAllowed(string clearance, Residency residency) => clearance switch
    {
        Classification.Public => residency is Residency.OnPrem or Residency.Eu or Residency.External,
        Classification.Internal => residency is Residency.OnPrem or Residency.Eu,
        Classification.Sensitive => residency == Residency.OnPrem,
        _ => false,
    };

    /// <summary>Whether a server's fields hold together: both levels are levels and the residency fits the clearance.</summary>
    public static bool IsValid(ToolServerEntry server) =>
        Levels.Rank(server.Clearance) is not null && Levels.Rank(server.ResultClassification) is not null && ResidencyAllowed(server.Clearance, server.Residency);

    /// <summary>The server may receive conversation data of <paramref name="level"/> in arguments: <paramref name="level"/> ≤ clearance.</summary>
    public static bool MayReceive(ToolServerEntry server, string level) => Levels.AtMost(level, server.Clearance);

    /// <summary>What the server returns may enter a run at <paramref name="level"/>: result level ≤ <paramref name="level"/>.</summary>
    public static bool ResultWithin(ToolServerEntry server, string level) => Levels.AtMost(server.ResultClassification, level);

    /// <summary>
    /// The publish-time clearance rule (tools design §5.3): max(assistant level, the ceiling of every history-resending client
    /// in the audience) ≤ clearance, since follow-ups run at that level (chat §8.2).
    /// </summary>
    public static bool ClearanceCovers(string clearance, string assistantLevel, IEnumerable<string> historyClientCeilings)
    {
        ArgumentNullException.ThrowIfNull(historyClientCeilings);
        if (Levels.Rank(assistantLevel) is null)
        {
            return false;
        }

        var level = assistantLevel;
        foreach (var ceiling in historyClientCeilings)
        {
            if (Levels.Rank(ceiling) is null)
            {
                return false;
            }

            level = Levels.Max(level, ceiling);
        }

        return Levels.AtMost(level, clearance);
    }
}
