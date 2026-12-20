using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Infrastructure;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Security;
using Kalla.Infrastructure.Stores;
using Kalla.AdminApi.AdminAssistant;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Handbook;
using Kalla.AdminApi.Keys;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Pipelines;
using Kalla.AdminApi.Security;
using Kalla.AdminApi.Settings;
using Kalla.AdminApi.Setup;
using Kalla.AdminApi.Skills;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi;

/// <summary>
/// kalla-admin's service registrations, out of Program.cs so that a feature adds its own lines here instead of at the end of
/// Program.cs, where every feature used to add them (the merge-conflict measurement, 2026-12-03). Program.cs keeps what
/// depends on order (the host's defaults, the database, authentication, the pipeline).
/// </summary>
public static class AdminServices
{
    /// <summary>
    /// The registrations whose order matters, in that order: hosted services start in the order they are registered (and stop in
    /// the reverse), and the first gateway client also registers the gateway context reader's. Program.cs calls it before
    /// <see cref="AddAdminServices"/>.
    /// </summary>
    public static void AddAdminHostedServices(this WebApplicationBuilder builder)
    {
        // Setup mode (identity design §19): evaluated at start, which writes the code to standard output.
        builder.Services.AddHostedService<SetupStartup>();
        builder.Services.AddOptions<OrgSyncOptions>().BindConfiguration(OrgSyncOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        // The organisation and gateway keys from the gateway's context, and the models from /v1/models, on the gateway client
        // below with the admin's credential key (admin design §4.10).
        builder.Services.AddSingleton<OrganisationSync>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OrganisationSync>());
        builder.Services.AddHealthChecks().AddCheck<OrganisationSync>("organisation-sync");
        // The in-process tool hub (tools design §2.1, §4): discovery, connection tests and drift polling reach tool servers
        // through it; its registry is read at the current config version, since the admin applies no outbox.
        Kalla.Tools.ToolsServiceCollectionExtensions.AddKallaToolHub(builder.Services, builder.Configuration, builder.Environment.IsDevelopment(),
            Kalla.Tools.ToolHubProcess.Admin);
        // The gateway client of item 13: the model mirror, canary embeddings and checks, V8's /v1/models check and the key status.
        builder.AddGatewayClient(GatewayApi.HttpClientName);
        builder.Services.AddSingleton<GatewayModelSync>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<GatewayModelSync>());
        builder.Services.AddSingleton<AssistantTestRunner>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<AssistantTestRunner>());
        builder.Services.AddSingleton<SkillGateRunner>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SkillGateRunner>());
        // B-58 (processing §14.8): the nightly answer run, while Settings.EvaluationAnswerQuestions is above 0.
        builder.Services.AddSingleton<AnswerEvaluationService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<AnswerEvaluationService>());
        builder.Services.AddHostedService<RetentionService>();
        builder.Services.AddHostedService<PublishReportLinker>();
        // B-91 (tools design §4.4): the drift leader.
        builder.Services.AddSingleton<DefinitionDriftMonitor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<DefinitionDriftMonitor>());
        // The handbook's built-in knowledge base kept in step with the bundle the image carries (admin design §19.1).
        builder.Services.AddSingleton<HandbookSync>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<HandbookSync>());
        // The queue's and the backup's gauges for monitoring (Decisions "Monitoring"): created at the start, read at each export.
        builder.Services.AddHostedService<Kalla.AdminApi.Home.MonitoringGauges>();
    }

    /// <summary>
    /// The registrations whose order does not matter, one method per feature. Keep the calls sorted (checked by
    /// scripts/check-sorted.py), and put a hosted service in <see cref="AddAdminHostedServices"/>.
    /// </summary>
    public static void AddAdminServices(this WebApplicationBuilder builder)
    {
        builder.AddAccessExplanation();
        builder.AddAdminAssistant();
        builder.AddApiKeys();
        builder.AddAssistants();
        builder.AddCore();
        builder.AddGateway();
        builder.AddHandbook();
        builder.AddRetrievalTest();
        builder.AddSetupMode();
        builder.AddSignIn();
        builder.AddSkills();
        builder.AddTestPanel();
        builder.AddToolServers();
    }

    // Explain access (identity §4.9): the policy snapshot loaded at the current version for each question (no monitor: the
    // admin applies no outbox), and the api's policy with the same Knowledge:OpenToClientKinds.
    private static void AddAccessExplanation(this WebApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<ConfigVersionState>();
        builder.Services.AddSingleton(sp => new Kalla.Infrastructure.Access.PolicySnapshotStore(sp.GetRequiredService<NpgsqlDataSource>(),
            sp.GetRequiredService<ConfigVersionState>(), sp.GetRequiredService<ILogger<Kalla.Infrastructure.Access.PolicySnapshotStore>>()));
        builder.Services.AddSingleton<Kalla.Domain.Access.IAccessPolicy>(new Kalla.Domain.Access.AccessPolicy(new HashSet<string>(
            builder.Configuration.GetSection("Knowledge:OpenToClientKinds").Get<string[]>() ?? ["internal"], StringComparer.Ordinal)));
    }

    private static void AddAdminAssistant(this WebApplicationBuilder builder)
    {
        // The admin assistant's tools (admin design §18.3), in the caller's request scope as the routes they mirror; the catalog holds
        // the shipped ones (kalla-admin registers no AdminTool service; the tests add their test-only write tool so).
        builder.Services.AddSingleton<AdminToolCatalog>();
        builder.Services.AddScoped<AdminToolPolicy>();
        builder.Services.AddScoped<AdminToolRegistry>();
        // The admin assistant (admin design §18.5–§18.8, §18.11): its loop over the shared tool-calling parts, its conversation rows (with
        // the one-turn lock), its proposed changes, its metrics. Off until Settings.AdminAssistant names a model and a ceiling; writes
        // off until Settings.AdminAssistant.Writes is on.
        builder.Services.AddSingleton<AdminAgentLoop>();
        builder.Services.AddScoped<AdminAssistantConversations>();
        builder.Services.AddScoped<AdminAssistantActions>();
        builder.Services.AddSingleton<AdminAssistantMetrics>();
    }

    // API keys (identity §6.4): hashed with Security:KeyPepper as kalla-api does; resolved when a key is created or rotated.
    private static void AddApiKeys(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.SectionName);
        builder.Services.AddSingleton<AdminKeyHasher>();
    }

    // The deployment's options, sessions, the request context and the OpenAPI document.
    private static void AddCore(this WebApplicationBuilder builder)
    {
        // An empty address is unset (#865): the one service file renders Admin__GatewayAdminUrl as "" when no host or domain is set.
        builder.Services.AddOptions<AdminOptions>().BindConfiguration(AdminOptions.SectionName).PostConfigure(AdminOptions.BlankAddressesUnset)
            .ValidateDataAnnotations().ValidateOnStart();
        // The ceilings V37 checks host politeness profiles against (connectors design §6.6): the worker's Crawl keys and Render:MaxConcurrent.
        builder.Services.AddOptions<CrawlCeilingOptions>().BindConfiguration(CrawlCeilingOptions.SectionName)
            .Configure<IConfiguration>((o, configuration) => o.MaxRenderPerHost = configuration.GetValue("Render:MaxConcurrent", o.MaxRenderPerHost))
            .ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<OidcOptions>().BindConfiguration(OidcOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<OidcOptions>, OidcOptionsValidator>(); // role groups: rag- names or Entra ids (#413)
        builder.Services.AddSingleton<IValidateOptions<OidcOptions>, OidcAuthorityValidator>(); // a set authority is https; none is allowed (identity design §19)
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IAdminSessionStore, PostgresAdminSessionStore>();
        builder.Services.AddSingleton<AccessDeniedThrottle>();
        builder.Services.AddSingleton<AdminClientAddresses>();
        // The OpenAPI document and Scalar (admin design §4.1, copied): in P1 also the action UI for platform objects without a page.
        builder.Services.AddOpenApi(o => o.AddCodedValueSchemas());
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<ConfigLockMetrics>();
        builder.Services.AddScoped<AdminContext>();
        builder.Services.AddScoped<Health.PlatformHealth>();
    }

    // The gateway's API beside the client in AddAdminHostedServices: models, keys, usage, branding, embedding profiles.
    private static void AddGateway(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<GatewayApi>();
        // B-45 (gateway-changes §5.6): the Integration API's read-back of a key's usage and budgets, on the gateway's Admin API.
        builder.Services.AddMemoryCache();
        // #701: no standard resilience handler (its retries spend the API's 60 requests a minute on refused calls, and its timeout and
        // circuit exceptions escaped the client's catch); one try within IntegrationApiClient.Timeout instead.
        builder.Services.AddHttpClient(IntegrationApiClient.HttpClientName, c => c.Timeout = IntegrationApiClient.Timeout).RemoveStandardResilienceHandler();
        builder.Services.AddSingleton<IntegrationApiClient>();
        // The organisation's logo from the same Integration API, served from this origin; GatewayBranding.ReadTimeout bounds each read.
        builder.Services.AddHttpClient(GatewayBranding.HttpClientName).RemoveStandardResilienceHandler();
        builder.Services.AddSingleton<GatewayBranding>();
        builder.Services.AddScoped<GatewayModelCheck>();
        builder.Services.AddSingleton<GatewayModelAvailability>(); // the pickers' availability flag, 5 minutes per ceiling (#447)
        builder.Services.AddSingleton<EmbeddingCanaryCheck>();
        builder.Services.AddSingleton<EmbeddingProfileTester>();
    }

    private static void AddHandbook(this WebApplicationBuilder builder)
    {
        // Help's handbook (admin design §19.4): the bundle under Handbook:Path, read once, only its listed files served.
        builder.Services.AddSingleton<HandbookBundle>();
        // The handbook search on the retrieval test's core (admin design §19.3, §19.4), and what is kept of the assistant's searches: counts.
        builder.Services.AddScoped<HandbookSearch>();
        builder.Services.AddScoped<HandbookSearchCounts>();
    }

    // The retrieval test (admin design §4.9): the search core on the process's data source, query embeddings on their own gateway client.
    private static void AddRetrievalTest(this WebApplicationBuilder builder)
    {
        builder.AddGatewayClient(Kalla.Answering.GatewayQueryEmbedder.HttpClientName, retryFailed: false); // its own retry (knowledge §5.3)
        // The assistant test panel reranks as chat does when the assistant reranks (knowledge design §6.7), on its own gateway client.
        builder.AddGatewayClient(Kalla.Retrieval.ChatModelReranker.HttpClientName);
        builder.Services.AddSingleton<AdminRetrieval>();
    }

    // Setup mode (identity design §19): the setup code, sessions and test sign-in; its start is in AddAdminHostedServices.
    private static void AddSetupMode(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<SetupSecret>();
        builder.Services.AddSingleton<SetupCodeThrottle>();
        builder.Services.AddSingleton<SetupCallbackThrottle>();
        builder.Services.AddSingleton<SetupEventSampler>();
        builder.Services.AddSingleton<SetupCleanup>();
        builder.Services.AddSingleton(new SetupConsole());
        builder.Services.AddSingleton(_ => SetupProviderClient.Create());
        builder.Services.AddScoped<SetupMode>();
        builder.Services.AddScoped<SetupSessions>();
        builder.Services.AddScoped<SetupTestSignIn>();
        builder.Services.AddScoped<SetupOpenWebUiTest>();
    }

    private static void AddSignIn(this WebApplicationBuilder builder)
    {
        // Sign-in values from the deployment, the setup wizard's settings or the defaults (identity design §19); the wizard's secret encrypted.
        builder.Services.AddSingleton<SettingsSecretProtector>();
        builder.Services.AddScoped<SignInSettings>();
        // Open WebUI's sign-in values (identity design §19, "Open WebUI"): shown here, saved in setup mode, served to Open WebUI by kalla-api.
        builder.Services.AddScoped<OpenWebUiSignInReader>();
        builder.Services.AddScoped<OpenWebUiSignInSettings>();
    }

    // The assistant routes' service (one per request, as the gateway's feature services).
    private static void AddAssistants(this WebApplicationBuilder builder) => builder.Services.AddScoped<AssistantService>();

    // The skill routes' service (one per request, as the gateway's feature services).
    private static void AddSkills(this WebApplicationBuilder builder) => builder.Services.AddScoped<SkillService>();

    // The test panel (admin design §4.9): chat's gateway client and options, the panel over Kalla.Answering's chat pipeline; the test
    // questions' runner is in AddAdminHostedServices.
    private static void AddTestPanel(this WebApplicationBuilder builder)
    {
        builder.AddGatewayClient(Kalla.Answering.Chat.GatewayChatClient.HttpClientName);
        builder.Services.AddOptions<Kalla.Answering.Chat.ChatOptions>().BindConfiguration(Kalla.Answering.Chat.ChatOptions.SectionName)
            .Validate(o => o.AgentKeepAlive > TimeSpan.Zero, Kalla.Answering.Chat.ChatOptions.AgentKeepAliveInvalid).ValidateOnStart();
        builder.Services.AddSingleton<Kalla.Answering.Chat.GatewayChatClient>();
        // Tools design §2.3, §3.3, admin design §4.9: the panel's agent runs reach server tools through this process's hub, and skill files.
        builder.Services.AddSingleton<Kalla.Infrastructure.Access.ISkillFileReader, Kalla.Infrastructure.Access.SkillFileReader>();
        builder.Services.AddSingleton(sp => new Kalla.Answering.Agent.AgentToolServices(sp.GetRequiredService<Kalla.Domain.Tools.IToolHub>(),
            sp.GetRequiredService<Kalla.Tools.ToolDisableList>().DisabledToolIds, sp.GetRequiredService<Kalla.Infrastructure.Access.ISkillFileReader>()));
        builder.Services.AddSingleton<AdminTestPanel>();
    }

    // Tool servers (tools design §4): the hub's registry read from the database, and B-91's discovery, connection test and drift
    // polling on short-lived connections (tools design §4.4); the hub and the drift leader are in AddAdminHostedServices.
    private static void AddToolServers(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<Kalla.Tools.IToolRegistrySource, Kalla.Tools.DatabaseToolRegistrySource>();
        builder.Services.AddSingleton<Kalla.Tools.Connections.ToolServerProbe>();
        builder.Services.AddOptions<ToolDriftOptions>().BindConfiguration(Kalla.Tools.ToolsOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        // The tool server routes' service (one per request, as the gateway's feature services).
        builder.Services.AddScoped<ToolServerService>();
    }
}
