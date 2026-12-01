using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.TestKit;
using Kalla.Tools.Auth;

namespace Kalla.Tools.Tests;

/// <summary>The tool identity's token client (tools design §4.6) against a stub identity provider.</summary>
public sealed class ClientCredentialsTokenClientTests : IDisposable
{
    private const string Authority = "https://idp.invalid/realms/fors";
    private readonly string _directory = Directory.CreateTempSubdirectory("kalla-tools-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private int _issued;
    private TaskCompletionSource? _gate;

    [Fact]
    public async Task A_client_secret_token_is_asked_for_by_scope_and_cached()
    {
        var (client, idp) = Create(new ToolsOptions { ClientSecret = "the-secret" });

        var token = await client.GetTokenAsync("kalla-mcp-kommun", TestContext.Current.CancellationToken);
        (await client.GetTokenAsync("kalla-mcp-kommun", TestContext.Current.CancellationToken)).ShouldBe(token);

        idp.Requests.Count.ShouldBe(2);
        idp.Requests[0].Path.ShouldBe("/realms/fors/.well-known/openid-configuration");
        var form = Form(idp.Requests[1].Body);
        form["grant_type"].ShouldBe("client_credentials");
        form["client_id"].ShouldBe("kalla-tools");
        form["client_secret"].ShouldBe("the-secret");
        form["scope"].ShouldBe("kalla-mcp-kommun");
        form.ShouldNotContainKey("client_assertion");

        // Another scope is another token; the same scope again after the refresh margin is a new request.
        await client.GetTokenAsync(null, TestContext.Current.CancellationToken);
        Form(idp.Requests[^1].Body).ShouldNotContainKey("scope");
        _time.Advance(TimeSpan.FromMinutes(56));
        (await client.GetTokenAsync("kalla-mcp-kommun", TestContext.Current.CancellationToken)).ShouldNotBe(token);
        idp.Requests.Count.ShouldBe(4);
    }

    [Fact]
    public async Task A_short_lived_token_is_kept_for_half_its_life()
    {
        var (client, idp) = Create(new ToolsOptions { ClientSecret = "s" }, expiresIn: 300);

        await client.GetTokenAsync("a", TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(140));
        await client.GetTokenAsync("a", TestContext.Current.CancellationToken);
        idp.Requests.Count.ShouldBe(2);

        _time.Advance(TimeSpan.FromSeconds(20));
        await client.GetTokenAsync("a", TestContext.Current.CancellationToken);
        idp.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Concurrent_callers_share_one_request_per_scope()
    {
        var (client, idp) = Create(new ToolsOptions { ClientSecret = "s" });
        await client.GetTokenAsync("warm-up", TestContext.Current.CancellationToken);
        _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var callers = Enumerable.Range(0, 8).Select(_ => client.GetTokenAsync("kalla-mcp-kommun", TestContext.Current.CancellationToken)).ToArray();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        _gate.SetResult();
        var tokens = await Task.WhenAll(callers);

        tokens.Distinct().ShouldHaveSingleItem();
        idp.Requests.Count(r => r.Method == HttpMethod.Post).ShouldBe(2);
    }

    [Fact]
    public async Task No_credential_asks_nothing()
    {
        var (client, idp) = Create(new ToolsOptions());

        (await Should.ThrowAsync<ToolAuthException>(() => client.GetTokenAsync("s", TestContext.Current.CancellationToken))).Code
            .ShouldBe(ToolAuthException.CredentialUnavailable);
        idp.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_token_request_is_token_failed_without_the_providers_answer()
    {
        var (client, _) = Create(new ToolsOptions { ClientSecret = "s" }, tokenStatus: HttpStatusCode.Unauthorized);

        var failure = await Should.ThrowAsync<ToolAuthException>(() => client.GetTokenAsync("s", TestContext.Current.CancellationToken));

        failure.Code.ShouldBe(ToolAuthException.TokenFailed);
        failure.Message.ShouldNotContain("invalid_client");
        failure.Message.ShouldNotContain("s\"");

        // Not cached: the next call asks again.
        await Should.ThrowAsync<ToolAuthException>(() => client.GetTokenAsync("s", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_http_authority_is_refused_outside_development()
    {
        var (client, idp) = Create(new ToolsOptions { ClientSecret = "s", Authority = "http://idp.invalid/realms/fors" });

        (await Should.ThrowAsync<ToolAuthException>(() => client.GetTokenAsync("s", TestContext.Current.CancellationToken))).Code
            .ShouldBe(ToolAuthException.CredentialUnavailable);
        idp.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_mounted_certificate_signs_a_private_key_jwt_assertion_instead_of_the_secret()
    {
        using var rsa = RSA.Create(2048);
        using var certificate = SelfSigned(rsa, DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(_directory, "kalla-tools-entra.pfx");
        await File.WriteAllBytesAsync(path, certificate.Export(X509ContentType.Pkcs12), TestContext.Current.CancellationToken);
        var (client, idp) = Create(new ToolsOptions { ClientSecret = "ignored", CertificatePath = path });

        await client.GetTokenAsync("api://kalla-mcp-kommun/.default", TestContext.Current.CancellationToken);

        var form = Form(idp.Requests[^1].Body);
        form.ShouldNotContainKey("client_secret");
        form["client_assertion_type"].ShouldBe("urn:ietf:params:oauth:client-assertion-type:jwt-bearer");
        var parts = form["client_assertion"].Split('.');
        parts.Length.ShouldBe(3);
        rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).ShouldBeTrue();
        using var header = JsonDocument.Parse(Base64Url(parts[0]));
        header.RootElement.GetProperty("alg").GetString().ShouldBe("RS256");
        header.RootElement.GetProperty("x5t#S256").GetString().ShouldBe(Convert.ToBase64String(SHA256.HashData(certificate.RawData)).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        using var claims = JsonDocument.Parse(Base64Url(parts[1]));
        claims.RootElement.GetProperty("aud").GetString().ShouldBe("https://idp.invalid/realms/fors/protocol/openid-connect/token");
        claims.RootElement.GetProperty("iss").GetString().ShouldBe("kalla-tools");
        claims.RootElement.GetProperty("sub").GetString().ShouldBe("kalla-tools");
        (claims.RootElement.GetProperty("exp").GetInt64() - claims.RootElement.GetProperty("iat").GetInt64()).ShouldBe(300);
        claims.RootElement.GetProperty("jti").GetString().ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData(0, "None")]
    [InlineData(1, "Secret")]
    [InlineData(2, "Certificate")]
    public void The_credential_kind_follows_what_is_mounted(int mounted, string kind)
    {
        using var rsa = RSA.Create(2048);
        using var certificate = SelfSigned(rsa, DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(_directory, $"cert-{mounted}.pfx");
        if (mounted == 2)
        {
            File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12));
        }

        using var credentials = new ToolCredentials(Options.Create(new ToolsOptions { ClientSecret = mounted >= 1 ? "s" : null, CertificatePath = path }),
            NullLogger<ToolCredentials>.Instance);

        credentials.Kind.ToString().ShouldBe(kind);
    }

    [Fact]
    public void A_certificate_file_that_cannot_be_read_counts_as_missing()
    {
        var path = Path.Combine(_directory, "broken.pfx");
        File.WriteAllText(path, "not a certificate");
        using var credentials = new ToolCredentials(Options.Create(new ToolsOptions { CertificatePath = path }), NullLogger<ToolCredentials>.Instance);

        credentials.Kind.ShouldBe(ToolCredentialKind.None);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    internal static X509Certificate2 SelfSigned(RSA rsa, DateTimeOffset notAfter)
    {
        var request = new CertificateRequest("CN=kalla-tools", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), notAfter);
    }

    private (ClientCredentialsTokenClient Client, StubHandler Idp) Create(ToolsOptions options, int expiresIn = 3600, HttpStatusCode tokenStatus = HttpStatusCode.OK)
    {
        options.Authority ??= Authority;
        if (options.CertificatePath == ToolsOptions.DefaultCertificatePath)
        {
            options.CertificatePath = Path.Combine(_directory, "absent.pfx");
        }

        var idp = new StubHandler(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Get)
            {
                return Json(HttpStatusCode.OK, new { issuer = Authority, token_endpoint = Authority + "/protocol/openid-connect/token" });
            }

            if (_gate is { } gate && Form(await request.Content!.ReadAsStringAsync(ct)).GetValueOrDefault("scope") == "kalla-mcp-kommun")
            {
                await gate.Task.WaitAsync(ct);
            }

            return tokenStatus == HttpStatusCode.OK
                ? Json(HttpStatusCode.OK, new { access_token = $"token-{Interlocked.Increment(ref _issued)}", token_type = "Bearer", expires_in = expiresIn })
                : Json(tokenStatus, new { error = "invalid_client" });
        });
        var wrapped = Options.Create(options);
        var credentials = new ToolCredentials(wrapped, NullLogger<ToolCredentials>.Instance);
        return (new ClientCredentialsTokenClient(wrapped, credentials, _time, idp), idp);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static Dictionary<string, string> Form(string body) => body.Split('&').Select(p => p.Split('=', 2))
        .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    private static byte[] Base64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '='));
    }
}
