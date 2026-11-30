using System.Security.Cryptography;
using System.Text;

namespace Kalla.Domain.Tools;

/// <summary>The names the model sees for server tools (tools design §6.4): <c>{serverSlug}_{toolName}</c>.</summary>
public static class ToolModelNames
{
    /// <summary>The longest name a model accepts (<c>^[a-zA-Z0-9_-]{1,64}$</c>).</summary>
    public const int MaxLength = 64;

    /// <summary>The kept prefix of a longer name, before <c>_</c> and 8 hex characters of its SHA-256.</summary>
    public const int CutLength = 55;

    /// <summary>
    /// <c>{serverSlug}_{toolName}</c>; a name longer than 64 characters is cut to its first 55 + <c>_</c> + the first 8
    /// lower-case hex characters of the SHA-256 of the whole name (UTF-8). Null when the slug or the name is empty or
    /// either has a character outside <c>[a-zA-Z0-9_-]</c>: such a tool is never offered to a model (fail closed).
    /// </summary>
    public static string? For(string serverSlug, string toolName)
    {
        if (string.IsNullOrEmpty(serverSlug) || string.IsNullOrEmpty(toolName) || !IsAllowed(serverSlug) || !IsAllowed(toolName))
        {
            return null;
        }

        var name = $"{serverSlug}_{toolName}";
        if (name.Length <= MaxLength)
        {
            return name;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
        return $"{name[..CutLength]}_{hash[..8]}";
    }

    /// <summary>Whether <paramref name="name"/> matches <c>^[a-zA-Z0-9_-]{1,64}$</c>.</summary>
    public static bool IsValid(string? name) => name is { Length: > 0 and <= MaxLength } && IsAllowed(name);

    private static bool IsAllowed(string value)
    {
        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
