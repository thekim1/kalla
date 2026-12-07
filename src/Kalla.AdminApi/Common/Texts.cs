namespace Kalla.AdminApi.Common;

/// <summary>Text helpers the features share.</summary>
public static class Texts
{
    /// <summary><paramref name="text"/> cut to at most <paramref name="max"/> characters (null stays null).</summary>
    public static string? Cut(string? text, int max) => text is { Length: var n } && n > max ? text[..max] : text;
}
