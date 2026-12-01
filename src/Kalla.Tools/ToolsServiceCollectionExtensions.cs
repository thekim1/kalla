using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Kalla.Tools.Auth;
using Kalla.Tools.Connections;
using Kalla.Tools.Verification;

namespace Kalla.Tools;

public static class ToolsServiceCollectionExtensions
{
    /// <summary>
    /// The in-process tool hub's connection layer (tools design §4.1–§4.4, §4.6) for the chat role of kalla-api and for
    /// kalla-admin, never the worker: <c>Tools:*</c> (the authority defaults to <c>Oidc:Authority</c>; <c>http</c> only in
    /// Development), the credential, the token client, the pool with the hosted-subnet check and verify on connect, and
    /// the readiness check. The host adds its <see cref="IToolRegistrySource"/>.
    /// </summary>
    public static IServiceCollection AddKallaToolHub(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<ToolsOptions>().BindConfiguration(ToolsOptions.SectionName)
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(o.Authority))
                {
                    o.Authority = configuration["Oidc:Authority"];
                }

                o.AllowHttp = isDevelopment;
            })
            .ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ToolDisableList>();
        services.TryAddSingleton<ToolCredentials>();
        services.TryAddSingleton(sp => new ClientCredentialsTokenClient(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ToolsOptions>>(),
            sp.GetRequiredService<ToolCredentials>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IToolCredentialResolver, ClientCredentialsResolver>();
        services.TryAddSingleton<ToolRefusals>();
        services.TryAddSingleton<IToolDnsResolver, SystemToolDnsResolver>();
        services.TryAddSingleton<HostedEndpointGuard>();
        services.TryAddSingleton<IToolObservationWriter, NpgsqlToolObservationWriter>();
        services.TryAddSingleton<DefinitionVerifier>();
        services.TryAddSingleton<McpClientPool>();
        services.AddHealthChecks().Add(new HealthCheckRegistration("tool-credentials",
            sp => ActivatorUtilities.CreateInstance<ToolCredentialHealthCheck>(sp), failureStatus: null, tags: null));
        return services;
    }
}
