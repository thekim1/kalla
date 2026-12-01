using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kalla.TestKit;

public sealed class HeaderAuthenticationOptions : AuthenticationSchemeOptions
{
    /// <summary>The role of a request without <see cref="HeaderAuthenticationHandler.RoleHeader"/>; null leaves it anonymous.</summary>
    public string? DefaultRole { get; set; }

    public string Subject { get; set; } = "test-user";
    public string Name { get; set; } = "Test user";
}

/// <summary>
/// Copied from the gateway's TestKit; the subject is also the <c>oid</c> (the audit actor, identity design §1.1).
/// Signs requests in as the user their headers describe: <see cref="RoleHeader"/> (comma-separated roles),
/// <see cref="DepartmentHeader"/> (comma-separated department codes), <see cref="TeamHeader"/> (comma-separated team codes),
/// <see cref="SessionHeader"/> and <see cref="SubjectHeader"/>, with the same claim types the OIDC mapping and sign-in produce.
/// </summary>
public sealed class HeaderAuthenticationHandler(IOptionsMonitor<HeaderAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<HeaderAuthenticationOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string RoleHeader = "X-Test-Role";
    public const string DepartmentHeader = "X-Test-Department";
    public const string TeamHeader = "X-Test-Team";

    /// <summary>The sign-in session id (claim <c>ume_session</c>, the id the admin's audit log carries); none without the header.</summary>
    public const string SessionHeader = "X-Test-Session";

    /// <summary>The subject (<c>sub</c> and <c>oid</c>) instead of the options' <see cref="HeaderAuthenticationOptions.Subject"/>.</summary>
    public const string SubjectHeader = "X-Test-Subject";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var role = Request.Headers[RoleHeader].ToString();
        if (role.Length == 0)
        {
            role = Options.DefaultRole ?? string.Empty;
        }

        if (role.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var subject = Request.Headers[SubjectHeader].ToString() is { Length: > 0 } asked ? asked : Options.Subject;
        var claims = new List<Claim> { new("sub", subject), new("oid", subject), new("name", Options.Name) };
        if (Request.Headers[SessionHeader].ToString() is { Length: > 0 } session)
        {
            claims.Add(new Claim("ume_session", session));
        }

        claims.AddRange(role.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => new Claim("roles", r)));
        foreach (var code in Request.Headers[DepartmentHeader].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            claims.Add(new Claim("departmentCodes", code));
        }
        foreach (var code in Request.Headers[TeamHeader].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            claims.Add(new Claim("teamCodes", code));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, "name", "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}

public static class HeaderAuthenticationExtensions
{
    /// <summary>Makes <see cref="HeaderAuthenticationHandler"/> the default for every authentication action (the host's OIDC/cookie schemes stay registered).</summary>
    public static IServiceCollection AddHeaderAuthentication(this IServiceCollection services, Action<HeaderAuthenticationOptions>? configure = null)
    {
        services.AddAuthentication(o =>
        {
            o.DefaultScheme = HeaderAuthenticationHandler.SchemeName;
            o.DefaultAuthenticateScheme = HeaderAuthenticationHandler.SchemeName;
            o.DefaultChallengeScheme = HeaderAuthenticationHandler.SchemeName;
            o.DefaultForbidScheme = HeaderAuthenticationHandler.SchemeName;
        }).AddScheme<HeaderAuthenticationOptions, HeaderAuthenticationHandler>(HeaderAuthenticationHandler.SchemeName, configure ?? (_ => { }));
        return services;
    }
}
