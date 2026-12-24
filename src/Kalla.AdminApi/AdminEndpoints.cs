using Kalla.AdminApi.AdminAssistant;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Documents;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Handbook;
using Kalla.AdminApi.Health;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.Keys;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Pipelines;
using Kalla.AdminApi.Reports;
using Kalla.AdminApi.Settings;
using Kalla.AdminApi.Skills;
using Kalla.AdminApi.Sources;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi;

/// <summary>
/// The admin API's route groups under <c>/api</c>, out of Program.cs so that a feature adds one line here instead of at the end
/// of Program.cs (the merge-conflict measurement, 2026-12-03). The order does not matter: every route has the same order
/// value, and routing chooses by the route's pattern.
/// </summary>
public static class AdminEndpoints
{
    /// <summary>Maps every route group on <paramref name="api"/>. Keep the calls sorted (checked by scripts/check-sorted.py).</summary>
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        api.MapAdminAssistant();
        api.MapAnswerEvaluation();
        api.MapAssistantTemplates();
        api.MapAssistantTest();
        api.MapAssistantTestQuestions();
        api.MapAssistants();
        api.MapAudit();
        api.MapClients();
        api.MapClosedSources();
        api.MapCollectionAudiences();
        api.MapCollectionSharing();
        api.MapCollections();
        api.MapCosts();
        api.MapDataProtection();
        api.MapDepartmentMoves();
        api.MapDocumentFeedback();
        api.MapDocuments();
        api.MapEmbeddingProfiles();
        api.MapEvaluation();
        api.MapExplainAccess();
        api.MapFeedback();
        api.MapGaps();
        api.MapGateway();
        api.MapHandbook();
        api.MapKeys();
        api.MapOrganisation();
        api.MapPiiFalsePositives();
        api.MapPiiReport();
        api.MapPipelines();
        api.MapPlatformHealth();
        api.MapPreviews();
        api.MapPromptTexts();
        api.MapRuns();
        api.MapSettings();
        api.MapSetup();
        api.MapSiteProfiles();
        api.MapSkills();
        api.MapSourceApprovals();
        api.MapSources();
        api.MapTemplates();
        api.MapTestRetrieval();
        api.MapToolServers();
        api.MapUploads();
        return api;
    }
}
