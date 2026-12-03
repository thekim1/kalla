using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Scalar.AspNetCore;
using Kalla.AdminApi;
using Kalla.Domain.Admin;
using Kalla.Infrastructure;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Jobs;
using Kalla.Infrastructure.Security;
using Kalla.Infrastructure.Stores;

if (await WebDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddDeploymentSecrets();
builder.AddServiceDefaults();
builder.AddKallaWebDefaults(maxRequestBodySize: 1024 * 1024, errors =>
{
    errors.Title = "The action could not be completed";
    // Database refusals are the caller's to resolve, each with its admin error code (admin design §4.1).
    errors.Translators.Add(AdminDatabaseFaults.Translate);
});
builder.AddRagDatabase(admitAtStart: true);
// Admin actions enqueue worker jobs in their own transaction (H4, #28); the admin registers no rag_jobs listener.
builder.AddRagJobQueue();
// Upload batches (admin design §4.5): staged under tmp/, promoted to uploads/ at commit (BlobStore:Root).
builder.AddRagBlobStore();
// Internal uploads are envelope-encrypted when staged (data-model §7, #181): KeyProvider:Directory holds rag-blob-internal.
builder.AddRagBlobEnvelope();
// API keys (identity §6.4): hashed with Security:KeyPepper as kalla-api does; resolved when a key is created or rotated.
builder.Services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.SectionName);
builder.Services.AddSingleton<AdminKeyHasher>();
builder.AddRagDataProtection();
// Sign-in values from the deployment, the setup wizard's settings or the defaults (identity design §19); the wizard's secret encrypted.
builder.Services.AddSingleton<SettingsSecretProtector>();
builder.Services.AddScoped<SignInSettings>();
// Open WebUI's sign-in values (identity design §19, "Open WebUI"): shown here, saved in setup mode, served to Open WebUI by kalla-api.
builder.Services.AddScoped<OpenWebUiSignInReader>();
builder.Services.AddScoped<OpenWebUiSignInSettings>();
// Setup mode (identity design §19): the setup code, sessions and test sign-in; evaluated at start, which writes the code to standard output.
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
builder.Services.AddHostedService<SetupStartup>();
// Explain access (identity §4.9): the policy snapshot loaded at the current version for each question (no monitor: the
// admin applies no outbox), and the api's policy with the same Knowledge:OpenToClientKinds.
builder.Services.TryAddSingleton<ConfigVersionState>();
builder.Services.AddSingleton(sp => new Kalla.Infrastructure.Access.PolicySnapshotStore(sp.GetRequiredService<NpgsqlDataSource>(),
    sp.GetRequiredService<ConfigVersionState>(), sp.GetRequiredService<ILogger<Kalla.Infrastructure.Access.PolicySnapshotStore>>()));
builder.Services.AddSingleton<Kalla.Domain.Access.IAccessPolicy>(new Kalla.Domain.Access.AccessPolicy(new HashSet<string>(
    builder.Configuration.GetSection("Knowledge:OpenToClientKinds").Get<string[]>() ?? ["internal"], StringComparer.Ordinal)));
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
builder.Services.AddSingleton<Kalla.Tools.IToolRegistrySource, Kalla.Tools.DatabaseToolRegistrySource>();
// The gateway client of item 13: the model mirror, canary embeddings and checks, V8's /v1/models check and the key status.
builder.AddGatewayClient(GatewayApi.HttpClientName);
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
builder.Services.AddSingleton<GatewayModelSync>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GatewayModelSync>());
builder.Services.AddScoped<GatewayModelCheck>();
builder.Services.AddSingleton<GatewayModelAvailability>(); // the pickers' availability flag, 5 minutes per ceiling (#447)
builder.Services.AddSingleton<EmbeddingCanaryCheck>();
builder.Services.AddSingleton<EmbeddingProfileTester>();
// The retrieval test (admin design §4.9): the search core on the process's data source, query embeddings on their own gateway client.
builder.AddGatewayClient(Kalla.Answering.GatewayQueryEmbedder.HttpClientName, retryFailed: false); // its own retry (knowledge §5.3)
// The assistant test panel reranks as chat does when the assistant reranks (knowledge design §6.7), on its own gateway client.
builder.AddGatewayClient(Kalla.Retrieval.ChatModelReranker.HttpClientName);
builder.Services.AddSingleton<AdminRetrieval>();
// The test panel (admin design §4.9): chat's gateway client and options, the panel over Kalla.Answering's chat pipeline.
builder.AddGatewayClient(Kalla.Answering.Chat.GatewayChatClient.HttpClientName);
builder.Services.AddOptions<Kalla.Answering.Chat.ChatOptions>().BindConfiguration(Kalla.Answering.Chat.ChatOptions.SectionName)
    .Validate(o => o.AgentKeepAlive > TimeSpan.Zero, Kalla.Answering.Chat.ChatOptions.AgentKeepAliveInvalid).ValidateOnStart();
