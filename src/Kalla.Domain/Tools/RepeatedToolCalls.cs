using System.Text;
using System.Text.Json;
using Kalla.Domain.Json;

namespace Kalla.Domain.Tools;

/// <summary>
/// The loop guard of tools design §6.10: the third call of the same tool with the same arguments in one run is answered
/// without running it. Arguments are compared in their canonical JSON form (<see cref="CanonicalJson"/>), so member order and
/// whitespace do not make two calls different; arguments that are not I-JSON are compared as written.
/// </summary>
public static class RepeatedToolCalls
{
    /// <summary>The identical call that is not run: the third.</summary>
    public const int Limit = 3;

    /// <summary>The key two identical calls share: the tool's model name and the canonical arguments.</summary>
    public static string Key(string name, string arguments)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);
        try
        {
            using var json = JsonDocument.Parse(arguments);
            return name + "\n" + Encoding.UTF8.GetString(CanonicalJson.Serialize(json.RootElement));
        }
        catch (JsonException)
        {
            return name + "\n" + arguments;
        }
    }

    /// <summary>
    /// Whether the call with <paramref name="key"/> is the third or later identical call, given the keys of the run's earlier
    /// calls (<see cref="Key"/>; every call counted, those answered without running included).
    /// </summary>
    public static bool IsRepeat(IEnumerable<string> earlierKeys, string key)
    {
        ArgumentNullException.ThrowIfNull(earlierKeys);
        ArgumentNullException.ThrowIfNull(key);
        return earlierKeys.Count(k => string.Equals(k, key, StringComparison.Ordinal)) >= Limit - 1;
    }
}
