using System.Net;
using System.Runtime.CompilerServices;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Kalla.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kalla.Infrastructure.Gateway;

/// <summary>
/// What a gateway call is made for (cost-attribution §4.1): the object's assigned gateway key, which the call runs as once
/// the gateway acts as keys (<see cref="GatewayFeatures.ActAsKey"/>), and the step and object named by event 5011.
/// Carried on the request (<see cref="GatewayRequestExtensions.For"/>) to <see cref="ResidencyCeilingHandler"/>.
/// </summary>
public sealed record GatewayCall(Guid? GatewayKeyId, string? Step = null, Guid? AssistantId = null, Guid? CollectionId = null)
{
    internal static readonly HttpRequestOptionsKey<GatewayCall> OptionsKey = new("kalla.gateway.call");
}

/// <summary>
/// The call of the work in progress (a chat turn, a Knowledge API search, a test-panel turn), for every gateway request made
/// inside it that carries none of its own: set once where the object is known, so the clients below need no parameter.
/// An async-local value: it flows into the requests awaited inside the scope and ends with it.
/// </summary>
public static class GatewayCallScope
{
    private static readonly AsyncLocal<GatewayCall?> Ambient = new();

    public static GatewayCall? Current => Ambient.Value;

    /// <summary>Makes <paramref name="call"/> current until the result is disposed (the previous one comes back then).</summary>
    public static IDisposable Begin(GatewayCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var previous = Ambient.Value;
        Ambient.Value = call;
        return new Restore(previous);
    }

    private sealed class Restore(GatewayCall? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}

/// <summary>
/// The gateway's <c>features</c> and this service's credential key's residency ceiling as this service last read them from
/// its own <c>GET /v1/fors/context</c> (identity §4.7, gateway-changes §5.2), held in memory. Empty and unknown until the
/// first answer, so no call acts as a key and every call's ceiling is <c>OnPrem</c> before then (<see cref="GatewayCeiling"/>).
/// </summary>
public sealed class GatewayFeatures
{
    public const string ActAsKeyFeature = "act-as-key";
    public const string RunMetadataFeature = "run-metadata";

    /// <summary>The context carries <c>gateway.organisation_name</c> (gateway v0.10.2; M-17 C12).</summary>
    public const string OrganisationNameFeature = "organisation-name";

    /// <summary>The context carries <c>gateway.integration_api_url</c> (gateway v0.10.2; M-17 C11).</summary>
    public const string IntegrationApiUrlFeature = "integration-api-url";

    /// <summary>The context carries <c>gateway.oidc_authority</c> (gateway setup mode, llmgateway#99; M-20 S8).</summary>
    public const string OidcAuthorityFeature = "oidc-authority";

    /// <summary>
    /// The gateway's Integration API serves the admin console's logo (<c>GET /integration/v1/branding/logo</c>; thekim1/fors
    /// after <c>v0.12.2</c>). The context itself carries no logo.
    /// </summary>
    public const string OrganisationLogoFeature = "organisation-logo";

    /// <summary>The longest provider address taken from the context: the setup wizard's own limit for the authority.</summary>
    public const int OidcAuthorityMaxLength = 500;

    private volatile HashSet<string> _features = new(StringComparer.Ordinal);
    private volatile StrongBox<Residency>? _credentialMaximum;
    private volatile string? _organisationName;
    private volatile string? _integrationApiUrl;
    private volatile string? _oidcAuthority;
    private volatile string? _version;

    public IReadOnlySet<string> Current => _features;

    /// <summary>Calls for an object with a gateway key send <c>x-fors-on-behalf-of</c> (phase 2).</summary>
    public bool ActAsKey => _features.Contains(ActAsKeyFeature);

    /// <summary>
    /// The highest residency the credential key allows (the context's <c>key.allowed_residencies</c>; Decisions "Residency per
    /// level", M-17 C9), or null until the first context answer.
    /// </summary>
    public Residency? CredentialMaximum => _credentialMaximum?.Value;

    /// <summary>
    /// The organisation's name from the gateway admin console's branding (the context's <c>gateway.organisation_name</c>,
    /// feature <see cref="OrganisationNameFeature"/>; M-17 C12), trimmed; null when the gateway has none, lacks the feature,
    /// or before the first context answer. Shown in the admin UI before sign-in, so it is not a secret.
    /// </summary>
    public string? OrganisationName => _organisationName;

