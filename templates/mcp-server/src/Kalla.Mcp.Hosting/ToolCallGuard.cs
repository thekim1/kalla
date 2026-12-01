using System.Buffers;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Hosting;

/// <summary>
/// The <c>tools/call</c> filter (tools design §8.1): arguments are checked against the tool's advertised
/// <c>inputSchema</c> with the platform's validator before the tool runs (schema-invalid input is an <c>isError</c>
/// result), an unexpected exception becomes a fixed Swedish text, and a result above
/// <see cref="ToolResults.MaxResultBytes"/> is replaced by an error. Patterns get a 50 ms match timeout (B-84's
/// re-check of postponed V1). Arguments never reach a log: an unexpected exception is logged with the tool's name and
/// the exception's type only, as its message may quote them.
/// </summary>
public sealed partial class ToolCallGuard
{
    public const string InvalidArguments = "Ogiltiga argument: uppgifterna stämmer inte med verktygets schema.";
    public const string UnknownTool = "Okänt verktyg.";
    public const string TooLarge = "Svaret blev för stort.";
    public const string Failed = "Verktyget kunde inte svara.";

    private static readonly JsonSchemaOptions ValidationOptions = new() { RegexMatchTimeout = TimeSpan.FromMilliseconds(50) };

    private readonly ConcurrentDictionary<string, JsonValidator> _validators = new(StringComparer.Ordinal);

    public McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            var name = context.Params?.Name;
            var tool = context.MatchedPrimitive as McpServerTool;
            if (tool is null && name is not null && context.Server.ServerOptions.ToolCollection is { } tools)
            {
                tools.TryGetPrimitive(name, out tool);
            }

            if (tool is null || name is null)
            {
                return ToolResults.Error(UnknownTool);
            }

            if (!IsValid(name, tool.ProtocolTool.InputSchema, context.Params!.Arguments))
            {
                return ToolResults.Error(InvalidArguments);
            }

            CallToolResult result;
            try
            {
                result = await next(context, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException and not McpProtocolException)
            {
                // The SDK would answer with its own English text; ours is Swedish and names nothing internal. The log has
                // the tool and the exception's type, never its message, its stack or the arguments.
                var logger = context.Services?.GetService<ILogger<ToolCallGuard>>() ?? NullLogger<ToolCallGuard>.Instance;
                LogToolFailed(logger, name, e.GetType().FullName ?? e.GetType().Name);
                return ToolResults.Error(Failed);
            }

            return JsonSerializer.SerializeToUtf8Bytes(result).Length > ToolResults.MaxResultBytes ? ToolResults.Error(TooLarge) : result;
        };

    /// <summary>
    /// The argument map as one JSON object, written in one pass by a <see cref="Utf8JsonWriter"/> and validated as
    /// written. No map is the empty object.
    /// </summary>
    private bool IsValid(string name, JsonElement schema, IDictionary<string, JsonElement>? arguments)
    {
        var validator = _validators.GetOrAdd(name, _ => new JsonValidator(schema));
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (key, value) in arguments ?? new Dictionary<string, JsonElement>())
            {
                writer.WritePropertyName(key);
                value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return validator.Validate(document.RootElement, ValidationOptions).IsValid;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The tool {Tool} failed with {ExceptionType}; the caller got the fixed text")]
    private static partial void LogToolFailed(ILogger logger, string tool, string exceptionType);
}
