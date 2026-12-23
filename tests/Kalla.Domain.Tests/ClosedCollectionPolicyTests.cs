using Kalla.Domain.Access;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tests;

/// <summary>
/// A closed collection (Decisions "Sources that need a sign-in") in the access policy: a caller that gets the text itself, over
/// <c>/mcp</c> or the knowledge routes, gets nothing until a platform admin allows it, whatever the audiences say; the platform's own
/// client and an assistant's chat are as for any collection.
/// </summary>
public sealed class ClosedCollectionPolicyTests
{
    private static readonly Guid Mcp = Guid.NewGuid(), Integration = Guid.NewGuid(), Teams = Guid.NewGuid(), Owui = Guid.NewGuid(), Internal = Guid.NewGuid();
    private static readonly Guid Collection = Guid.NewGuid(), Open = Guid.NewGuid(), Assistant = Guid.NewGuid();

    /// <summary>A policy whose knowledge routes a deployment has opened to every client kind, so the collection's own rule decides.</summary>
    private static readonly AccessPolicy Policy = new(new HashSet<string>(ClientKinds.All, StringComparer.Ordinal));

    private static PolicySnapshot Config(bool closed, bool allowed)
    {
        ClientEntry Client(Guid id, string kind) => new(id, kind, kind, Classification.Internal, false, true);
        CollectionEntry Entry(Guid id) => new(id, id.ToString("N"), "C", Guid.NewGuid(), Classification.Internal, Guid.NewGuid(), "{}", DateTimeOffset.UnixEpoch, false);
        Guid[] clients = [Mcp, Integration, Teams, Owui, Internal];
        AudienceEntry[] everyone = [.. clients.Select(c => new AudienceEntry(CollectionAudienceKinds.Client, c, null)), new(CollectionAudienceKinds.Group, null, "staff")];
        return PolicySnapshot.Empty with
        {
            Version = 1,
            Clients = new[]
            {
                Client(Mcp, ClientKinds.McpClient), Client(Integration, ClientKinds.Integration), Client(Teams, ClientKinds.Teams),
                Client(Owui, ClientKinds.OpenWebUi), Client(Internal, ClientKinds.Internal),
            }.ToDictionary(c => c.Id),
            Collections = new[] { Entry(Collection) with { Closed = closed, McpAllowed = allowed }, Entry(Open) }.ToDictionary(c => c.Id),
            CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>> { [Collection] = everyone, [Open] = everyone },
            Assistants = new Dictionary<Guid, AssistantEntry>
            {
                [Assistant] = new(Assistant, "a", "A", Classification.Internal, HistoryModes.None, AssistantStates.Active, Guid.NewGuid(), null,
                    new PublishedVersionEntry(Guid.NewGuid(), 1, "m", [CollectionLink.Whole(Open), CollectionLink.Whole(Collection)]), everyone),
            },
            LevelPolicies = Classification.All.ToDictionary(l => l, l => new LevelPolicyEntry(l, [HistoryModes.None], false), StringComparer.Ordinal),
        };
    }

    private static RagPrincipal Who(PolicySnapshot config, Guid client, CredentialKind credential)
    {
        var entry = config.Clients[client];
        var kind = credential == CredentialKind.AccessToken ? SubjectKind.EntraUser : SubjectKind.Application;
        return new(kind, "u", null, null, entry, credential, null, new HashSet<string> { "Mcp.Use", "Knowledge.Read", "Chat.Use" },
            new MembershipFacts(new HashSet<Guid>(), new HashSet<string> { "staff" }, true), 1);
    }

