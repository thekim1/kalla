using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Kalla.Tools.Auth;

/// <summary>
/// The tool identity's tokens (tools design §4.6): OIDC discovery of the authority, then the <c>client_credentials</c>
/// grant as <c>Tools:ClientId</c>, authenticated by a <c>private_key_jwt</c> assertion when the certificate is mounted
/// and by the client secret otherwise. A token is cached per scope until shortly before it expires, and at most one
/// request per scope is in flight: concurrent callers share it. Failures throw <see cref="ToolAuthException"/> whose
/// message never carries the provider's answer, a token or a credential.
/// </summary>
public sealed class ClientCredentialsTokenClient : IDisposable
{
    /// <summary>How long before its expiry a cached token is replaced (tools design §4.6).</summary>
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AssertionLifetime = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly IOptions<ToolsOptions> _options;
    private readonly ToolCredentials _credentials;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, CachedToken> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<CachedToken>>> _inFlight = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _discovery = new(1, 1);
    private (string Authority, Uri TokenEndpoint)? _endpoint;

    public ClientCredentialsTokenClient(IOptions<ToolsOptions> options, ToolCredentials credentials, TimeProvider time, HttpMessageHandler? handler = null)
    {
        _options = options;
        _credentials = credentials;
        _time = time;
        // Its own handler: no redirects, no cookies, and none of the service defaults' retries around a token request.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(3) })
        {
            Timeout = RequestTimeout,
        };
    }

    /// <summary>A valid access token for <paramref name="scope"/> (null or empty: no scope parameter).</summary>
    public async Task<string> GetTokenAsync(string? scope, CancellationToken cancellationToken)
    {
        var key = scope ?? "";
        if (_tokens.TryGetValue(key, out var cached) && cached.RefreshAt > _time.GetUtcNow())
        {
            return cached.AccessToken;
        }

        // The shared request runs on its own timeout, so one caller's cancellation does not fail the others.
        var lazy = _inFlight.GetOrAdd(key, k => new Lazy<Task<CachedToken>>(() => RequestOnceAsync(k)));
        var token = await lazy.Value.WaitAsync(cancellationToken);
        return token.AccessToken;
    }

    /// <summary>Forgets the cached token of <paramref name="scope"/> (the server answered 401 to it).</summary>
    public void Invalidate(string? scope) => _tokens.TryRemove(scope ?? "", out _);

    public void Dispose()
    {
        _http.Dispose();
        _discovery.Dispose();
    }

    private async Task<CachedToken> RequestOnceAsync(string scope)
    {
        try
        {
            return await RequestAsync(scope);
        }
        finally
        {
            _inFlight.TryRemove(scope, out _);
        }
    }