    /// <summary>The gateway serves its admin console's logo on the Integration API (<see cref="OrganisationLogoFeature"/>).</summary>
    public bool OrganisationLogo => _features.Contains(OrganisationLogoFeature);

    /// <summary>
    /// The gateway's Integration API base address, ending in <c>/integration/v1</c> (the context's
    /// <c>gateway.integration_api_url</c>, feature <see cref="IntegrationApiUrlFeature"/>; M-17 C11): kalla-admin's cost and
    /// budget read-back. Null when the gateway has none set, lacks the feature, or before the first context answer.
    /// </summary>
    public string? IntegrationApiUrl => _integrationApiUrl;

    /// <summary>
    /// The address of the sign-in provider the gateway's admin console uses (the context's <c>gateway.oidc_authority</c>, feature
    /// <see cref="OidcAuthorityFeature"/>; identity design §19), trimmed: the setup wizard's suggestion for kalla-admin's own
    /// authority, never a sign-in value by itself. Null when the gateway has none, lacks the feature, sends something that is not
    /// an absolute <c>https</c> address without user information (<see cref="ValidOidcAuthority"/>), or before the first context answer.
    /// </summary>
    public string? OidcAuthority => _oidcAuthority;

    /// <summary>
    /// The gateway's version (the context's <c>gateway.version</c>), trimmed and at most 50 characters; null when the gateway
    /// sends none or before the first context answer. Shown to signed-in users under <i>Your access</i>.
    /// </summary>
    public string? Version => _version;

    /// <summary>Sets <see cref="Version"/>: an empty, overlong or control-character value is none.</summary>
    public void UpdateVersion(string? version)
    {
        var trimmed = version?.Trim();
        _version = string.IsNullOrEmpty(trimmed) || trimmed.Length > 50 || trimmed.Any(char.IsControl) ? null : trimmed;
    }

    public void Update(IEnumerable<string> features) => _features = new HashSet<string>(features, StringComparer.Ordinal);

    /// <summary>
    /// What the context says about the gateway besides its features: <paramref name="organisationName"/> counts only under
    /// <see cref="OrganisationNameFeature"/>, <paramref name="integrationApiUrl"/> only under <see cref="IntegrationApiUrlFeature"/>
    /// and <paramref name="oidcAuthority"/> only under <see cref="OidcAuthorityFeature"/> (call <see cref="Update"/> first); an
    /// empty one is none, and so is an authority that <see cref="ValidOidcAuthority"/> refuses.
    /// </summary>
    public void UpdateGateway(string? organisationName, string? integrationApiUrl, string? oidcAuthority)
    {
        _organisationName = _features.Contains(OrganisationNameFeature) && !string.IsNullOrWhiteSpace(organisationName) ? organisationName.Trim() : null;
        _integrationApiUrl = _features.Contains(IntegrationApiUrlFeature) && !string.IsNullOrWhiteSpace(integrationApiUrl) ? integrationApiUrl.Trim() : null;
        _oidcAuthority = _features.Contains(OidcAuthorityFeature) ? ValidOidcAuthority(oidcAuthority) : null;
    }

    /// <summary>
    /// <paramref name="value"/> trimmed when it is an absolute <c>https</c> address with a host, without user information or control
    /// characters, and at most <see cref="OidcAuthorityMaxLength"/> characters long; else null. The gateway sends only such an address,
    /// but the value is offered in a security-relevant form, so it is checked here again.
    /// </summary>
    public static string? ValidOidcAuthority(string? value)
    {
        var trimmed = value?.Trim();
        return !string.IsNullOrEmpty(trimmed) && trimmed.Length <= OidcAuthorityMaxLength && !trimmed.Any(char.IsControl) &&
               Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host) &&
               string.IsNullOrEmpty(uri.UserInfo)
            ? trimmed
            : null;
    }

    /// <summary>The credential key's ceiling from its <c>allowed_residencies</c> (<see cref="HighestOf"/>).</summary>
    public void UpdateCredentialResidencies(IReadOnlyList<string> allowedResidencies) =>
        _credentialMaximum = new StrongBox<Residency>(HighestOf(allowedResidencies));

