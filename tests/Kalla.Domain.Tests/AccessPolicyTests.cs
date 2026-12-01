using Kalla.Domain.Access;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tests;

/// <summary>Identity design §4.3 steps 0–11 as a table (the policy is pure, §4.2): the first failing step decides.</summary>
public sealed class AccessPolicyTests
{
    private static readonly Guid OwuiId = Guid.NewGuid(), InternalId = Guid.NewGuid(), IntegrationId = Guid.NewGuid(), WidgetId = Guid.NewGuid();
    private static readonly Guid PublicAssistant = Guid.NewGuid(), InternalAssistant = Guid.NewGuid(), SensitiveAssistant = Guid.NewGuid();
    private static readonly Guid Unpublished = Guid.NewGuid(), OtherAudience = Guid.NewGuid(), DepartmentAudience = Guid.NewGuid();
    private static readonly Guid PublicCollection = Guid.NewGuid(), SensitiveCollection = Guid.NewGuid(), DeletedCollection = Guid.NewGuid();
    private static readonly Guid Department = Guid.NewGuid();

    private static readonly AccessPolicy Policy = new(AccessPolicy.DefaultKnowledgeClientKinds);

    private static readonly PolicySnapshot Config = Build();

    private static PolicySnapshot Build()
    {
        var clients = new[]
        {
            new ClientEntry(OwuiId, "Open WebUI", ClientKinds.OpenWebUi, Classification.Internal, StoresHistory: true, IsEnabled: true),
            new ClientEntry(InternalId, "rag-internal", ClientKinds.Internal, Classification.Sensitive, false, true),
            new ClientEntry(IntegrationId, "Integration", ClientKinds.Integration, Classification.Internal, false, true),
            new ClientEntry(WidgetId, "Widget", ClientKinds.Widget, Classification.Public, false, true),
        }.ToDictionary(c => c.Id);
        PublishedVersionEntry Version() => new(Guid.NewGuid(), 1, "fors/chat-eu", [CollectionLink.Whole(PublicCollection)]);
        AssistantEntry Assistant(Guid id, string level, PublishedVersionEntry? version, params AudienceEntry[] audiences) =>
            new(id, id.ToString("N"), "A", level, HistoryModes.None, AssistantStates.Active, Department, null, version, audiences);
        AudienceEntry ClientAudience(Guid client) => new(AssistantAudienceKinds.Client, client, null);
        var everyone = new[] { ClientAudience(OwuiId), ClientAudience(InternalId), ClientAudience(IntegrationId), ClientAudience(WidgetId) };
        var assistants = new[]
        {
            Assistant(PublicAssistant, Classification.Public, Version(), everyone),
            Assistant(InternalAssistant, Classification.Internal, Version(), everyone),
            Assistant(SensitiveAssistant, Classification.Sensitive, Version(), everyone),
            Assistant(Unpublished, Classification.Public, null, everyone),
            Assistant(OtherAudience, Classification.Public, Version(), ClientAudience(Guid.NewGuid())),
            Assistant(DepartmentAudience, Classification.Public, Version(), new AudienceEntry("department", Department, null)),
        }.ToDictionary(a => a.Id);
        CollectionEntry Collection(Guid id, string level, bool deleted = false) =>
            new(id, id.ToString("N"), "C", Department, level, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, deleted);
        var collections = new[]
        {
            Collection(PublicCollection, Classification.Public), Collection(SensitiveCollection, Classification.Sensitive),
            Collection(DeletedCollection, Classification.Public, deleted: true),
        }.ToDictionary(c => c.Id);
        var levels = new[]
        {
            new LevelPolicyEntry(Classification.Public, [HistoryModes.None], false),
            new LevelPolicyEntry(Classification.Internal, [HistoryModes.None], false),
            new LevelPolicyEntry(Classification.Sensitive, [HistoryModes.None], ClientsWithoutHistoryOnly: true),
        }.ToDictionary(l => l.Classification, StringComparer.Ordinal);
        return PolicySnapshot.Empty with { Version = 7, Clients = clients, Assistants = assistants, Collections = collections, LevelPolicies = levels };
    }

    private static RagPrincipal Who(Guid client, CredentialKind credential, SubjectKind subject = SubjectKind.Application, MembershipFacts? membership = null,
        KeyEntry? key = null, params string[] permissions) =>
        new(subject, "s", null, null, Config.Clients[client], credential, key, new HashSet<string>(permissions), membership ?? MembershipFacts.None, 7);

