using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.AspNetCore.Authentication;

namespace Kalla.Api;

/// <summary>
/// <c>RagApi:*</c> (identity design §7.1): the OAuth tokens <c>kalla-api</c> accepts. In P2 only <c>/mcp</c> takes a token;
/// the other routes keep their keys. <see cref="Authority"/> defaults to <c>Oidc:Authority</c> (the deployment's identity
/// provider: Keycloak's realm issuer, or Entra's <c>https://login.microsoftonline.com/&lt;tid&gt;/v2.0</c>); without one no
/// token is accepted and <c>/mcp</c> is not mapped.
/// </summary>
public sealed class RagApiOptions
{
    public const string SectionName = "RagApi";

    /// <summary>The permission a delegated token must carry for <c>/mcp</c>, by that name on both providers (§7.2, §8).</summary>
    public const string McpPermission = "Mcp.Use";

    public string? Authority { get; set; }

    /// <summary><c>aud</c>: Keycloak's audience client <c>kalla-api</c>; on Entra the <c>kalla-api</c> application id.</summary>
    public string Audience { get; set; } = "kalla-api";

    /// <summary>
    /// <c>RagApi:McpScope</c> (env <c>KALLA_API_MCP_SCOPE</c>): the scope a client asks for, named by the metadata and the
    /// challenge (§8). Keycloak: the realm client scope <c>Mcp.Use</c>; Entra: <c>api://&lt;kalla-api app id&gt;/Mcp.Use</c>.
    /// </summary>
    public string McpScope { get; set; } = McpPermission;

    /// <summary>Entra's tenant, checked against <c>tid</c> when set (§1.7); unset on Keycloak, which has no <c>tid</c>.</summary>
    public string? TenantId { get; set; }

    /// <summary>Guests refused by §1.7's rule (a no-op on Keycloak, which emits neither <c>acct</c> nor <c>idp</c>).</summary>
    public bool RefuseGuests { get; set; } = true;

    /// <summary>The claim with the user's group values, for <c>group</c> audiences (identity §2.2).</summary>
    public string GroupClaim { get; set; } = "groups";