    /// <summary>Every caller that would get the collection's text, on the route it uses.</summary>
    public static TheoryData<string, Guid, CredentialKind, RagAction> TokenCallers() => new()
    {
        { "/mcp", Mcp, CredentialKind.AccessToken, RagAction.McpCall },
        { "a search by an MCP client", Mcp, CredentialKind.AccessToken, RagAction.Search },
        { "a document read by an MCP client", Mcp, CredentialKind.AccessToken, RagAction.ReadDocument },
        { "a search by an integration's key", Integration, CredentialKind.SecretKey, RagAction.Search },
        { "a document read by an integration's key", Integration, CredentialKind.SecretKey, RagAction.ReadDocument },
        { "a search by an integration's token", Integration, CredentialKind.AccessToken, RagAction.Search },
        { "a search in Teams", Teams, CredentialKind.AccessToken, RagAction.Search },
        { "a search with the chat's key", Owui, CredentialKind.SecretKey, RagAction.Search },
    };

    [Theory]
    [MemberData(nameof(TokenCallers))]
    public void A_closed_collection_gives_a_token_caller_nothing_until_it_is_allowed_whatever_the_audiences_say(string name, Guid client, CredentialKind credential,
        RagAction action)
    {
        AccessDecision Decide(PolicySnapshot config, Guid collection) => Policy.Decide(Who(config, client, credential), ResourceRef.Collection(collection), action, config, true);

        Decide(Config(closed: false, allowed: false), Collection).Allowed.ShouldBeTrue(name + ": the audience alone decides an open one");
        var refused = Decide(Config(closed: true, allowed: false), Collection);
        (refused.Allowed, refused.Step, refused.Reason, refused.HttpStatus).ShouldBe((false, "9a", DenyReasons.ClosedCollection, 404), name);
        Decide(Config(closed: true, allowed: false), Open).Allowed.ShouldBeTrue(name + ": another collection is not closed with it");
        Decide(Config(closed: true, allowed: true), Collection).Allowed.ShouldBeTrue(name + ": allowed by a platform admin");
        // A list leaves it out without a word.
        var config = Config(closed: true, allowed: false);
        Policy.Filter(Who(config, client, credential), [ResourceRef.Collection(Collection), ResourceRef.Collection(Open)], action, config, true)
            .ShouldBe([ResourceRef.Collection(Open)], name);
    }

    [Fact]
    public void Allowing_mcp_still_needs_an_audience()
    {
        var config = Config(closed: true, allowed: true) with { CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>() };
        Policy.Decide(Who(config, Mcp, CredentialKind.AccessToken), ResourceRef.Collection(Collection), RagAction.McpCall, config, true).Step.ShouldBe("10");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_platforms_own_client_and_an_assistants_chat_are_as_for_any_collection(bool closed)
    {
        var config = Config(closed, allowed: false);
        Policy.Decide(Who(config, Internal, CredentialKind.ServiceKey), ResourceRef.Collection(Collection), RagAction.Search, config, true).Allowed.ShouldBeTrue();
        Policy.Decide(Who(config, Internal, CredentialKind.ServiceKey), ResourceRef.Assistant(Assistant), RagAction.Chat, config, true).Allowed.ShouldBeTrue();
        Policy.Decide(Who(config, Owui, CredentialKind.SecretKey), ResourceRef.Assistant(Assistant), RagAction.Chat, config, true).Allowed.ShouldBeTrue();
        Policy.Decide(Who(config, Integration, CredentialKind.SecretKey), ResourceRef.Assistant(Assistant), RagAction.Chat, config, true).Allowed.ShouldBeTrue();
    }

    [Fact]
    public void An_mcp_client_does_not_get_round_the_switch_through_an_assistant()
    {
        AccessDecision Chat(PolicySnapshot config) => Policy.Decide(Who(config, Mcp, CredentialKind.AccessToken), ResourceRef.Assistant(Assistant), RagAction.Chat, config, true);

        Chat(Config(closed: false, allowed: false)).Allowed.ShouldBeTrue();
        var refused = Chat(Config(closed: true, allowed: false));
        (refused.Allowed, refused.Step, refused.Reason).ShouldBe((false, "9a", DenyReasons.ClosedCollection));
        Chat(Config(closed: true, allowed: true)).Allowed.ShouldBeTrue();
    }
}