    public static TheoryData<string, RagPrincipal, ResourceRef, RagAction, bool, string, int> Cases() => new()
    {
        { "open-webui chats with an internal assistant", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Assistant(InternalAssistant), RagAction.Chat, true, "ok", 200 },
        { "1a: open-webui may not search", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Collection(PublicCollection), RagAction.Search, false, "1a", 403 },
        { "2: open-webui with a token", Who(OwuiId, CredentialKind.AccessToken, SubjectKind.OwuiUser, permissions: "Chat.Use"), ResourceRef.Assistant(PublicAssistant), RagAction.Chat, false, "2", 403 },
        { "3: anonymous outside a widget", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.Anonymous), ResourceRef.Assistant(PublicAssistant), RagAction.Chat, false, "3", 403 },
        { "3: a widget subject that is not anonymous", Who(WidgetId, CredentialKind.PublicKey, SubjectKind.OwuiUser), ResourceRef.Assistant(PublicAssistant), RagAction.Chat, false, "3", 403 },
        { "4: a pk key may not call tools", Who(WidgetId, CredentialKind.PublicKey, SubjectKind.Anonymous), ResourceRef.Assistant(PublicAssistant), RagAction.ToolCall, false, "4", 403 },
        { "5: no published version", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Assistant(Unpublished), RagAction.Chat, false, "5", 404 },
        { "5: an unknown assistant", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Assistant(Guid.NewGuid()), RagAction.Chat, false, "5", 404 },
        { "5: a deleted collection", Who(InternalId, CredentialKind.ServiceKey), ResourceRef.Collection(DeletedCollection), RagAction.Search, false, "5", 404 },
        { "6: outside the key's assistant scope", Who(IntegrationId, CredentialKind.SecretKey, key: new KeyEntry(Guid.NewGuid(), IntegrationId, "sk", null, [InternalAssistant], [], null)), ResourceRef.Assistant(PublicAssistant), RagAction.Chat, false, "6", 404 },
        { "7: above the client ceiling", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Assistant(SensitiveAssistant), RagAction.Chat, false, "7", 404 },
        { "7: a widget (public ceiling) and an internal assistant", Who(WidgetId, CredentialKind.PublicKey, SubjectKind.Anonymous), ResourceRef.Assistant(InternalAssistant), RagAction.Chat, false, "7", 404 },
        { "9: sensitive needs a client without history", Who(InternalId, CredentialKind.ServiceKey), ResourceRef.Assistant(SensitiveAssistant), RagAction.Chat, true, "ok", 200 },
        { "10: no audience row for this client", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser), ResourceRef.Assistant(OtherAudience), RagAction.Chat, false, "10", 404 },
        { "10: an application never matches a department row", Who(IntegrationId, CredentialKind.SecretKey), ResourceRef.Assistant(DepartmentAudience), RagAction.Chat, false, "10", 404 },
        { "11: a department row with unknown membership", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser, new MembershipFacts(new HashSet<Guid>(), new HashSet<string>(), Known: false)), ResourceRef.Assistant(DepartmentAudience), RagAction.Chat, false, "11", 503 },
        { "10: a department row with that department", Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser, new MembershipFacts(new HashSet<Guid> { Department }, new HashSet<string>(), true)), ResourceRef.Assistant(DepartmentAudience), RagAction.Chat, true, "ok", 200 },
        { "internal searches a sensitive collection", Who(InternalId, CredentialKind.ServiceKey), ResourceRef.Collection(SensitiveCollection), RagAction.Search, true, "ok", 200 },
        { "2: internal with a secret key", Who(InternalId, CredentialKind.SecretKey), ResourceRef.Collection(PublicCollection), RagAction.Search, false, "2", 403 },
        { "a grant reads a document of its collection", Who(OwuiId, CredentialKind.DownloadGrant), ResourceRef.Collection(PublicCollection), RagAction.ReadDocument, true, "ok", 200 },
        { "4: a grant never searches", Who(OwuiId, CredentialKind.DownloadGrant), ResourceRef.Collection(PublicCollection), RagAction.Search, false, "4", 403 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_first_failing_step_decides(string name, RagPrincipal who, ResourceRef what, RagAction action, bool allowed, string step, int status)
    {
        var decision = Policy.Decide(who, what, action, Config, confirmed: true);

        decision.Allowed.ShouldBe(allowed, name);
        decision.Step.ShouldBe(step, name);
        decision.HttpStatus.ShouldBe(status, name);
        decision.ConfigVersion.ShouldBe(7);
    }

    [Fact]
    public void An_unconfirmed_snapshot_refuses_everything_with_503()
    {
        var decision = Policy.Decide(Who(InternalId, CredentialKind.ServiceKey), ResourceRef.Collection(PublicCollection), RagAction.Search, Config, confirmed: false);

        decision.ShouldBe(AccessDecision.Deny("0", DenyReasons.ConfigUnconfirmed, 503, 7));
    }

    [Fact]
    public void Allowed_decisions_carry_the_level_and_its_residency_ceiling()
    {
        var who = Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser);
        var publicDecision = Policy.Decide(who, ResourceRef.Assistant(PublicAssistant), RagAction.Chat, Config, true);
        var internalDecision = Policy.Decide(who, ResourceRef.Assistant(InternalAssistant), RagAction.Chat, Config, true);

        (publicDecision.EffectiveLevel, publicDecision.MaxResidency).ShouldBe((Classification.Public, Residency.External));
        (internalDecision.EffectiveLevel, internalDecision.MaxResidency).ShouldBe((Classification.Internal, Residency.Eu));
    }

    [Fact]
    public void A_disabled_or_unparsable_client_and_a_foreign_key_are_refused_at_step_1()
    {
        var disabled = Config with { Clients = new Dictionary<Guid, ClientEntry>(Config.Clients) { [OwuiId] = Config.Clients[OwuiId] with { IsEnabled = false } } };
        var bad = Config with { Clients = new Dictionary<Guid, ClientEntry>(Config.Clients) { [OwuiId] = Config.Clients[OwuiId] with { Ceiling = "secret" } } };
        var who = Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser);

        Policy.Decide(who, ResourceRef.Assistant(PublicAssistant), RagAction.Chat, disabled, true).Reason.ShouldBe(DenyReasons.ClientDisabled);
        Policy.Decide(who, ResourceRef.Assistant(PublicAssistant), RagAction.Chat, bad, true).Reason.ShouldBe(DenyReasons.ClientDisabled);
        Policy.Decide(who with { Key = new KeyEntry(Guid.NewGuid(), Guid.NewGuid(), "sk", null, [], [], null) }, ResourceRef.Assistant(PublicAssistant), RagAction.Chat, Config, true)
            .Reason.ShouldBe(DenyReasons.ClientUnknown);
    }

    [Fact]
    public void Filter_keeps_only_allowed_resources()
    {
        var who = Who(OwuiId, CredentialKind.SecretKey, SubjectKind.OwuiUser);
        var all = Config.Assistants.Keys.Select(ResourceRef.Assistant).ToList();

        Policy.Filter(who, all, RagAction.ListModels, Config, true).Select(r => r.Id)
            .ShouldBe([PublicAssistant, InternalAssistant], ignoreOrder: true);
    }

    [Fact]
    public void A_deleted_collection_leaves_its_slug_to_a_new_one()
    {
        // Decisions "Deleting knowledge bases, sources and assistants": the slug is unique among collections that are not deleted.
        Guid deleted = Guid.NewGuid(), live = Guid.NewGuid(), gone = Guid.NewGuid();
        var snapshot = PolicySnapshot.Empty with
        {
            Collections = new Dictionary<Guid, CollectionEntry>
            {
                [deleted] = new(deleted, "bygglov", "Bygglov", Department, Classification.Public, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, true),
                [live] = new(live, "bygglov", "Bygglov", Department, Classification.Public, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, false),
                [gone] = new(gone, "arkiv", "Arkiv", Department, Classification.Public, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, true),
            },
        };

        snapshot.CollectionsBySlug["bygglov"].Id.ShouldBe(live);
        // A slug of deleted collections only still resolves, so the policy refuses it with its own reason.
        snapshot.CollectionsBySlug["arkiv"].Id.ShouldBe(gone);
    }
}

