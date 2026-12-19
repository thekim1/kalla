using Microsoft.Extensions.Diagnostics.HealthChecks;
using Kalla.Worker.Parsing;

namespace Kalla.Worker.Engine;

/// <summary>
/// The parser as the worker sees it, for its readiness and the health page (K-1; proposal health-page, *The design* 1: only
/// the worker reaches <c>kalla-parser</c>): the parser's own <c>/health/ready</c> within 2 s. Not ready or unreachable is
/// degraded, not unhealthy: documents that need the parser wait (<c>parser.unavailable</c>) while HTML goes on, and the parser
/// warms up for minutes after a start, which must not hold the worker's readiness back. Without <c>Parser:BaseUrl</c> there is
/// no parser client, which is degraded too. The description never carries the address or an exception's text.
/// </summary>
internal sealed class ParserHealthCheck(IServiceProvider services) : IHealthCheck
{
    /// <summary>Well under the 5 s of the container's <c>--health-check</c> probe, so a hung parser cannot fail the worker's probe.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public const string Ready = "The parser is ready.";
    public const string NotReady = "The parser is not ready yet: documents that need it wait.";
    public const string Unreachable = "The parser is unreachable: documents that need it wait.";
    public const string NotConfigured = "No parser is configured (Parser:BaseUrl): documents that need it wait.";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (services.GetService(typeof(ParserClient)) is not ParserClient client)
        {
            return HealthCheckResult.Degraded(NotConfigured);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            return await client.IsReadyAsync(timeout.Token) ? HealthCheckResult.Healthy(Ready) : HealthCheckResult.Degraded(NotReady);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return HealthCheckResult.Degraded(Unreachable);
        }
    }
}