    /// <summary>
    /// The highest of <paramref name="residencies"/>: an empty list allows every residency (<c>External</c>, the gateway's
    /// rule), and a list with no value this service knows allows none it can use (<c>OnPrem</c>, fail closed).
    /// </summary>
    public static Residency HighestOf(IReadOnlyList<string> residencies)
    {
        ArgumentNullException.ThrowIfNull(residencies);
        if (residencies.Count == 0)
        {
            return Residency.External;
        }

        var known = residencies.Select(r => ResidencyCeiling.TryParse(r, out var residency) ? residency : (Residency?)null).Where(r => r is not null).ToList();
        return known.Count == 0 ? Residency.OnPrem : known.Max()!.Value;
    }
}

/// <summary>
/// Reads this service's own <c>GET /v1/fors/context</c> with its credential key at start and every
/// <see cref="GatewayOptions.ContextInterval"/>, with <c>If-None-Match</c>, into <see cref="GatewayFeatures"/> (identity §4.7), and
/// ahead of the interval when a caller asks (<see cref="EnsureFirstReadAsync"/>, <see cref="RefreshAsync"/>). Off without a gateway
/// or a key. A failed read keeps the last features.
/// </summary>
public sealed partial class GatewayContextReader(
    IHttpClientFactory clients, GatewayFeatures features, IOptionsMonitor<GatewayOptions> options, TimeProvider time, ILogger<GatewayContextReader> logger) : BackgroundService
{
    public const string HttpClientName = "gateway-context";

    /// <summary>How often a service without its credential key checks for one (the secret files reload on change).</summary>
    public static readonly TimeSpan KeyWait = TimeSpan.FromSeconds(15);

    /// <summary>The shortest time between two reads asked for ahead of the interval (<see cref="RefreshAsync"/>), per instance.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly SemaphoreSlim _reading = new(1, 1);
    private string? _etag;
    private long _lastFirstReadAt = long.MinValue;
    private long _lastRefreshAt = long.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(options.CurrentValue.BaseUrl))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            // A key added after the start (a secret file written by a stack update) is picked up within KeyWait.
            if (string.IsNullOrEmpty(options.CurrentValue.Key))
            {
                await Task.Delay(KeyWait, time, stoppingToken);
                continue;
            }

            await ReadAsync(stoppingToken);
            await Task.Delay(options.CurrentValue.ContextInterval, time, stoppingToken);
        }
    }

    /// <summary>
    /// Waits for the first context answer when none has come yet (<see cref="GatewayCeiling"/>, so a call right after the
    /// start does not run at <c>OnPrem</c>): one read for all waiting callers, bounded by <paramref name="wait"/>, and at most
    /// once per <see cref="KeyWait"/> while the gateway does not answer.
    /// </summary>
    public async Task EnsureFirstReadAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        if (features.CredentialMaximum is not null)
        {
            return;
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(wait);
        try
        {
            await _reading.WaitAsync(bounded.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var now = time.GetTimestamp();
            if (features.CredentialMaximum is null &&
                (_lastFirstReadAt == long.MinValue || time.GetElapsedTime(_lastFirstReadAt, now) >= KeyWait))
            {
                _lastFirstReadAt = now;
                try
                {
                    await ReadCoreAsync(bounded.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The wait ran out (a gateway that hangs, #691 review): the caller goes on at OnPrem, never with a bare
                    // TaskCanceledException.
                }
            }
        }
        finally
        {
            _reading.Release();
        }
    }

    /// <summary>
    /// Reads the context now, ahead of the interval, for a caller whose answer depends on a value the gateway may have changed since
    /// the last read (the setup wizard's suggested authority, identity design §19): one read for all waiting callers, at most once per
    /// <see cref="RefreshInterval"/>, and bounded by <paramref name="wait"/>, after which the caller goes on with the features as they
    /// are. A failed or cut-off read keeps the last features. Off without a gateway or a key.
    /// </summary>
    public async Task RefreshAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        var gateway = options.CurrentValue;
        if (string.IsNullOrWhiteSpace(gateway.BaseUrl) || string.IsNullOrEmpty(gateway.Key) || !RefreshDue(time.GetTimestamp()))
        {
            return;
        }

        using var timeout = new CancellationTokenSource(wait, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await _reading.WaitAsync(bounded.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            // A caller that waited behind another's refresh finds it done and does not read again.
            var now = time.GetTimestamp();
            if (RefreshDue(now))
            {
                Interlocked.Exchange(ref _lastRefreshAt, now);
                try
                {
                    await ReadCoreAsync(bounded.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The wait ran out: the caller goes on with the last features; the next refresh is due after the interval.
                }
            }
        }
        finally
        {
            _reading.Release();
        }
    }

    private bool RefreshDue(long now)
    {
        var last = Interlocked.Read(ref _lastRefreshAt);
        return last == long.MinValue || time.GetElapsedTime(last, now) >= RefreshInterval;
    }

    /// <summary>One read; never throws except on shutdown. Returns whether the features are current.</summary>
    public async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        await _reading.WaitAsync(cancellationToken);
        try
        {
            return await ReadCoreAsync(cancellationToken);
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task<bool> ReadCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("v1/fors/context", UriKind.Relative));
            if (_etag is not null)
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", _etag);
            }

            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return true;
            }

            response.EnsureSuccessStatusCode();
            var context = await response.Content.ReadFromJsonAsync<ContextFeatures>(Json, cancellationToken);
            features.Update(context?.Gateway?.Features ?? []);
            features.UpdateGateway(context?.Gateway?.OrganisationName, context?.Gateway?.IntegrationApiUrl, context?.Gateway?.OidcAuthority);
            features.UpdateVersion(context?.Gateway?.Version);
            // The credential key's residencies bound every call's ceiling (Decisions "Residency per level", M-17 C9); an
            // answer without them keeps the ceiling as it was (unknown: OnPrem).
            if (context?.Key?.AllowedResidencies is { } residencies)
            {
                features.UpdateCredentialResidencies(residencies);
            }

            _etag = response.Headers.ETag?.ToString();
            LogRead(logger, string.Join(", ", features.Current.Order(StringComparer.Ordinal)),
                features.CredentialMaximum is { } maximum ? ResidencyCeiling.ToHeader(maximum) : "unknown");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, ex.GetType().Name, (ex as HttpRequestException)?.StatusCode is { } status ? (int)status : null);
            return false;
        }
    }

    private sealed record ContextFeatures(ContextGatewayPart? Gateway, ContextKeyPart? Key);

    private sealed record ContextKeyPart(IReadOnlyList<string>? AllowedResidencies);

    private sealed record ContextGatewayPart(IReadOnlyList<string>? Features, string? OrganisationName, string? IntegrationApiUrl, string? OidcAuthority, string? Version);

    [LoggerMessage(LogLevel.Information, "Gateway features: {Features}; the credential key's ceiling: {Ceiling}")]
    private static partial void LogRead(ILogger logger, string features, string ceiling);

    [LoggerMessage(LogLevel.Warning, "Reading the gateway context failed ({Error}, HTTP {Status}); the last features are kept")]
    private static partial void LogFailed(ILogger logger, string error, int? status);
}