builder.Services.AddSingleton<Kalla.Answering.Chat.GatewayChatClient>();
// Tools design §2.3, §3.3, admin design §4.9: the panel's agent runs reach server tools through this process's hub, and skill files.
builder.Services.AddSingleton<Kalla.Infrastructure.Access.ISkillFileReader, Kalla.Infrastructure.Access.SkillFileReader>();
builder.Services.AddSingleton(sp => new Kalla.Answering.Agent.AgentToolServices(sp.GetRequiredService<Kalla.Domain.Tools.IToolHub>(),
    sp.GetRequiredService<Kalla.Tools.ToolDisableList>().DisabledToolIds, sp.GetRequiredService<Kalla.Infrastructure.Access.ISkillFileReader>()));
builder.Services.AddSingleton<AdminTestPanel>();
builder.Services.AddSingleton<AssistantTestRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AssistantTestRunner>());
builder.Services.AddSingleton<SkillGateRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SkillGateRunner>());
// B-58 (processing §14.8): the nightly answer run, while Settings.EvaluationAnswerQuestions is above 0.
builder.Services.AddSingleton<AnswerEvaluationService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AnswerEvaluationService>());
builder.Services.AddHostedService<RetentionService>();
builder.Services.AddHostedService<PublishReportLinker>();
// B-91 (tools design §4.4): discovery, the connection test and drift polling on short-lived connections, and the drift leader.
builder.Services.AddSingleton<Kalla.Tools.Connections.ToolServerProbe>();
builder.Services.AddOptions<ToolDriftOptions>().BindConfiguration(Kalla.Tools.ToolsOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton<DefinitionDriftMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DefinitionDriftMonitor>());
// The handbook's built-in knowledge base kept in step with the bundle the image carries (admin design §19.1).
builder.Services.AddSingleton<HandbookSync>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<HandbookSync>());
// Help's handbook (admin design §19.4): the bundle under Handbook:Path, read once, only its listed files served.
builder.Services.AddSingleton<HandbookBundle>();
// The handbook search on the retrieval test's core (admin design §19.3, §19.4), and what is kept of the assistant's searches: counts.
builder.Services.AddScoped<HandbookSearch>();
builder.Services.AddScoped<HandbookSearchCounts>();
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy(AdminRateLimits.PerUser, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.Identity?.IsAuthenticated == true ? AdminActor.SubjectOf(http.User) : http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = http.RequestServices.GetRequiredService<IOptions<AdminOptions>>().Value.RequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
    o.AddPolicy(AssistantTestEndpoints.RatePolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.Identity?.IsAuthenticated == true ? AdminActor.SubjectOf(http.User) : http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = AssistantTestEndpoints.QuestionsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy(AdminAssistantEndpoints.RatePolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.Identity?.IsAuthenticated == true ? AdminActor.SubjectOf(http.User) : http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = AdminAssistantEndpoints.TurnsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.RejectWithProblem("Too many requests. Wait a minute.");
});
builder.AddAdminAuthentication();

var app = builder.Build();
app.UseKallaWebDefaults();
// Pipeline order copied from the gateway admin (admin design §2.3).
app.UseKallaSecurityHeaders(o =>
{
    o.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    o.NoStorePrefixes.Add("/api");
    o.NoStorePrefixes.Add("/bff");
});
app.UseApiReferencePolicy("/scalar", ScalarOptions.NonceHttpContextItemKey);
app.UseProblemDetailsForEmptyErrors("The action could not be completed");
// Outside authentication and authorization, so it sees their 403s and the signed-in user afterwards.
app.UseMiddleware<AdminActivityMiddleware>();
// Before authentication: a setup test's callback (state rag-setup-test.*) is taken here; every other request passes on (identity design §19).
app.UseMiddleware<SetupCallbackMiddleware>();
// Before authentication: the sign-in start, callback and sign-out read the current sign-in values (identity design §19, "Reload").
app.UseMiddleware<AdminSignInRefreshMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
// Before antiforgery: /bff/setup answers 404 to everything while setup is closed.
app.UseMiddleware<SetupGateMiddleware>();
app.UseMiddleware<AdminAntiforgeryMiddleware>();
// After authorization and antiforgery: a change to the built-in handbook's knowledge base is refused in one place (admin design §19.1).
app.UseMiddleware<HandbookGuard>();
app.MapDefaultEndpoints();
app.MapAdminAuthentication();
app.MapGatewayBranding();
app.MapSetupMode();

// /api needs a rag-* role (Read); each endpoint adds its own policy from the permission matrix (admin design §3.4).
var api = app.MapGroup("/api").RequireAuthorization(AdminPolicies.Read).RequireRateLimiting(AdminRateLimits.PerUser)
    .AddEndpointFilter<AdminValidationFilter>();
api.MapGet("/ping", () => Results.Ok(new { ok = true })).RequireAuthorization(AdminPolicies.Read);
api.MapClients();
api.MapCollections();
api.MapCollectionSharing();
api.MapCollectionAudiences();
api.MapDepartmentMoves();
api.MapSetup();
api.MapFeedback();
api.MapEvaluation();
api.MapSiteProfiles();
api.MapAssistants();
api.MapAssistantTemplates();
api.MapSkills();
api.MapToolServers();
api.MapSources();
api.MapRuns();
api.MapPiiReport();
api.MapDocuments();
api.MapAudit();
api.MapExplainAccess();
api.MapPreviews();
api.MapTestRetrieval();
api.MapAssistantTest();
api.MapAdminAssistant();
api.MapAssistantTestQuestions();
api.MapAnswerEvaluation();
api.MapPipelines();
api.MapUploads();
api.MapKeys();
api.MapOrganisation();
api.MapSettings();
api.MapPromptTexts();
api.MapDataProtection();
api.MapTemplates();
app.MapOpenApi().RequireAuthorization(AdminPolicies.Admin);
app.MapScalarApiReference(o => o.WithTitle("Källa Admin API").WithNonce().DisableDefaultFonts()).RequireAuthorization(AdminPolicies.Admin);
api.MapGateway();
api.MapCosts();
api.MapGaps();
api.MapDocumentFeedback();
api.MapEmbeddingProfiles();
api.MapHandbook();

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapFallbackToFile("index.html");
app.Run();

/// <summary>Entry point, public for <c>WebApplicationFactory</c> tests.</summary>
public partial class Program;

namespace Kalla.AdminApi
{
    /// <summary>Rate-limit policy names.</summary>
    public static class AdminRateLimits
    {
        /// <summary>Per signed-in user (<c>Admin:RequestsPerMinute</c>, 120).</summary>
        public const string PerUser = "per-user";
    }

    /// <summary>Database refusals as admin faults (admin design §4.1): 23505, 23503, 23514, concurrency, the config lock.</summary>
    public static class AdminDatabaseFaults
    {
        public static ServiceDefaults.ApiFaultException? Translate(Exception exception) => exception switch
        {
            ConfigBusyException => AdminFaults.Of(AdminErrorCodes.ConfigBusy),
            DbUpdateConcurrencyException => AdminFaults.Of(AdminErrorCodes.ConcurrentChange),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } => AdminFaults.Of(AdminErrorCodes.AlreadyExists),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } => AdminFaults.Of(AdminErrorCodes.InUse),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.CheckViolation } check } =>
                AdminFaults.Of(AdminErrorCodes.PlatformRule, new Dictionary<string, string> { ["constraint"] = check.ConstraintName ?? "" }),
            _ => null,
        };
    }
}
