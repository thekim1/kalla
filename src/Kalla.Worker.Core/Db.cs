using System.Diagnostics.CodeAnalysis;
using Npgsql;

namespace Kalla.Worker;

/// <summary>Plain-SQL helpers of the worker's stores: positional parameters and text forms of the enums.</summary>
public static class Db
{
    public static NpgsqlParameter<T> P<T>(T value) => new() { TypedValue = value };

    public static byte[] Bytes(string hex) => Convert.FromHexString(hex);

    public static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    /// <summary>The lower-case text a CHECK constraint lists (<c>Pending</c> → <c>pending</c>).</summary>
    public static string Text<TEnum>(TEnum value) where TEnum : struct, Enum => value.ToString().ToLowerInvariant();

    public static TEnum Enum<TEnum>(string text) where TEnum : struct, Enum => System.Enum.Parse<TEnum>(text, ignoreCase: true);

    public static DateTimeOffset? Utc(DateTimeOffset? value) => value?.ToUniversalTime();

    public static T? Nullable<T>(NpgsqlDataReader reader, int ordinal) where T : struct =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);

    [SuppressMessage("Naming", "CA1720", Justification = "The reader's column type, as Nullable<T> beside it; was internal before #511.")]
    public static string? String(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