    /// <summary>Binds <c>RagApi:*</c>, the authority and tenant falling back to <c>Oidc:Authority</c> and <c>Oidc:TenantId</c>.</summary>
    public static void Bind(RagApiOptions options, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.GetSection(SectionName).Bind(options);
        options.Authority = NonEmpty(options.Authority) ?? NonEmpty(configuration["Oidc:Authority"]);
        options.TenantId = NonEmpty(options.TenantId) ?? NonEmpty(configuration["Oidc:TenantId"]);
        options.McpScope = NonEmpty(options.McpScope) ?? McpPermission;
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// <c>/mcp</c>'s authentication (tools design §7.3, identity design §8): our JWT bearer authenticates (<see cref="TokenScheme"/>),
/// the SDK's <see cref="McpAuthenticationHandler"/> serves the RFC 9728 metadata and answers challenges, as B-84's spike
/// composed them (to-verify #53). The bearer forwards its challenge and forbid to the MCP scheme, so a 401 carries
/// <c>resource_metadata</c> and a 403 <c>insufficient_scope</c>.
/// </summary>
public static class McpAuthentication
{
    public const string TokenScheme = "RagApiToken";
    public const string ChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    public const string Policy = "McpUse";

    /// <summary>The RFC 9728 document of <c>/mcp</c> (identity §8: the path form of §3.1).</summary>
    public const string MetadataPath = "/.well-known/oauth-protected-resource/mcp";

    /// <summary>The metadata's <c>resource_name</c> (identity §8).</summary>
    public const string ResourceName = "Umeå kommun – kunskap";

    /// <summary>The token's client: <c>client_id</c>, else <c>azp</c>, else Entra's v1 <c>appid</c> (identity §7.1 step 3, without <c>sub</c>).</summary>
    public static string? ClientIdOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirst("client_id")?.Value ?? user.FindFirst("azp")?.Value ?? user.FindFirst("appid")?.Value;
    }

    /// <summary>
    /// An application's token, not a user's (identity §7.1 step 4): Entra's <c>idtyp = app</c>, or on Keycloak a token with
    /// <c>client_id</c> and no <c>sid</c> (client credentials have no session).
    /// </summary>
    public static bool IsAppOnly(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return string.Equals(user.FindFirst("idtyp")?.Value, "app", StringComparison.Ordinal)
               || (user.HasClaim(c => c.Type == "client_id") && !user.HasClaim(c => c.Type == "sid"));
    }

    /// <summary>The delegated permissions: the values of <c>scp</c> (Entra) and <c>scope</c> (Keycloak), space separated.</summary>
    public static IReadOnlySet<string> DelegatedPermissions(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Claims.Where(c => c.Type is "scp" or "scope")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The tenant and guest rule (identity §1.7, as <c>kalla-admin</c>'s <c>TenantCheck</c>); null when the token passes.</summary>
    public static string? TenantRefusal(ClaimsPrincipal user, RagApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(options);
        var tenant = user.FindFirst("tid")?.Value;
        if (!string.IsNullOrWhiteSpace(options.TenantId) && !string.Equals(tenant, options.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            return "wrong_tenant";
        }

        if (!options.RefuseGuests)
        {
            return null;
        }

        if (user.FindFirst("acct")?.Value == "1")
        {
            return "guest_refused";
        }

        var idp = user.FindFirst("idp")?.Value;
        var issuer = user.FindFirst("iss")?.Value;
        return idp is not null && !string.Equals(idp, issuer, StringComparison.Ordinal) &&
               !string.Equals(idp, $"https://sts.windows.net/{tenant}/", StringComparison.OrdinalIgnoreCase)
            ? "guest_refused"
            : null;
    }

    /// <summary>Registers the two schemes and the <c>McpUse</c> policy.</summary>
    public static void AddMcpAuthentication(this IServiceCollection services, RagApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        services.AddAuthentication()
            .AddJwtBearer(TokenScheme, _ => { })
            .AddScheme<McpAuthenticationOptions, McpChallengeHandler>(ChallengeScheme, McpAuthenticationDefaults.DisplayName, o =>
            {
                o.ForwardAuthenticate = TokenScheme;
                o.ResourceMetadata = new ModelContextProtocol.Authentication.ProtectedResourceMetadata
                {
                    AuthorizationServers = [options.Authority!],
                    ScopesSupported = [options.McpScope],
                    BearerMethodsSupported = ["header"],
                    ResourceName = ResourceName,
                };
                // Anonymous and cacheable for an hour (identity §8); the resource is the request's own /mcp URL.
                o.Events.OnResourceMetadataRequest = context =>
                {
                    // The SDK answers for any path below the prefix; the only protected resource is /mcp (P3 adds the skill endpoints).
                    if (!string.Equals(context.HttpContext.Request.Path.Value, MetadataPath, StringComparison.OrdinalIgnoreCase))
                    {
                        context.SkipHandler();
                        return Task.CompletedTask;
                    }

                    context.HttpContext.Response.Headers.CacheControl = "public, max-age=3600";
                    return Task.CompletedTask;
                };
            });
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, RagApiJwtBearerSetup>();
        services.AddSingleton<IAuthorizationHandler, McpUseHandler>();
        services.AddAuthorizationBuilder().AddPolicy(Policy, p => p
            .AddAuthenticationSchemes(TokenScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new McpUseRequirement()));
    }
}

/// <summary>
/// The SDK's handler with the scope in the challenge (identity §8): <c>WWW-Authenticate: Bearer resource_metadata="…",
/// scope="&lt;RagApi:McpScope&gt;"</c> on 401, and <c>Bearer error="insufficient_scope", scope="…", resource_metadata="…"</c>
/// on 403. The metadata document is the SDK's, unchanged.
/// </summary>
public sealed class McpChallengeHandler(IOptionsMonitor<McpAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IOptions<RagApiOptions> ragApi)
    : McpAuthenticationHandler(options, logger, encoder)
{
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        await base.HandleChallengeAsync(properties);
        var challenge = Response.Headers.WWWAuthenticate.ToString();
        Response.Headers.WWWAuthenticate = $"{challenge}, scope=\"{ragApi.Value.McpScope}\"";
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        Response.Headers.Append(HeaderNames.WWWAuthenticate,
            $"Bearer error=\"insufficient_scope\", scope=\"{ragApi.Value.McpScope}\", resource_metadata=\"{MetadataUri()}\"");
        return Task.CompletedTask;
    }

    /// <summary>The SDK's default document path for this request's resource (<c>/.well-known/oauth-protected-resource/mcp</c>).</summary>
    private string MetadataUri() =>
        $"{Request.Scheme}://{Request.Host.ToUriComponent()}{Request.PathBase}/.well-known/oauth-protected-resource{Request.Path}";
}

/// <summary>
/// The bearer of <see cref="McpAuthentication.TokenScheme"/> (identity §7.1, adapted from the Data API's): issuer, audience,
/// lifetime and signature by the handler, <c>MapInboundClaims</c> off; then the tenant and guest rule. A refused token is
/// event 5001 with credential <c>token</c>.
/// </summary>
public sealed class RagApiJwtBearerSetup(IOptions<RagApiOptions> options, IWebHostEnvironment environment) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(string? name, JwtBearerOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (name != McpAuthentication.TokenScheme)
        {
            return;
        }

        var api = options.Value;
        o.Authority = api.Authority;
        o.Audience = api.Audience;
        o.RequireHttpsMetadata = !environment.IsDevelopment();
        o.MapInboundClaims = false;
        o.ForwardChallenge = McpAuthentication.ChallengeScheme;
        o.ForwardForbid = McpAuthentication.ChallengeScheme;
        o.TokenValidationParameters.ValidateIssuer = true;
        o.TokenValidationParameters.ValidateAudience = true;
        o.TokenValidationParameters.ValidAudience = api.Audience;
        o.TokenValidationParameters.ValidateLifetime = true;
        o.TokenValidationParameters.NameClaimType = "sub";
        o.TokenValidationParameters.RoleClaimType = "roles";
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (McpAuthentication.TenantRefusal(context.Principal!, api) is { } refusal)
                {
                    context.HttpContext.RequestServices.GetRequiredService<KnowledgeSecurity>().AuthFailed(context.HttpContext, refusal, "token");
                    context.Fail(refusal);
                }

                return Task.CompletedTask;
            },
            OnAuthenticationFailed = context =>
            {
                if (context.Exception is not null)
                {
                    context.HttpContext.RequestServices.GetRequiredService<KnowledgeSecurity>().AuthFailed(context.HttpContext, "invalid_token", "token");
                }

                return Task.CompletedTask;
            },
        };
    }

    public void Configure(JwtBearerOptions options) => Configure(McpAuthentication.TokenScheme, options);
}

/// <summary>
/// <c>McpUse</c> (identity §7.2, §8): a user's token (never an application's) with the delegated permission <c>Mcp.Use</c> in
/// <c>scp</c> or <c>scope</c>. A valid token without it is 403 <c>insufficient_scope</c>.
/// </summary>
public sealed class McpUseRequirement : IAuthorizationRequirement;

public sealed class McpUseHandler : AuthorizationHandler<McpUseRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, McpUseRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Allows(context.User))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    public static bool Allows(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true && !McpAuthentication.IsAppOnly(user)
               && McpAuthentication.DelegatedPermissions(user).Contains(RagApiOptions.McpPermission);
    }
}