/// <summary>
/// <c>/mcp</c> (B-95; tools design §7.3, identity §4.3, §8): <see cref="RagAction.McpCall"/> is open to <c>mcp-client</c>
/// rows with <c>Mcp.Use</c>, and a collection decided directly needs a <c>CollectionAudiences</c> row within the ceiling.
/// </summary>
public sealed class McpAccessPolicyTests
{
    private static readonly Guid McpId = Guid.NewGuid(), InternalMcpId = Guid.NewGuid(), OwuiId = Guid.NewGuid();
    private static readonly Guid ForClient = Guid.NewGuid(), ForInternalClient = Guid.NewGuid(), ForGroup = Guid.NewGuid(), ForDepartment = Guid.NewGuid(),
        NoAudience = Guid.NewGuid(), ForOther = Guid.NewGuid();
    private static readonly Guid Department = Guid.NewGuid();
    private static readonly AccessPolicy Policy = new(AccessPolicy.DefaultKnowledgeClientKinds);
    private static readonly PolicySnapshot Config = Build();

    private static PolicySnapshot Build()
    {
        var clients = new[]
        {
            new ClientEntry(McpId, "VS Code", ClientKinds.McpClient, Classification.Public, false, true) { OAuthClientId = "vscode" },
            new ClientEntry(InternalMcpId, "Copilot", ClientKinds.McpClient, Classification.Internal, false, true) { OAuthClientId = "copilot" },
            new ClientEntry(OwuiId, "Open WebUI", ClientKinds.OpenWebUi, Classification.Internal, true, true),
        }.ToDictionary(c => c.Id);
        CollectionEntry Collection(Guid id, string level) => new(id, id.ToString("N"), "C", Department, level, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, false);
        var collections = new[]
        {
            Collection(ForClient, Classification.Public), Collection(ForInternalClient, Classification.Internal), Collection(ForGroup, Classification.Public),
            Collection(ForDepartment, Classification.Public), Collection(NoAudience, Classification.Public), Collection(ForOther, Classification.Public),
        }.ToDictionary(c => c.Id);
        AudienceEntry Client(Guid id) => new(CollectionAudienceKinds.Client, id, null);
        var audiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>
        {
            [ForClient] = [Client(McpId), Client(InternalMcpId)],
            [ForInternalClient] = [Client(McpId), Client(InternalMcpId)],
            [ForGroup] = [new(CollectionAudienceKinds.Group, null, "bygg-handläggare")],
            [ForDepartment] = [new(CollectionAudienceKinds.Department, Department, null)],
            [ForOther] = [Client(Guid.NewGuid())],
        };
        var levels = Classification.All.ToDictionary(l => l, l => new LevelPolicyEntry(l, [HistoryModes.None], false), StringComparer.Ordinal);
        return PolicySnapshot.Empty with { Version = 9, Clients = clients, Collections = collections, CollectionAudiences = audiences, LevelPolicies = levels };
    }

