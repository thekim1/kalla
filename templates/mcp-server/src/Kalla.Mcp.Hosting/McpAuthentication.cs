using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kalla.Mcp.Hosting;

/// <summary>
/// <c>Mcp:*</c> (tools design §8.1): the token this server accepts. <c>Authority</c> is the deployment's identity
/// provider (Keycloak: the realm URL; Entra: <c>https://login.microsoftonline.com/&lt;tenant&gt;/v2.0</c>); without it
/// the server does not start.
/// </summary>
public sealed class McpAuthOptions : IValidatableObject
{
    public const string SectionName = "Mcp";

    public string Authority { get; set; } = "";

    /// <summary>
    /// The server's own client (Keycloak, <c>kalla-mcp-&lt;name&gt;</c>) or app registration (Entra,
    /// <c>api://kalla-mcp-&lt;name&gt;</c>), the only <c>aud</c> accepted. Set in the server's appsettings.json.
    /// </summary>
    [Required]
    public string Audience { get; set; } = "";

    /// <summary>The role in <c>roles</c> that every call needs; only the platform's tool identity <c>kalla-tools</c> holds it.</summary>
    [Required]
    public string RequiredRole { get; set; } = "Tools.Invoke";

    /// <summary>Entra's tenant id, checked against <c>tid</c> when set. Keycloak has no <c>tid</c>: leave it unset.</summary>
    public string? TenantId { get; set; }

    /// <summary>Set by the host: http authorities only in Development, as <c>RequireHttpsMetadata</c>.</summary>
    internal bool AllowHttpAuthority { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(Authority, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (AllowHttpAuthority && uri.Scheme == Uri.UriSchemeHttp))
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            yield return new ValidationResult("Mcp:Authority must be an absolute https URL (http only in Development).", [nameof(Authority)]);
        }
    }
}

/// <summary>
/// The one authorisation rule of a hosted server (tools design §8.1; identity design §7.1 step 4): an app-only token for
/// this server's audience with <see cref="McpAuthOptions.RequiredRole"/> in <c>roles</c>, and the tenant when one is
/// configured. A token that is valid but fails any of these is 403; a missing or invalid token is 401.
/// </summary>
public sealed class ToolsInvokeRequirement : IAuthorizationRequirement
{
    public const string PolicyName = "ToolsInvoke";
}

public sealed class ToolsInvokeHandler(IOptions<McpAuthOptions> options) : AuthorizationHandler<ToolsInvokeRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ToolsInvokeRequirement requirement)
    {
        if (Allows(context.User, options.Value))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    /// <summary>Audience, app-only, role and tenant, each read only from its own claim.</summary>
    public static bool Allows(ClaimsPrincipal user, McpAuthOptions options)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        // The audience is checked here, not by the bearer handler, so a valid token for another audience is 403, not 401.
        if (!user.FindAll("aud").Any(c => string.Equals(c.Value, options.Audience, StringComparison.Ordinal)))
        {
            return false;
        }

        // App-only: Entra's idtyp = app, or on Keycloak a token with client_id and no sid (no user session). A token with
        // delegated permissions (Entra's scp) is a user's whatever else it carries. Keycloak's "scope" lists client scopes
        // in client-credentials tokens too, so it says nothing here.
        var appOnly = string.Equals(user.FindFirst("idtyp")?.Value, "app", StringComparison.Ordinal)
                      || (user.HasClaim(c => c.Type == "client_id") && !user.HasClaim(c => c.Type == "sid"));
        if (!appOnly || user.HasClaim(c => c.Type == "scp"))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(options.TenantId)
            && !string.Equals(user.FindFirst("tid")?.Value, options.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return user.FindAll("roles").Any(c => string.Equals(c.Value, options.RequiredRole, StringComparison.Ordinal));
    }
}

/// <summary>JWT bearer from <see cref="McpAuthOptions"/>: issuer and lifetime by the handler, the rest in the policy.</summary>
public sealed class McpJwtBearerSetup(IOptions<McpAuthOptions> options, IWebHostEnvironment environment)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(string? name, JwtBearerOptions o)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        var mcp = options.Value;
        o.Authority = mcp.Authority;
        o.RequireHttpsMetadata = !environment.IsDevelopment();
        o.MapInboundClaims = false;
        o.TokenValidationParameters.ValidateIssuer = true;
        o.TokenValidationParameters.ValidateLifetime = true;
        // ToolsInvokeHandler checks aud, so a wrong audience is 403 (tools design §8.1 contract tests).
        o.TokenValidationParameters.ValidateAudience = false;
        o.TokenValidationParameters.RoleClaimType = "roles";
        o.TokenValidationParameters.NameClaimType = "sub";
    }

    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);
}