/// <summary>
/// The gateway refused the object's assigned key on a call made as it (gateway-changes §5.7): <c>403 delegation_not_allowed</c>,
/// <c>403 key_disabled</c>, <c>403 key_revoked</c>/<c>key_expired</c> (gateway v0.10.1) or <c>402 budget_exceeded</c> (with the gateway's
/// <see cref="GatewayMessage"/>). Final for the call; never retried. Callers map it (B-44, A-34).
/// </summary>
public sealed class GatewayKeyRefusedException(int status, string code, string? gatewayMessage, Guid gatewayKeyId)
    : HttpRequestException($"The gateway refused the key {gatewayKeyId}: {status} {code}.", null, (HttpStatusCode)status)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? GatewayMessage { get; } = gatewayMessage;
    public Guid GatewayKeyId { get; } = gatewayKeyId;

    /// <summary>The refusals that mean the object's key cannot be used now (gateway-changes §5.7).</summary>
    public static bool IsKeyRefusal(int status, string? code) => (status, code) switch
    {
        // From gateway v0.10.1 every refusal of the acted key is 403; a 401 is always the credential key's own (#580).
        (403, "delegation_not_allowed" or "key_disabled" or "key_revoked" or "key_expired") => true,
        (402, _) => true,
        _ => false,
    };
}

/// <summary>
/// A <c>2xx</c> or <c>304</c> answer to a call made as an assigned key without the key's echo, or with another id (event
/// 5011): the answer was discarded before use.
/// </summary>
public sealed class GatewayDelegationEchoException(Guid gatewayKeyId, string? echo)
    : HttpRequestException($"The gateway did not echo the key {gatewayKeyId} (echo: '{echo ?? "(missing)"}'); the answer was discarded.")
{
    public Guid GatewayKeyId { get; } = gatewayKeyId;
    public string? Echo { get; } = echo;
}