    private async Task<CachedToken> RequestAsync(string scope)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout);
        var ct = timeout.Token;
        var kind = _credentials.Kind;
        if (kind == ToolCredentialKind.None)
        {
            throw new ToolAuthException(ToolAuthException.CredentialUnavailable, "The tool identity has neither a certificate nor a client secret.");
        }

        var tokenEndpoint = await TokenEndpointAsync(ct);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _credentials.ClientId,
        };
        if (scope.Length > 0)
        {
            form["scope"] = scope;
        }

        if (kind == ToolCredentialKind.Certificate && _credentials.Certificate is { } certificate)
        {
            form["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
            form["client_assertion"] = Assertion(certificate, _credentials.ClientId, tokenEndpoint, _time.GetUtcNow());
        }
        else if (_credentials.ClientSecret is { } secret)
        {
            form["client_secret"] = secret;
        }
        else
        {
            throw new ToolAuthException(ToolAuthException.CredentialUnavailable, "The tool identity's credential disappeared.");
        }

        TokenResponse? body;
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _http.PostAsync(tokenEndpoint, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new ToolAuthException(ToolAuthException.TokenFailed, $"The token endpoint answered {(int)response.StatusCode}.");
            }

            body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or NotSupportedException)
        {
            throw new ToolAuthException(ToolAuthException.TokenFailed, $"The token request failed ({e.GetType().Name}).");
        }

        if (body is not { AccessToken.Length: > 0 } || !string.Equals(body.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolAuthException(ToolAuthException.TokenFailed, "The token endpoint returned no bearer token.");
        }

        var now = _time.GetUtcNow();
        var lifetime = TimeSpan.FromSeconds(Math.Max(0, body.ExpiresIn ?? 0));
        // Five minutes before expiry; a token that lives shorter (Keycloak's default is five minutes) is kept for half of
        // its life, so it is still reused rather than requested for every MCP request.
        var margin = lifetime > 2 * RefreshMargin ? RefreshMargin : lifetime / 2;
        var token = new CachedToken(body.AccessToken, now + lifetime - margin);
        if (token.RefreshAt > now)
        {
            _tokens[scope] = token;
        }

        return token;
    }

    private async Task<Uri> TokenEndpointAsync(CancellationToken ct)
    {
        var authority = _options.Value.Authority;
        if (string.IsNullOrWhiteSpace(authority) || !Uri.TryCreate(authority.TrimEnd('/') + "/", UriKind.Absolute, out var authorityUri)
            || !AllowedScheme(authorityUri))
        {
            throw new ToolAuthException(ToolAuthException.CredentialUnavailable, "Tools:Authority (or Oidc:Authority) is not an absolute https URL.");
        }

        if (_endpoint is { } known && known.Authority == authority)
        {
            return known.TokenEndpoint;
        }

        await _discovery.WaitAsync(ct);
        try
        {
            if (_endpoint is { } again && again.Authority == authority)
            {
                return again.TokenEndpoint;
            }

            OpenIdConfiguration? configuration;
            try
            {
                configuration = await _http.GetFromJsonAsync<OpenIdConfiguration>(new Uri(authorityUri, ".well-known/openid-configuration"), ct);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or NotSupportedException)
            {
                throw new ToolAuthException(ToolAuthException.TokenFailed, $"OIDC discovery failed ({e.GetType().Name}).");
            }

            if (!Uri.TryCreate(configuration?.TokenEndpoint, UriKind.Absolute, out var tokenEndpoint) || !AllowedScheme(tokenEndpoint))
            {
                throw new ToolAuthException(ToolAuthException.TokenFailed, "OIDC discovery returned no usable token_endpoint.");
            }

            _endpoint = (authority, tokenEndpoint);
            return tokenEndpoint;
        }
        finally
        {
            _discovery.Release();
        }
    }

    private bool AllowedScheme(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || (_options.Value.AllowHttp && uri.Scheme == Uri.UriSchemeHttp);

    /// <summary>
    /// The <c>private_key_jwt</c> client assertion (RFC 7523; Entra's certificate credentials): RS256 over the header
    /// <c>{alg, typ, x5t#S256}</c> and the claims <c>aud</c> (the token endpoint), <c>iss</c> = <c>sub</c> = the client id,
    /// <c>jti</c>, <c>nbf</c>, <c>iat</c> and <c>exp</c> five minutes on.
    /// </summary>
    public static string Assertion(X509Certificate2 certificate, string clientId, Uri tokenEndpoint, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(tokenEndpoint);
        using var rsa = certificate.GetRSAPrivateKey() ?? throw new ToolAuthException(ToolAuthException.CredentialUnavailable, "The certificate has no RSA key.");
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["x5t#S256"] = Base64Url(SHA256.HashData(certificate.RawData)),
        });
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = tokenEndpoint.AbsoluteUri,
            ["iss"] = clientId,
            ["sub"] = clientId,
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["nbf"] = now.ToUnixTimeSeconds(),
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = (now + AssertionLifetime).ToUnixTimeSeconds(),
        });
        var signingInput = Base64Url(header) + "." + Base64Url(payload);
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + Base64Url(signature);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record CachedToken(string AccessToken, DateTimeOffset RefreshAt);

    private sealed class OpenIdConfiguration
    {
        [JsonPropertyName("token_endpoint")]
        public string? TokenEndpoint { get; set; }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; set; }

        [JsonPropertyName("expires_in")]
        public long? ExpiresIn { get; set; }
    }
}
