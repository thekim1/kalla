using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Tools.Auth;
using ModelContextProtocol.Protocol;

namespace Kalla.Tools.Tests;

/// <summary>
/// The pool's connections against <see cref="FakeMcpServer"/> (tools design §4.2, §4.3, §4.6, §11.2): the credential on
/// every request, fail closed on a token failure, no redirects, the hosted-subnet check, and the pooling rules.
/// </summary>
public sealed class HubConnectionTests
{
    [Fact]
    public async Task Every_request_carries_the_resolved_token_and_one_client_serves_every_call()
    {
        await using var server = await FakeMcpServer.StartAsync();
        var resolver = new StaticResolver("token-1");
        await using var hub = new HubHarness(resolver);
        var entry = Registries.Server(server.Endpoint);
        var registry = Registries.For(entry);

        (await hub.ListAsync(entry, registry)).Select(t => t.Name).ShouldBe([FakeMcpServer.CalculateFee, FakeMcpServer.ListFeeTypes], ignoreOrder: true);
        await hub.ListAsync(entry, registry);

        server.Authorizations.ShouldNotBeEmpty();
        server.Authorizations.ShouldAllBe(a => a == "Bearer token-1");
        hub.Pool.Count.ShouldBe(1);
        // One verification listing on connect, then the two listings of the test on the same client.
        server.Lists.ShouldBe(3);
        resolver.Resolved.ShouldBe(server.Authorizations.Count);
    }

    [Fact]
    public async Task A_token_failure_sends_nothing_raises_5013_and_disables_the_server_for_the_circuit_period()
    {
        await using var server = await FakeMcpServer.StartAsync();
        var resolver = new StaticResolver(null);
        await using var hub = new HubHarness(resolver);
        var entry = Registries.Server(server.Endpoint);
        var registry = Registries.For(entry);

        var refused = await Should.ThrowAsync<ToolAuthException>(() => hub.ListAsync(entry, registry));

        refused.Code.ShouldBe(ToolAuthException.TokenFailed);
        server.Authorizations.ShouldBeEmpty();
        var events = hub.Events(5013);
        events.ShouldHaveSingleItem().Message.ShouldContain("token_failed");
        hub.Disabled.IsServerDisabled(entry.Id, hub.Time.GetUtcNow()).ShouldBeTrue();
        registry.IsUsable(Registries.FeeToolId, hub.Disabled, hub.Time.GetUtcNow()).ShouldBeFalse();

        // While disabled, a second attempt does not even ask for a token.
        await Should.ThrowAsync<ToolAuthException>(() => hub.ListAsync(entry, registry));
        resolver.Resolved.ShouldBe(1);
        server.Authorizations.ShouldBeEmpty();

        hub.Time.Advance(ToolDisableList.ServerDisablePeriod + TimeSpan.FromSeconds(1));
        hub.Disabled.IsServerDisabled(entry.Id, hub.Time.GetUtcNow()).ShouldBeFalse();
    }

