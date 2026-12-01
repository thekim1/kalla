using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Example.Tools;

/// <summary>
/// The <c>tools/call</c> filter: arguments are checked against the tool's advertised <c>inputSchema</c> with the
/// platform's validator before the tool runs (schema-invalid input is an <c>isError</c> result, tools design §8.1), and a
/// result above <see cref="ToolResults.MaxResultBytes"/> is replaced by an error. Patterns get a 50 ms match timeout
/// (B-84's re-check of postponed V1). Arguments never reach a log.
/// </summary>
public sealed class ToolCallGuard
{
    public const string InvalidArguments = "Ogiltiga argument: uppgifterna stämmer inte med verktygets schema.";
    public const string UnknownTool = "Okänt verktyg.";
    public const string TooLarge = "Svaret blev för stort.";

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
                // The SDK would answer with its own English text; ours is Swedish and names nothing internal.
                return ToolResults.Error("Verktyget kunde inte svara.");
            }

            return JsonSerializer.SerializeToUtf8Bytes(result).Length > ToolResults.MaxResultBytes ? ToolResults.Error(TooLarge) : result;
        };

    private bool IsValid(string name, JsonElement schema, IDictionary<string, JsonElement>? arguments)
    {
        var validator = _validators.GetOrAdd(name, _ => new JsonValidator(schema));
        var instance = new JsonObject();
        foreach (var (key, value) in arguments ?? new Dictionary<string, JsonElement>())
        {
            instance[key] = JsonNode.Parse(value.GetRawText());
        }

        try
        {
            using var document = JsonDocument.Parse(instance.ToJsonString());
            return validator.Validate(document.RootElement, ValidationOptions).IsValid;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
