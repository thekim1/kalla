using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Tools.Audit;
using Kalla.Tools.Auth;
using Kalla.Tools.Connections;
using Kalla.Tools.RateLimits;

namespace Kalla.Tools.Execution;

/// <summary>
/// The in-process tool hub (tools design §2.3, §4.7–§4.11): for each call, in order,
/// <list type="number">
/// <item>the policy re-check: <see cref="ToolPolicy.Authorize"/> over the run's own state and snapshot, then this
/// process's registry (the pinned, approved definition the model saw, not disabled after drift, read-only, clearance and
/// result level within the run's level); a refusal is <c>denied</c> + 5002 (or <c>level_refused</c> + 5015);</item>
/// <item>the arguments: a JSON object of at most 8 KiB, valid against the pinned input schema (<c>invalid_arguments</c>);</item>
/// <item>the three rate limits (<c>rate_limited</c>), then the server's bulkhead and circuit (<c>unavailable</c>);</item>
/// <item>the call on the pooled client with the earlier of the run's deadline and the server's <c>TimeoutMs</c>, the
/// response capped at <c>MaxResponseBytes</c> (<c>too_large</c> + 5015); no retry once a request reached the server, one
/// only when the connection could not be made and the pinned annotations say read-only and idempotent;</item>
/// <item>the result normalised (§4.8, 5014 for neutralised tags), one audit row queued for every outcome (§9.1), the
/// metrics and the <c>rag.tools.call</c> span (§10).</item>
/// </list>
/// The model sees a fixed Swedish text for every outcome but <c>ok</c>, <c>tool_error</c> and <c>invalid_arguments</c>
/// (§4.11). Arguments and results never reach logs, traces, metrics or the audit.
/// </summary>
public sealed partial class InProcessToolHub(
    IToolRegistrySource registries, McpClientPool pool, ToolDisableList disabled, ToolArgumentValidator validator, ToolRateLimiter limiter,
    ServerBulkheads bulkheads, ToolCallAuditWriter audit, ToolAuditHmac hmac, ToolSecurityEvents events, ToolMetrics metrics,
    IOptions<ToolsOptions> options, TimeProvider time, ILogger<InProcessToolHub> logger) : IToolHub
{
    /// <summary>The longest a call may take, whatever <c>ToolServers.TimeoutMs</c> says (tools design §4.7 step 4).</summary>
    public const int MaxTimeoutMs = 30_000;

    /// <summary>The fixed texts the model sees (tools design §4.11).</summary>
    public static class Texts
    {
        public const string Denied = "Verktyget är inte tillgängligt.";
        public const string RateLimited = "Verktyget är tillfälligt överbelastat.";
        public const string Timeout = "Verktyget svarade inte i tid.";
        public const string Unavailable = "Verktyget är inte tillgängligt just nu.";
        public const string TooLarge = "Svaret från verktyget var för stort.";
        public const string ProtocolError = "Verktyget gav ett felaktigt svar.";

        public static string For(string outcome) => outcome switch
        {
            ToolCallOutcomes.Denied or ToolCallOutcomes.LevelRefused => Denied,
            ToolCallOutcomes.RateLimited => RateLimited,
            ToolCallOutcomes.Timeout => Timeout,
            ToolCallOutcomes.TooLarge => TooLarge,
            ToolCallOutcomes.ProtocolError => ProtocolError,
            _ => Unavailable,
        };
    }

    public async Task<ToolCallOutcome> CallAsync(ToolCallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = time.GetUtcNow();
        var watch = Stopwatch.StartNew();
        using var activity = ToolMetrics.Source.StartActivity("rag.tools.call");
        activity?.SetTag("rag.tool.id", request.ToolId.ToString("D"));
        var raw = request.Arguments.ValueKind == JsonValueKind.Undefined ? "" : request.Arguments.GetRawText();
        var call = new Call(request, Encoding.UTF8.GetByteCount(raw));
        try
        {
            await ExecuteAsync(call, cancellationToken);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The run was cancelled: the call is audited as a timeout and the cancellation goes on.
            call.End(ToolCallOutcomes.Timeout, Texts.Timeout, "cancelled");
            Finish(call, started, watch, activity);
            throw;
        }
        catch (Exception e)
        {
            // Anything the steps did not map (the registry unreadable, say) is the tool being unavailable, still audited.
            LogUnexpected(logger, request.ToolId, e.GetType().Name);
            call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, "error");
        }

        return Finish(call, started, watch, activity);
    }

    private async Task ExecuteAsync(Call call, CancellationToken cancellationToken)
    {
        var request = call.Request;
        var context = request.Context;
        var registry = await registries.GetAsync(cancellationToken);
        call.Tool = registry.Catalog.Tools.GetValueOrDefault(request.ToolId) ?? context.Config.ToolCatalog.Tools.GetValueOrDefault(request.ToolId);
        call.Server = call.Tool is null ? null : registry.Server(call.Tool.ServerId) ?? context.Config.ToolCatalog.Servers.GetValueOrDefault(call.Tool.ServerId);

        // 1. Policy.
        if (Refusal(request, registry) is { } reason)
        {
            events.Denied(context, request.ToolId, reason);
            LogDenied(logger, request.ToolId, reason);
            call.End(ToolCallOutcomes.Denied, Texts.Denied, reason);
            return;
        }

        var tool = call.Tool!;
        var server = call.Server!;
        var definition = registry.Pinned(tool)!;
        if (!ToolLevels.ResultWithin(server, context.EffectiveLevel))
        {
            events.ResultRefused(server, tool.Id, ToolCallOutcomes.LevelRefused, null, context.EffectiveLevel);
            call.End(ToolCallOutcomes.LevelRefused, Texts.Denied, "result_level");
            return;
        }

        // 2. Arguments.
        var verdict = validator.Validate(definition.Id, definition.InputSchema, request.Arguments, call.ArgumentsBytes, options.Value.MaxArgumentBytes);
        Dictionary<string, JsonElement>? arguments = null;
        if (verdict.IsValid && !TryArguments(request.Arguments, out arguments))
        {
            verdict = new ArgumentVerdict("Ogiltiga argument: ett namn förekommer två gånger.", "duplicate_property");
        }

        if (!verdict.IsValid)
        {
            call.End(ToolCallOutcomes.InvalidArguments, verdict.Message!, verdict.Code);
            return;
        }

        // 3. Rate limits, then the bulkhead.
        if (await limiter.TryAcquireAsync(tool, context.ClientId, context.SubjectId, ToolRateLimiter.DefaultCallsPerMinutePerUser, cancellationToken) is { } scope)
        {
            metrics.RateLimited(scope);
            LogRateLimited(logger, tool.Id, scope);
            call.End(ToolCallOutcomes.RateLimited, Texts.RateLimited, scope);
            return;
        }

        if (disabled.IsServerDisabled(server.Id, time.GetUtcNow()))
        {
            call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, "server_disabled");
            return;
        }

        var (lease, refusal) = await bulkheads.For(server.Id, server.MaxConcurrentCalls).TryEnterAsync(cancellationToken);
        if (lease is null)
        {
            if (refusal == BulkheadRefusal.Full)
            {
                metrics.BulkheadRejected();
            }

            call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, refusal == BulkheadRefusal.Full ? "bulkhead_full" : "circuit_open");
            return;
        }

        using (lease)
        {
            // 4.–7. The call.
            await CallServerAsync(call, registry, tool, server, definition, arguments!, cancellationToken);
            // Only a request that was tried counts against the circuit: a run past its deadline says nothing of the server.
            if (!call.Attempted)
            {
                // Neither success nor failure; the lease's disposal frees the slot (and a half-open trial).
            }
            else if (call.Outcome is ToolCallOutcomes.Unavailable or ToolCallOutcomes.Timeout)
            {
                if (lease.Failed())
                {
                    metrics.CircuitOpened();
                    LogCircuitOpened(logger, server.Id);
                }
            }
            else
            {
                lease.Succeeded();
            }
        }
    }

    private async Task CallServerAsync(Call call, ToolRegistrySnapshot registry, ToolEntry tool, ToolServerEntry server, ToolDefinitionEntry definition,
        Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken)
    {
        var context = call.Request.Context;
        var now = time.GetUtcNow();
        var budget = TimeSpan.FromMilliseconds(Math.Clamp(server.TimeoutMs, 1, MaxTimeoutMs));
        if (context.Deadline - now < budget)
        {
            budget = context.Deadline - now;
        }

        if (budget <= TimeSpan.Zero)
        {
            call.End(ToolCallOutcomes.Timeout, Texts.Timeout, "deadline");
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(budget);
        var scope = new ToolCallScope(Math.Max(1, server.MaxResponseBytes));
        var retryable = definition.Annotations is { ReadOnlyHint: true, IdempotentHint: true };
        var parameters = new CallToolRequestParams { Name = tool.Name, Arguments = arguments };
        CallToolResult result;
        call.Attempted = true;
        for (var attempt = 0; ; attempt++)
        {
            // The scope spans the connection too, so a TCP connection the guard could not make is known even when the SDK
            // reports it only as an initialisation timeout; the response cap applies to the tools/call alone.
            scope.ResetConnectFailure();
            try
            {
                using (scope.Enter())
                {
                    result = await pool.UseAsync(server, registry, async (client, token) =>
                    {
                        // A verification before this call (a new connection, or Tools:VerifyInterval passed) may just have held it back.
                        if (disabled.IsDisabled(tool))
                        {
                            throw new ToolHeldBackException();
                        }

                        using (scope.Cap())
                        {
                            return await client.CallToolAsync(parameters, token);
                        }
                    }, retryOnStaleClient: retryable, timeout.Token);
                }

                break;
            }
            catch (Exception e) when (attempt == 0 && retryable && !timeout.IsCancellationRequested && (scope.ConnectFailed || IsConnectFailure(e)))
            {
                LogRetry(logger, server.Id);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                Failed(call, server, tool, scope, e, timeout.IsCancellationRequested);
                return;
            }
        }

        call.ResultBytes = scope.Bytes;
        metrics.McpRequest("tools/call", "ok");
        var normalised = CallResultNormaliser.Normalise(result, ToolModelNames.For(server.Slug, tool.Name) ?? tool.Name, server, options.Value.MaxResultChars);
        events.Neutralised(tool.Id, normalised.NeutralisedTags);
        if (normalised.DroppedBlocks > 0)
        {
            LogDroppedContent(logger, tool.Id, normalised.DroppedBlocks);
        }

        call.Structured = result.IsError == true ? null : normalised.Structured;
        call.Truncated = normalised.Truncated;
        call.End(result.IsError == true ? ToolCallOutcomes.ToolError : ToolCallOutcomes.Ok, normalised.ModelText, result.IsError == true ? "is_error" : null);
    }

    /// <summary>Maps a failed call to its outcome (tools design §4.11).</summary>
    private void Failed(Call call, ToolServerEntry server, ToolEntry tool, ToolCallScope scope, Exception e, bool timedOut)
    {
        call.ResultBytes = scope.Bytes;
        var context = call.Request.Context;
        if (scope.TooLarge || Find<ToolResponseTooLargeException>(e) is not null)
        {
            events.ResultRefused(server, tool.Id, ToolCallOutcomes.TooLarge, scope.Bytes, context.EffectiveLevel);
            call.End(ToolCallOutcomes.TooLarge, Texts.TooLarge, "too_large");
        }
        else if (e is ToolHeldBackException)
        {
            events.Denied(context, tool.Id, ToolDenyReasons.Drifted);
            call.End(ToolCallOutcomes.Denied, Texts.Denied, ToolDenyReasons.Drifted);
            return;
        }
        else if (timedOut && e is OperationCanceledException)
        {
            call.End(ToolCallOutcomes.Timeout, Texts.Timeout, "timeout");
        }
        else if (McpClientPool.Refusal(e) is ToolAuthException auth)
        {
            call.End(ToolCallOutcomes.AuthFailed, Texts.Unavailable, auth.Code);
        }
        else if (McpClientPool.Refusal(e) is ToolConnectionException connection)
        {
            if (connection.Code == ToolConnectionException.TooManyTools)
            {
                events.ResultRefused(server, tool.Id, ToolCallOutcomes.ProtocolError, null, context.EffectiveLevel);
                call.End(ToolCallOutcomes.ProtocolError, Texts.ProtocolError, connection.Code);
            }
            else
            {
                call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, connection.Code);
            }
        }
        else if (Find<HttpRequestException>(e) is { } http)
        {
            if (http.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                call.End(ToolCallOutcomes.AuthFailed, Texts.Unavailable, http.StatusCode == HttpStatusCode.Unauthorized ? ToolRefusals.Unauthorized : ToolRefusals.Forbidden);
            }
            else
            {
                call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, http.StatusCode is { } status ? $"http_{(int)status}" : $"http_{http.HttpRequestError}");
            }
        }
        else if (e is ClientTransportClosedException || Find<ClientTransportClosedException>(e) is not null)
        {
            call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, "transport_closed");
        }
        else if (e is McpException or JsonException or InvalidOperationException or FormatException)
        {
            events.ResultRefused(server, tool.Id, ToolCallOutcomes.ProtocolError, scope.Bytes, context.EffectiveLevel);
            call.End(ToolCallOutcomes.ProtocolError, Texts.ProtocolError, e is McpProtocolException protocol ? $"rpc_{(int)protocol.ErrorCode}" : "malformed");
        }
        else
        {
            call.End(ToolCallOutcomes.Unavailable, Texts.Unavailable, "error");
        }

        metrics.McpRequest("tools/call", call.Outcome!);
        LogCallFailed(logger, tool.Id, server.Id, call.Outcome!, call.ErrorCode ?? "-", e.GetType().Name);
    }

    /// <summary>
    /// Why the call may not go ahead (a 5002 reason), or null: the run's own policy first (the same function as the
    /// listing, §5.2), then this process's registry, which may know more (a newer pin, a drift hold, §4.4).
    /// </summary>
    private string? Refusal(ToolCallRequest request, ToolRegistrySnapshot registry)
    {
        var context = request.Context;
        var config = context.Config;
        var catalog = config.ToolCatalog;
        if (!catalog.Tools.TryGetValue(request.ToolId, out var runTool) || !catalog.Servers.TryGetValue(runTool.ServerId, out var runServer)
            || ToolModelNames.For(runServer.Slug, runTool.Name) is not { } name)
        {
            return ToolDenyReasons.NotAllowed;
        }

        var binding = ToolPolicy.Authorize(context.Run, config, name);
        if (binding is null || binding.ToolId != request.ToolId || binding.DefinitionId != request.DefinitionId)
        {
            return Diagnose(context, catalog, runTool, runServer, request.DefinitionId);
        }

        if (!registry.Catalog.Tools.TryGetValue(request.ToolId, out var tool) || registry.Server(tool.ServerId) is not { } server)
        {
            return ToolDenyReasons.NotAllowed;
        }

        var pinned = registry.Pinned(tool);
        if (pinned is null)
        {
            // Nothing pinned this process knows of: a different pin is drift, a missing definition is not approved.
            return tool.PinnedDefinitionId != request.DefinitionId ? ToolDenyReasons.Drifted : ToolDenyReasons.Unapproved;
        }

        if (!options.Value.AllowWrite && (tool.RiskLevel != ToolRiskLevels.Read || ToolRiskLevels.FromAnnotations(pinned.Annotations) != ToolRiskLevels.Read))
        {
            return ToolDenyReasons.WriteDisabled;
        }

        if (tool.PinnedDefinitionId != request.DefinitionId || disabled.IsDisabled(tool))
        {
            return ToolDenyReasons.Drifted;
        }

        if (pinned is not { IsApproved: true })
        {
            return ToolDenyReasons.Unapproved;
        }

        if (!ToolPolicy.IsUsable(tool, registry.Catalog))
        {
            return ToolDenyReasons.NotAllowed;
        }

        return ToolLevels.MayReceive(server, context.EffectiveLevel) ? null : ToolDenyReasons.Clearance;
    }

    /// <summary>The most specific reason the run's policy refused the tool.</summary>
    private static string Diagnose(ToolCallContext context, ToolCatalog catalog, ToolEntry tool, ToolServerEntry server, Guid definitionId)
    {
        if (!context.Config.Clients.TryGetValue(context.ClientId, out var client) || client.ToolPolicy != ClientToolPolicies.Read)
        {
            return ToolDenyReasons.ClientToolPolicy;
        }

        var pinned = tool.PinnedDefinitionId is { } id ? catalog.Definitions.GetValueOrDefault(id) : null;
        if (tool.RiskLevel != ToolRiskLevels.Read || (pinned is not null && ToolRiskLevels.FromAnnotations(pinned.Annotations) != ToolRiskLevels.Read))
        {
            return ToolDenyReasons.WriteDisabled;
        }

        if (pinned is not { IsApproved: true })
        {
            return ToolDenyReasons.Unapproved;
        }

        if (pinned.Id != definitionId || context.Run.DisabledToolIds?.Contains(tool.Id) == true)
        {
            return ToolDenyReasons.Drifted;
        }

        if (!(tool.AllDepartments || tool.GrantedDepartments.Contains(context.DepartmentId)))
        {
            return ToolDenyReasons.GrantMissing;
        }

        if (!ToolLevels.MayReceive(server, context.EffectiveLevel) || !ToolLevels.ResultWithin(server, context.EffectiveLevel))
        {
            return ToolDenyReasons.Clearance;
        }

        return ToolDenyReasons.NotAllowed;
    }

    private ToolCallOutcome Finish(Call call, DateTimeOffset started, Stopwatch watch, Activity? activity)
    {
        var request = call.Request;
        var context = request.Context;
        var duration = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
        var outcome = call.Outcome ?? ToolCallOutcomes.Unavailable;
        activity?.SetTag("rag.tool.server_id", call.Server?.Id.ToString("D"));
        activity?.SetTag("rag.tool.outcome", outcome);
        if (outcome is not (ToolCallOutcomes.Ok or ToolCallOutcomes.ToolError or ToolCallOutcomes.InvalidArguments))
        {
            activity?.SetStatus(ActivityStatusCode.Error, outcome);
        }

        metrics.Call(outcome, watch.Elapsed.TotalMilliseconds, call.ResultBytes ?? 0);
        var level = Classification.IsValid(context.EffectiveLevel) ? context.EffectiveLevel : Classification.Sensitive;
        audit.Enqueue(new ToolCallEvent
        {
            Timestamp = started,
            AssistantId = context.AssistantId,
            ToolServerId = call.Server?.Id ?? Guid.Empty,
            ToolId = request.ToolId,
            DefinitionId = request.DefinitionId,
            SkillVersionId = context.SkillVersionId,
            SubjectId = context.SubjectId.Length <= 200 ? context.SubjectId : context.SubjectId[..200],
            ClientId = context.ClientId,
            ConversationId = context.ConversationId,
            RunId = context.RunId,
            CallIndex = (short)Math.Clamp(context.CallIndex, short.MinValue, short.MaxValue),
            Classification = level,
            ResultLevel = call.Server?.ResultClassification is { } result && Classification.IsValid(result) ? result : null,
            DurationMs = duration,
            Outcome = outcome,
            ErrorCode = call.ErrorCode is { Length: > 50 } code ? code[..50] : call.ErrorCode,
            Truncated = call.Truncated,
            ArgumentsBytes = call.ArgumentsBytes,
            ResultBytes = call.ResultBytes,
            ArgumentsHmac = ArgumentsHmac(request.Arguments),
        });

        return new ToolCallOutcome(outcome, call.ModelText ?? Texts.For(outcome), call.Structured, call.Truncated, call.ResultBytes ?? 0, duration,
            call.Server?.ResultClassification, call.ErrorCode);
    }

    /// <summary>The audit's argument hash; null rather than an exception, so the row is always written.</summary>
    private byte[]? ArgumentsHmac(JsonElement arguments)
    {
        try
        {
            return hmac.Arguments(arguments);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            LogHmacFailed(logger, e.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(LogLevel.Error, "The tool-call audit's argument hash could not be computed ({Error}); the row is written without it")]
    private static partial void LogHmacFailed(ILogger logger, string error);

    private static bool TryArguments(JsonElement arguments, out Dictionary<string, JsonElement> result)
    {
        result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            if (!result.TryAdd(property.Name, property.Value.Clone()))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The connection could not be made, so the request never reached the server (tools design §4.7 step 6).</summary>
    private static bool IsConnectFailure(Exception e) =>
        Find<HttpRequestException>(e) is { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError, StatusCode: null };

    private static T? Find<T>(Exception e)
        where T : Exception
    {
        for (var current = e; current is not null; current = current.InnerException)
        {
            if (current is T match)
            {
                return match;
            }

            if (current is AggregateException aggregate && aggregate.InnerExceptions.Select(Find<T>).FirstOrDefault(x => x is not null) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }

    [LoggerMessage(LogLevel.Error, "Tool call to {ToolId} failed unexpectedly ({Error})")]
    private static partial void LogUnexpected(ILogger logger, Guid toolId, string error);

    [LoggerMessage(LogLevel.Information, "Tool call to {ToolId} denied: {Reason}")]
    private static partial void LogDenied(ILogger logger, Guid toolId, string reason);

    [LoggerMessage(LogLevel.Information, "Tool call to {ToolId} rate limited ({Scope})")]
    private static partial void LogRateLimited(ILogger logger, Guid toolId, string scope);

    [LoggerMessage(LogLevel.Warning, "The circuit of tool server {ToolServerId} opened")]
    private static partial void LogCircuitOpened(ILogger logger, Guid toolServerId);

    [LoggerMessage(LogLevel.Information, "Tool server {ToolServerId} could not be reached; retrying once (read-only, idempotent)")]
    private static partial void LogRetry(ILogger logger, Guid toolServerId);

    [LoggerMessage(LogLevel.Warning, "Tool call to {ToolId} on tool server {ToolServerId} ended {Outcome} ({ErrorCode}, {Error})")]
    private static partial void LogCallFailed(ILogger logger, Guid toolId, Guid toolServerId, string outcome, string errorCode, string error);

    [LoggerMessage(LogLevel.Information, "Normalisation replaced {Count} content blocks of a result of tool {ToolId}")]
    private static partial void LogDroppedContent(ILogger logger, Guid toolId, int count);

    /// <summary>One call's state as the steps fill it.</summary>
    private sealed class Call(ToolCallRequest request, int argumentsBytes)
    {
        public ToolCallRequest Request { get; } = request;

        public int ArgumentsBytes { get; } = argumentsBytes;

        public ToolEntry? Tool { get; set; }

        public ToolServerEntry? Server { get; set; }

        public string? Outcome { get; private set; }

        public string? ModelText { get; private set; }

        public string? ErrorCode { get; private set; }

        public JsonElement? Structured { get; set; }

        public bool Truncated { get; set; }

        /// <summary>Null when no request was sent.</summary>
        public int? ResultBytes { get; set; }

        /// <summary>A request to the server was tried (the circuit counts only these).</summary>
        public bool Attempted { get; set; }

        public void End(string outcome, string modelText, string? errorCode)
        {
            Outcome = outcome;
            ModelText = modelText;
            ErrorCode = errorCode;
        }
    }

    /// <summary>A verification just before the call held the tool back (unexpected drift).</summary>
    private sealed class ToolHeldBackException : Exception
    {
        public ToolHeldBackException()
            : base("The tool was held back by the verification before the call.")
        {
        }
    }
}