    [Fact]
    public async Task No_credential_is_5013_credential_unavailable()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver(null, ToolAuthException.CredentialUnavailable));
        var entry = Registries.Server(server.Endpoint);

        (await Should.ThrowAsync<ToolAuthException>(() => hub.ListAsync(entry, Registries.For(entry)))).Code.ShouldBe(ToolAuthException.CredentialUnavailable);

        server.Authorizations.ShouldBeEmpty();
        hub.Events(5013).ShouldHaveSingleItem().Message.ShouldContain("credential_unavailable");
    }

    [Theory]
    [InlineData(FakeMcpMode.Unauthorized, "unauthorized", 401)]
    [InlineData(FakeMcpMode.Forbidden, "forbidden", 403)]
    public async Task A_refused_credential_is_5013_with_the_status(FakeMcpMode mode, string reason, int status)
    {
        await using var server = await FakeMcpServer.StartAsync();
        server.Mode = mode;
        var resolver = new StaticResolver("token-1");
        await using var hub = new HubHarness(resolver);
        var entry = Registries.Server(server.Endpoint);

        await Should.ThrowAsync<Exception>(() => hub.ListAsync(entry, Registries.For(entry)));

        var message = hub.Events(5013).ShouldHaveSingleItem().Message;
        message.ShouldContain(reason);
        message.ShouldContain($"status {status}");
        resolver.RefusedCount.ShouldBe(mode == FakeMcpMode.Unauthorized ? 1 : 0);
        hub.Pool.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Refusals_of_one_server_and_reason_are_one_event_a_minute_with_the_count()
    {
        await using var hub = new HubHarness(new StaticResolver("t"));
        var server = Guid.CreateVersion7();

        hub.Refusals.Record(server, ToolRefusals.Unauthorized, System.Net.HttpStatusCode.Unauthorized);
        hub.Refusals.Record(server, ToolRefusals.Unauthorized, System.Net.HttpStatusCode.Unauthorized);
        hub.Refusals.Record(server, ToolRefusals.Unauthorized, System.Net.HttpStatusCode.Unauthorized);
        hub.Refusals.Record(server, ToolRefusals.Forbidden, System.Net.HttpStatusCode.Forbidden);
        hub.Events(5013).Count.ShouldBe(2);

        hub.Time.Advance(TimeSpan.FromMinutes(1));
        hub.Refusals.Record(server, ToolRefusals.Unauthorized, System.Net.HttpStatusCode.Unauthorized);

        var events = hub.Events(5013);
        events.Count.ShouldBe(3);
        events[^1].Message.ShouldContain("x3");
    }

    [Fact]
    public async Task A_redirect_is_refused_and_never_followed()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var target = await FakeMcpServer.StartAsync();
        server.Mode = FakeMcpMode.Redirect;
        server.RedirectTo = target.Endpoint;
        await using var hub = new HubHarness(new StaticResolver("token-1"));
        var entry = Registries.Server(server.Endpoint);

        var refused = await Should.ThrowAsync<ToolConnectionException>(() => hub.ListAsync(entry, Registries.For(entry)));

        refused.Code.ShouldBe(ToolConnectionException.RedirectRefused);
        server.Authorizations.ShouldHaveSingleItem();
        target.Authorizations.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_url_resolving_outside_the_mcp_network_is_refused_before_any_request()
    {
        await using var server = await FakeMcpServer.StartAsync();
        var resolver = new StaticResolver("token-1");
        await using var hub = new HubHarness(resolver, hostedNetworks: ["172.30.9.0/24"]);
        var entry = Registries.Server(server.Endpoint);

        var refused = await Should.ThrowAsync<ToolConnectionException>(() => hub.ListAsync(entry, Registries.For(entry)));

        refused.Code.ShouldBe(ToolConnectionException.OutsideHostedNetwork);
        server.Authorizations.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_host_name_is_resolved_and_checked_on_the_connection()
    {
        await using var server = await FakeMcpServer.StartAsync();
        var byName = new UriBuilder(server.Endpoint) { Host = "mcp-kommun.mcp.invalid" }.Uri;

        // Every address of the name must be inside: one outside refuses the host.
        await using (var mixed = new HubHarness(new StaticResolver("t"), dns: new FixedDns("127.0.0.1", "10.1.2.3")))
        {
            var entry = Registries.Server(byName);
            (await Should.ThrowAsync<ToolConnectionException>(() => mixed.ListAsync(entry, Registries.For(entry)))).Code
                .ShouldBe(ToolConnectionException.OutsideHostedNetwork);
        }

        server.Authorizations.ShouldBeEmpty();

        // Inside: the hub connects to the checked address itself.
        await using var inside = new HubHarness(new StaticResolver("t"), dns: new FixedDns("127.0.0.1"));
        var ok = Registries.Server(byName);
        (await inside.ListAsync(ok, Registries.For(ok))).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("ftp://127.0.0.1/mcp")]
    [InlineData("http://user:pw@127.0.0.1/mcp")]
    public async Task A_url_of_another_form_is_refused(string url)
    {
        await using var hub = new HubHarness(new StaticResolver("t"));
        var entry = Registries.Server(new Uri(url));

        (await Should.ThrowAsync<ToolConnectionException>(() => hub.ListAsync(entry, Registries.For(entry)))).Code.ShouldBe(ToolConnectionException.UrlRefused);
    }

    [Fact]
    public async Task Http_is_refused_outside_development()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"));
        hub.Options.AllowHttp = false;
        var entry = Registries.Server(server.Endpoint);

        (await Should.ThrowAsync<ToolConnectionException>(() => hub.ListAsync(entry, Registries.For(entry)))).Code.ShouldBe(ToolConnectionException.UrlRefused);
        server.Authorizations.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_config_version_gets_a_new_client_and_verifies_again()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"));
        var entry = Registries.Server(server.Endpoint);

        await hub.ListAsync(entry, Registries.For(entry, version: 1));
        await hub.ListAsync(entry, Registries.For(entry, version: 2));

        hub.Pool.Count.ShouldBe(1);
        // Two connections, each verified (one listing each), and the test's two listings.
        server.Lists.ShouldBe(4);
    }

    [Fact]
    public async Task The_least_recently_used_client_goes_when_the_pool_is_full()
    {
        await using var one = await FakeMcpServer.StartAsync();
        await using var two = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"), maxPooledClients: 1);
        var first = Registries.Server(one.Endpoint);
        var second = Registries.Server(two.Endpoint) with { Id = Guid.CreateVersion7() };

        await hub.ListAsync(first, Registries.For(first));
        await hub.ListAsync(second, Registries.For(second));

        hub.Pool.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_idle_client_is_closed_after_the_idle_timeout()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"));
        var entry = Registries.Server(server.Endpoint);
        await hub.ListAsync(entry, Registries.For(entry));

        hub.Time.Advance(TimeSpan.FromMinutes(11));

        hub.Pool.Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_stale_pooled_client_is_replaced_once()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"));
        var entry = Registries.Server(server.Endpoint);
        var registry = Registries.For(entry);
        await hub.ListAsync(entry, registry);

        var attempts = 0;
        var result = await hub.Pool.UseAsync(entry, registry, (client, ct) =>
        {
            attempts++;
            return attempts == 1
                ? throw new HttpRequestException("Session not found", null, System.Net.HttpStatusCode.NotFound)
                : client.ListToolsAsync(cancellationToken: ct).AsTask();
        }, retryOnStaleClient: true, TestContext.Current.CancellationToken);

        attempts.ShouldBe(2);
        result.Count.ShouldBe(2);
        // The first connection's verification and listing, then the replacement's verification and the retried listing.
        server.Lists.ShouldBe(4);
    }

    [Fact]
    public async Task A_call_through_the_pool_reaches_the_tool()
    {
        await using var server = await FakeMcpServer.StartAsync();
        await using var hub = new HubHarness(new StaticResolver("t"));
        var entry = Registries.Server(server.Endpoint);

        var result = await hub.Pool.UseAsync(entry, Registries.For(entry),
            (client, ct) => client.CallToolAsync(FakeMcpServer.CalculateFee, new Dictionary<string, object?> { ["fee_type"] = "bygglov" }, cancellationToken: ct).AsTask(),
            retryOnStaleClient: false, TestContext.Current.CancellationToken);

        result.Content.OfType<TextContentBlock>().ShouldHaveSingleItem().Text.ShouldBe("Avgift: 9 800 kr");
        server.Calls.ShouldBe(1);
    }

    [Fact]
    public void A_tool_of_an_inactive_server_or_a_write_tool_is_not_usable()
    {
        var entry = Registries.Server(new Uri("http://127.0.0.1/mcp"));
        var disabled = new ToolDisableList();
        var now = DateTimeOffset.UtcNow;
        Registries.For(entry).IsUsable(Registries.FeeToolId, disabled, now).ShouldBeTrue();
        Registries.For(entry with { State = ToolServerStates.Disabled }).IsUsable(Registries.FeeToolId, disabled, now).ShouldBeFalse();

        var registry = Registries.For(entry);
        var write = registry.Catalog with
        {
            Tools = registry.Catalog.Tools.ToDictionary(t => t.Key, t => t.Value with { RiskLevel = ToolRiskLevels.Write }),
        };
        new ToolRegistrySnapshot(1, write).IsUsable(Registries.FeeToolId, disabled, now).ShouldBeFalse();
    }
}
