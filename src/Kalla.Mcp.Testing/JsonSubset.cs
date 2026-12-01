using System.Globalization;
using System.Text.Json;

namespace Kalla.Mcp.Testing;

/// <summary>A golden example's expected result against the actual one (tools design §8.1, *Contract tests*).</summary>
public static class JsonSubset
{
    /// <summary>
    /// Where <paramref name="actual"/> lacks a member of <paramref name="expected"/> or has another value; arrays match
    /// item by item, numbers by value. Empty when every expected member is there.
    /// </summary>
    public static IReadOnlyList<string> Differences(JsonElement expected, JsonElement actual, string path)
    {
        var differences = new List<string>();
        Compare(expected, actual, path, differences);
        return differences;
    }

    private static void Compare(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        if (expected.ValueKind is JsonValueKind.Object or JsonValueKind.Array && actual.ValueKind != expected.ValueKind)
        {
            differences.Add($"{path}: {actual.ValueKind} instead of {expected.ValueKind}");
            return;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in expected.EnumerateObject())
                {
                    if (actual.TryGetProperty(member.Name, out var value))
                    {
                        Compare(member.Value, value, $"{path}.{member.Name}", differences);
                    }
                    else
                    {
                        differences.Add($"{path}.{member.Name} is missing");
                    }
                }

                break;
            case JsonValueKind.Array:
                if (expected.GetArrayLength() != actual.GetArrayLength())
                {
                    differences.Add($"{path}: {actual.GetArrayLength()} items instead of {expected.GetArrayLength()}");
                    return;
                }

                for (var i = 0; i < expected.GetArrayLength(); i++)
                {
                    Compare(expected[i], actual[i], $"{path}[{i.ToString(CultureInfo.InvariantCulture)}]", differences);
                }

                break;
            case JsonValueKind.Number:
                if (actual.ValueKind != JsonValueKind.Number || expected.GetDecimal() != actual.GetDecimal())
                {
                    differences.Add($"{path}: {actual} instead of {expected}");
                }

                break;
            default:
                if (!JsonElement.DeepEquals(expected, actual))
                {
                    differences.Add($"{path}: {actual} instead of {expected}");
                }

                break;
        }
    }
}
