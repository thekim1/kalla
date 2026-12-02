using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Kalla.Domain.Tools;
using Kalla.Tools.Audit;
using Kalla.Tools.Auth;
using Kalla.Tools.Connections;
using Kalla.Tools.Execution;
using Kalla.Tools.RateLimits;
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
    /// <remarks>
    /// Also the execution layer (§4.7–§4.11, §9, §10): <see cref="IToolHub"/> as <see cref="InProcessToolHub"/>, the argument
    /// validator, the rate limits (in memory; in Redis when <c>ConnectionStrings:redis</c> is set), the bulkheads, the
    /// audit writer with <c>Security:ToolAuditKey</c>, the security events and the metrics, <paramref name="process"/>
    /// naming the service (<c>api</c> by default).
    /// </remarks>
    public static IServiceCollection AddKallaToolHub(this IServiceCollection services, IConfiguration configuration, bool isDevelopment,
        ToolHubProcess? process = null)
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

        // Execution (§4.7–§4.11), audit (§9.1) and telemetry (§10).
        services.AddMetrics();
        services.TryAddSingleton(process ?? ToolHubProcess.Api);
        services.TryAddSingleton<ToolMetrics>();
        services.TryAddSingleton(sp => ToolAuditHmac.FromConfiguration(configuration, sp.GetRequiredService<ILoggerFactory>().CreateLogger<ToolAuditHmac>()));
        if (configuration.GetConnectionString("redis") is { Length: > 0 } redis)
        {
            services.TryAddSingleton<IConnectionMultiplexer>(_ =>
            {
                var redisOptions = ConfigurationOptions.Parse(redis);
                redisOptions.AbortOnConnectFail = false;
                // Each call waits for its rate limits: a Redis that is down must cost milliseconds, not the library's 5 s,
                // before the per-instance fallback (tools design §4.9). A connection string's own values win.
                if (!redis.Contains("asyncTimeout", StringComparison.OrdinalIgnoreCase))
                {
                    redisOptions.AsyncTimeout = RedisRateLimitStore.TimeoutMs;
                }

                if (!redis.Contains("syncTimeout", StringComparison.OrdinalIgnoreCase))
                {
                    redisOptions.SyncTimeout = RedisRateLimitStore.TimeoutMs;
                }

                if (!redis.Contains("connectTimeout", StringComparison.OrdinalIgnoreCase))
                {
                    redisOptions.ConnectTimeout = 1_000;
                }

                return ConnectionMultiplexer.Connect(redisOptions);
            });
            services.TryAddSingleton<IRateLimitStore, RedisRateLimitStore>();
        }
        else
        {
            services.TryAddSingleton<IRateLimitStore, InMemoryRateLimitStore>();
        }

        services.TryAddSingleton<ToolRateLimiter>();
        services.TryAddSingleton<ServerBulkheads>();
        services.TryAddSingleton<ToolArgumentValidator>();
        services.TryAddSingleton<ToolSecurityEvents>();
        services.TryAddSingleton<IToolCallAuditStore, NpgsqlToolCallAuditStore>();
        services.TryAddSingleton<ToolCallAuditWriter>();
        services.AddHostedService(sp => sp.GetRequiredService<ToolCallAuditWriter>());
        services.TryAddSingleton<IToolHub, InProcessToolHub>();
        services.AddHealthChecks().Add(new HealthCheckRegistration("tool-credentials",
            sp => ActivatorUtilities.CreateInstance<ToolCredentialHealthCheck>(sp), failureStatus: null, tags: null));
        return services;
    }
}