    private static RagPrincipal User(Guid client, MembershipFacts? membership = null, string permission = "Mcp.Use", CredentialKind credential = CredentialKind.AccessToken) =>
        new(SubjectKind.EntraUser, "u", null, null, Config.Clients[client], credential, null, new HashSet<string> { permission },
            membership ?? new MembershipFacts(new HashSet<Guid>(), new HashSet<string>(StringComparer.Ordinal), true), 9);

    private static MembershipFacts Groups(params string[] groups) => new(new HashSet<Guid>(), new HashSet<string>(groups, StringComparer.Ordinal), true);

    public static TheoryData<string, RagPrincipal, Guid, bool, string, int> Cases() => new()
    {
        { "a client row", User(McpId), ForClient, true, "ok", 200 },
        { "7: a public ceiling client and an internal collection", User(McpId), ForInternalClient, false, "7", 404 },
        { "an internal ceiling client and an internal collection", User(InternalMcpId), ForInternalClient, true, "ok", 200 },
        { "a group row with that group", User(McpId, Groups("bygg-handläggare")), ForGroup, true, "ok", 200 },
        { "10: a group row without that group", User(McpId, Groups("annat")), ForGroup, false, "10", 404 },
        { "11: a group row with unknown membership", User(McpId, new MembershipFacts(new HashSet<Guid>(), new HashSet<string>(), false)), ForGroup, false, "11", 503 },
        { "10: a department row, departments not resolved for tokens", User(McpId), ForDepartment, false, "10", 404 },
        { "10: no audience rows", User(McpId), NoAudience, false, "10", 404 },
        { "10: another client's row", User(McpId), ForOther, false, "10", 404 },
        { "4: without Mcp.Use", User(McpId, permission: "Knowledge.Read"), ForClient, false, "4", 403 },
        { "2: an mcp-client with a key", User(McpId, credential: CredentialKind.SecretKey), ForClient, false, "2", 403 },
        { "1a: /mcp for another client kind", User(OwuiId, credential: CredentialKind.SecretKey), ForClient, false, "1a", 403 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void An_mcp_call_on_a_collection_needs_an_audience_row_within_the_ceiling(string name, RagPrincipal who, Guid collection, bool allowed, string step, int status)
    {
        var decision = Policy.Decide(who, ResourceRef.Collection(collection), RagAction.McpCall, Config, confirmed: true);

        decision.Allowed.ShouldBe(allowed, name);
        decision.Step.ShouldBe(step, name);
        decision.HttpStatus.ShouldBe(status, name);
    }

    [Fact]
    public void An_mcp_client_never_uses_the_knowledge_routes()
    {
        // Step 1a: Knowledge:OpenToClientKinds (internal by default) still gates Search for the same principal.
        Policy.Decide(User(McpId, permission: "Knowledge.Read"), ResourceRef.Collection(ForClient), RagAction.Search, Config, true).Step.ShouldBe("1a");
    }
}
