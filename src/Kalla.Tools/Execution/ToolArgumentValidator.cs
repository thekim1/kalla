using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;

namespace Kalla.Tools.Execution;

/// <summary>The arguments' verdict: null message = valid; otherwise the message for the model and a short code for the audit.</summary>
public readonly record struct ArgumentVerdict(string? Message, string? Code)
{
    public bool IsValid => Message is null;
}

/// <summary>
/// Tool arguments against the pinned input schema (tools design §4.7 step 2): a JSON object of at most
/// <c>Tools:MaxArgumentBytes</c> (8 KiB), validated by the platform's JSON Schema 2020-12 validator,
/// <c>LateApexEarlySpeed.Json.Schema</c> (postponed V1, B-84's re-check), with a <b>50 ms</b> regex timeout per call (the
/// pipelines keep the library's 200 ms). Every keyword of 2020-12 is checked; patterns are .NET regular expressions; a
/// pattern that runs past the timeout makes the arguments invalid. No document is registered and no populator set, so an
/// external <c>$ref</c> is refused, never fetched; a schema that does not compile refuses every call. Compiled
/// validators are kept per pinned definition.
/// </summary>
public sealed class ToolArgumentValidator
{
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);

    /// <summary>The most violations put in the model's message.</summary>
    public const int MaxReported = 3;

    private const int MaxCached = 2_000;

    /// <summary>The longest validation message the model sees.</summary>
    private const int MaxMessageChars = 1_000;

    private static readonly JsonSchemaOptions Options = new() { OutputFormat = OutputFormat.List, RegexMatchTimeout = RegexTimeout };

    private readonly ConcurrentDictionary<Guid, JsonValidator?> _validators = new();

    public ArgumentVerdict Validate(Guid definitionId, JsonElement schema, JsonElement arguments, int argumentBytes, int maxBytes)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return new ArgumentVerdict("Argumenten måste vara ett JSON-objekt.", "not_object");
        }

        if (argumentBytes > maxBytes)
        {
            return new ArgumentVerdict($"Argumenten är för stora (högst {maxBytes} byte).", "too_large");
        }

        if (_validators.Count > MaxCached)
        {
            _validators.Clear();
        }

        var validator = _validators.GetOrAdd(definitionId, _ => Compile(schema));
        if (validator is null)
        {
            return new ArgumentVerdict("Verktygets schema kan inte användas.", "schema_invalid");
        }

        ValidationResult result;
        try
        {
            result = validator.Validate(arguments, Options);
        }
        catch (RegexMatchTimeoutException)
        {
            return new ArgumentVerdict("Ogiltiga argument: ett mönster tog för lång tid att kontrollera.", "pattern_timeout");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // An external $ref, which is never fetched, ends here.
            return new ArgumentVerdict("Verktygets schema kan inte användas.", "schema_invalid");
        }

        if (result.IsValid)
        {
            return default;
        }

        var message = new StringBuilder("Ogiltiga argument:");
        foreach (var error in result.ValidationErrors.Take(MaxReported))
        {
            var at = error.InstanceLocation.ToString();
            message.Append(' ').Append(string.IsNullOrEmpty(at) ? "/" : at).Append(": ").Append(error.ErrorMessage).Append('.');
        }

        for (var i = 0; i < message.Length; i++)
        {
            if (char.IsControl(message[i]))
            {
                message[i] = ' ';
            }
        }

        var text = message.ToString();
        return new ArgumentVerdict(text.Length <= MaxMessageChars ? text : text[..MaxMessageChars] + "…", "schema");
    }

    private static JsonValidator? Compile(JsonElement schema)
    {
        try
        {
            return schema.ValueKind is JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False ? new JsonValidator(schema) : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }
}
