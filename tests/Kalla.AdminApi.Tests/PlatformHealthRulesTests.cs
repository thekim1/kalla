using System.Text.Json;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Health;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Platform → Health's rules (proposal health-page, <i>The design</i> 2, 3; K-1) on rows built here: <i>silent</i> at 2 minutes
/// without a heartbeat, the start's grace, a part replaced by a newer instance, the version mismatch among live instances only,
/// the worker's dependencies as parts of their own, and Home's one item for the parts that need attention.
/// </summary>
public sealed class PlatformHealthRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly DatabaseFacts Database = new("20261219130754_ServiceInstances", "17.2", 0, 0);
    private static readonly GatewayFacts Gateway = new(true, "0.14.0", Now.AddMinutes(-1), Now.AddMinutes(-1), 0);

    private static ServiceInstance Row(string role, string slot, string version, TimeSpan sinceBeat, TimeSpan? sinceStart = null, params (string Name, string Status)[] checks) => new()
    {
        InstanceId = Guid.CreateVersion7(), Role = role, Slot = slot, BuildVersion = version, StartedAt = Now - (sinceStart ?? TimeSpan.FromHours(1)),
        LastHeartbeatAt = Now - sinceBeat,
        Checks = JsonSerializer.Serialize(checks.Select(c => new { name = c.Name, status = c.Status, description = c.Status == "healthy" ? null : $"{c.Name} is {c.Status}" })),
    };

    private static PlatformHealthDto Build(params ServiceInstance[] rows) => PlatformHealth.Build(Now, rows, Database, Gateway, []);

    private static HealthPartDto Part(PlatformHealthDto health, string service, string name) =>
        health.Parts.Single(p => p.Service == service && p.Name == name);

    [Fact]
    public void An_instance_is_silent_from_two_minutes_without_a_heartbeat_and_live_one_second_before()
    {
        var health = Build(
            Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(119), null, ("config", "healthy")),
            Row(ServiceRoles.Api, "kalla-api-b", "1.0.0", TimeSpan.FromSeconds(120), null, ("config", "healthy")));

        Part(health, "kalla-api", "kalla-api").State.ShouldBe(HealthStates.Healthy);
        var silent = Part(health, "kalla-api", "kalla-api-b");
        silent.State.ShouldBe(HealthStates.Silent);
        silent.LiveInstances.ShouldBe(0);
        silent.LastSeenAt.ShouldBe(Now.AddSeconds(-120));
        silent.Instances.Single().State.ShouldBe(HealthStates.Silent);
        health.SilentAfterSeconds.ShouldBe(120);
    }

    [Fact]
    public void A_silent_part_needs_attention_until_a_newer_instance_of_its_service_runs()
    {
        var gone = Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromMinutes(5), null, ("config", "healthy"));
        Build(gone).Parts.Single(p => p.Service == "kalla-worker").Attention.ShouldBeTrue();

        // A worker that started after the gone one's last heartbeat replaced it: still shown silent, nothing on Home.
        var newer = Row(ServiceRoles.Worker, "kalla-worker", "1.0.1", TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(4), ("config", "healthy"));
        var health = Build(gone, newer);
        var old = health.Parts.Single(p => p.Id == $"kalla_worker:{gone.InstanceId}");
        old.State.ShouldBe(HealthStates.Silent);
        old.Replaced.ShouldBeTrue();
        old.Attention.ShouldBeFalse();
        old.Instances.Single().Replaced.ShouldBeTrue();
        AttentionList.HealthItems(health).ShouldBeEmpty();

        // One that was already running before the gone one started is no replacement.
        var older = Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromSeconds(10), TimeSpan.FromHours(2), ("config", "healthy"));
        var stillMissing = Build(gone, older).Parts.Single(p => p.Id == $"kalla_worker:{gone.InstanceId}");
        stillMissing.Replaced.ShouldBeFalse();
        stillMissing.Attention.ShouldBeTrue();
    }

    [Fact]
    public void A_pod_that_drained_after_its_successor_started_is_replaced()
    {
        // A rolling update starts the new pod first; the old one keeps beating while it drains, past the new one's start.
        var successor = Row(ServiceRoles.Api, "kalla-api-7c9f-new", "1.1.0", TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(6), ("config", "healthy"));
        var drained = Row(ServiceRoles.Api, "kalla-api-7c9f-old", "1.0.0", TimeSpan.FromMinutes(3), TimeSpan.FromDays(1), ("config", "healthy"));
        var health = Build(successor, drained);

        var old = Part(health, "kalla-api", "kalla-api-7c9f-old");
        old.State.ShouldBe(HealthStates.Silent);
        old.Replaced.ShouldBeTrue();
        old.Attention.ShouldBeFalse();
        AttentionList.HealthItems(health).ShouldBeEmpty();
    }

    [Fact]
    public void A_fixed_slot_that_dies_long_after_the_other_slot_started_needs_attention()
    {
        // The compose rolling overlay updates kalla-api first and kalla-api-b second, so b is always the newer. When
        // kalla-api stops days later, b is no replacement for it.
        var b = Row(ServiceRoles.Api, "kalla-api-b", "1.1.0", TimeSpan.FromSeconds(5), TimeSpan.FromDays(2), ("config", "healthy"));
        var dead = Row(ServiceRoles.Api, "kalla-api", "1.1.0", TimeSpan.FromMinutes(3), TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1), ("config", "healthy"));
        var health = Build(b, dead);

        var part = Part(health, "kalla-api", "kalla-api");
        part.State.ShouldBe(HealthStates.Silent);
        part.Replaced.ShouldBeFalse();
        part.Attention.ShouldBeTrue();
        part.Instances.Single().Replaced.ShouldBeFalse();
        AttentionList.HealthItems(health).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_restart_folds_into_its_slot_and_a_day_old_row_still_shows_until_the_purge()
    {
        var restarted = Row(ServiceRoles.Admin, "kalla-admin", "1.0.0", TimeSpan.FromHours(23), TimeSpan.FromHours(30), ("config", "healthy"));
        var current = Row(ServiceRoles.Admin, "kalla-admin", "1.0.1", TimeSpan.FromSeconds(5), TimeSpan.FromHours(22), ("config", "healthy"));
        var part = Build(restarted, current).Parts.Single(p => p.Service == "kalla-admin");

        part.State.ShouldBe(HealthStates.Healthy);
        part.LiveInstances.ShouldBe(1);
        part.Version.ShouldBe("1.0.1");
        part.VersionMismatch.ShouldBeFalse();
        part.Instances.Select(i => i.InstanceId).ShouldBe([current.InstanceId, restarted.InstanceId]);
        part.Instances[1].State.ShouldBe(HealthStates.Silent);
        part.Instances[1].Replaced.ShouldBeTrue();
    }

    [Fact]
    public void Two_live_slots_of_one_service_on_different_builds_flag_a_version_mismatch_on_both()
    {
        var health = Build(
            Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(5), null, ("config", "healthy")),
            Row(ServiceRoles.Api, "kalla-api-b", "1.1.0", TimeSpan.FromSeconds(5), null, ("config", "healthy")),
            Row(ServiceRoles.Admin, "kalla-admin", "1.1.0", TimeSpan.FromSeconds(5), null, ("config", "healthy")));

        foreach (var slot in (string[])["kalla-api", "kalla-api-b"])
        {
            var part = Part(health, "kalla-api", slot);
            part.VersionMismatch.ShouldBeTrue(slot);
            part.Versions.ShouldBe(["1.0.0", "1.1.0"]);
        }

        Part(health, "kalla-api", "kalla-api").Version.ShouldBe("1.0.0");
        Part(health, "kalla-admin", "kalla-admin").VersionMismatch.ShouldBeFalse();
    }

    [Fact]
    public void A_silent_instance_on_an_old_build_is_no_version_mismatch()
    {
        var health = Build(
            Row(ServiceRoles.Api, "kalla-api", "1.1.0", TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(3), ("config", "healthy")),
            Row(ServiceRoles.Api, "kalla-api-b", "1.0.0", TimeSpan.FromMinutes(4), null, ("config", "healthy")));

        health.Parts.Where(p => p.Service == "kalla-api").ShouldAllBe(p => !p.VersionMismatch);
        Part(health, "kalla-api", "kalla-api-b").Version.ShouldBe("1.0.0");
    }

    [Fact]
    public void A_part_takes_its_worst_check_and_an_unhealthy_check_right_after_the_start_is_degraded()
    {
        var health = Build(
            Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(5), null, ("config", "healthy"), ("shutdown", "unhealthy")),
            Row(ServiceRoles.Api, "kalla-api-b", "1.0.0", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(20), ("config", "unhealthy"), ("shutdown", "healthy")),
            Row(ServiceRoles.Admin, "kalla-admin", "1.0.0", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60), ("config", "unhealthy")));

        var unhealthy = Part(health, "kalla-api", "kalla-api");
        unhealthy.State.ShouldBe(HealthStates.Unhealthy);
        unhealthy.Attention.ShouldBeTrue();
        unhealthy.Checks.Single().ShouldBe(new HealthCheckDto("shutdown", HealthStates.Unhealthy, "shutdown is unhealthy"));

        var starting = Part(health, "kalla-api", "kalla-api-b");
        starting.State.ShouldBe(HealthStates.Degraded);
        starting.Attention.ShouldBeFalse();
        starting.Instances.Single().Starting.ShouldBeTrue();

        // The grace ends at 60 seconds.
        Part(health, "kalla-admin", "kalla-admin").State.ShouldBe(HealthStates.Unhealthy);
    }

    [Fact]
    public void A_check_status_the_page_does_not_know_and_unreadable_checks_count_as_unhealthy()
    {
        var odd = Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(5), null, ("config", "strange"));
        var broken = Row(ServiceRoles.Admin, "kalla-admin", "1.0.0", TimeSpan.FromSeconds(5));
        broken.Checks = "not json";
        var health = Build(odd, broken);

        Part(health, "kalla-api", "kalla-api").State.ShouldBe(HealthStates.Unhealthy);
        Part(health, "kalla-admin", "kalla-admin").State.ShouldBe(HealthStates.Unhealthy);
        Part(health, "kalla-admin", "kalla-admin").Checks.Single().Name.ShouldBe("checks");
    }

    [Fact]
    public void The_workers_dependencies_are_parts_of_their_own_and_do_not_make_the_worker_unhealthy()
    {
        var worker = Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromSeconds(5), null,
            ("config", "healthy"), ("parser", "degraded"), ("renderer", "healthy"), ("clamav", "unhealthy"));
        var health = Build(worker);

        health.Parts.Single(p => p.Service == "kalla-worker").State.ShouldBe(HealthStates.Healthy);
        Part(health, "parser", "parser").State.ShouldBe(HealthStates.Degraded);
        Part(health, "renderer", "renderer").State.ShouldBe(HealthStates.Healthy);
        var clamav = Part(health, "clamav", "clamav");
        clamav.State.ShouldBe(HealthStates.Unhealthy);
        clamav.Attention.ShouldBeTrue();
        clamav.Details["reporting"].ShouldBe("1");

        // A worker that has just started reports an unhealthy dependency as degraded: ClamAV loads its signatures.
        var starting = Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(20), ("clamav", "unhealthy"));
        Part(Build(starting), "clamav", "clamav").State.ShouldBe(HealthStates.Degraded);
        Part(Build(starting), "clamav", "clamav").Attention.ShouldBeFalse();

        // No live worker reports them: silent, and the worker's own row is what raises Home's item.
        worker.LastHeartbeatAt = Now.AddMinutes(-3);
        var gone = Build(worker);
        Part(gone, "parser", "parser").State.ShouldBe(HealthStates.Silent);
        Part(gone, "parser", "parser").Attention.ShouldBeFalse();
        gone.Parts.Where(p => p.Attention).Select(p => p.Service).ShouldBe(["kalla-worker"]);
    }

    [Fact]
    public void The_parts_come_in_a_fixed_order_with_the_database_and_the_gateway_last()
    {
        ToolServerFacts Server(string service) =>
            new(service, Guid.CreateVersion7(), ToolServerStates.Active, Now.AddDays(-1), new ToolServerLastCheck(true, null, Now.AddMinutes(-3), Now.AddMinutes(-3)));
        var health = PlatformHealth.Build(Now,
        [
            Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromSeconds(5), null, ("parser", "healthy")),
            Row(ServiceRoles.Admin, "kalla-admin", "1.0.0", TimeSpan.FromSeconds(5)),
            Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(5)),
        ], Database, Gateway, [Server("kalla-mcp-evenemang"), Server("kalla-mcp-kommun")]);

        health.Parts.Select(p => p.Service).ShouldBe(
            ["kalla-api", "kalla-admin", "kalla-worker", "parser", "kalla-mcp-kommun", "kalla-mcp-evenemang", "postgres", "gateway"]);
        var database = health.Parts.Single(p => p.Kind == HealthPartKinds.Database);
        database.Version.ShouldBe("20261219130754_ServiceInstances");
        database.Details["serverVersion"].ShouldBe("17.2");
        database.State.ShouldBe(HealthStates.Healthy);
        var gateway = health.Parts.Single(p => p.Kind == HealthPartKinds.Gateway);
        gateway.Version.ShouldBe("0.14.0");
        gateway.LastSeenAt.ShouldBe(Now.AddMinutes(-1));
        health.Parts.Where(p => p.Kind == HealthPartKinds.ToolServer).Select(p => (p.Name, p.State))
            .ShouldBe([("kalla-mcp-kommun", HealthStates.Healthy), ("kalla-mcp-evenemang", HealthStates.Healthy)]);
    }

    [Fact]
    public void Pending_or_unknown_migrations_make_the_database_degraded()
    {
        PlatformHealth.Build(Now, [], Database with { Pending = 1 }, Gateway, []).Parts.Single(p => p.Kind == HealthPartKinds.Database).State.ShouldBe(HealthStates.Degraded);
        PlatformHealth.Build(Now, [], Database with { Unknown = 2 }, Gateway, []).Parts.Single(p => p.Kind == HealthPartKinds.Database).Details["unknown"].ShouldBe("2");
    }

    [Theory]
    [InlineData(true, 0, true, HealthStates.Healthy)]
    [InlineData(true, 0, false, HealthStates.Degraded)]
    [InlineData(true, 2, true, HealthStates.Degraded)]
    [InlineData(true, 3, true, HealthStates.Unhealthy)]
    [InlineData(false, 0, false, HealthStates.Degraded)]
    public void The_gateway_follows_kalla_admins_context_reads_and_leaves_Homes_item_to_the_sync(bool configured, int failures, bool everRead, string state)
    {
        var gateway = new GatewayFacts(configured, null, Now, everRead ? Now.AddMinutes(-2) : null, failures);
        var part = PlatformHealth.Build(Now, [], Database, gateway, []).Parts.Single(p => p.Kind == HealthPartKinds.Gateway);
        part.State.ShouldBe(state);
        part.Attention.ShouldBeFalse();
    }

    [Theory]
    [InlineData("kalla-mcp-kommun")]
    [InlineData("kalla-mcp-evenemang")]
    public void A_tool_server_follows_its_last_poll_or_test_and_is_degraded_before_the_first(string service)
    {
        var id = Guid.CreateVersion7();
        ToolServerFacts Facts(ToolServerLastCheck? check, string state = ToolServerStates.Active) => new(service, id, state, Now.AddDays(-2), check);
        HealthPartDto Of(ToolServerFacts facts) => PlatformHealth.Build(Now, [], Database, Gateway, [facts]).Parts.Single(p => p.Kind == HealthPartKinds.ToolServer);

        var unchecked_ = Of(Facts(null));
        unchecked_.Id.ShouldBe($"tool_server:{id}");
        unchecked_.Service.ShouldBe(service);
        unchecked_.Name.ShouldBe(service);
        unchecked_.State.ShouldBe(HealthStates.Degraded);
        unchecked_.Details["checked"].ShouldBe("false");
        unchecked_.LastSeenAt.ShouldBe(Now.AddDays(-2));
        var failed = Of(Facts(new ToolServerLastCheck(false, "unreachable", Now, Now.AddMinutes(-20))));
        failed.State.ShouldBe(HealthStates.Unhealthy);
        failed.Attention.ShouldBeTrue();
        failed.Details["reason"].ShouldBe("unreachable");
        failed.LastSeenAt.ShouldBe(Now.AddMinutes(-20));
        Of(Facts(new ToolServerLastCheck(true, null, Now, Now), ToolServerStates.Disabled)).State.ShouldBe(HealthStates.Degraded);
        // A disabled server is not polled again, so an old failure does not keep it unhealthy.
        Of(Facts(new ToolServerLastCheck(false, "unreachable", Now, null), ToolServerStates.Disabled)).Attention.ShouldBeFalse();
    }

    [Fact]
    public void A_tool_server_that_is_not_registered_has_no_row()
    {
        PlatformHealth.Build(Now, [], Database, Gateway, []).Parts.ShouldNotContain(p => p.Kind == HealthPartKinds.ToolServer);
        var one = new ToolServerFacts("kalla-mcp-kommun", Guid.CreateVersion7(), ToolServerStates.Active, null, null);
        PlatformHealth.Build(Now, [], Database, Gateway, [one]).Parts.Where(p => p.Kind == HealthPartKinds.ToolServer).Select(p => p.Service).ShouldBe(["kalla-mcp-kommun"]);
    }

    [Theory]
    [InlineData("https://kalla-mcp-kommun:8443/mcp", "kalla-mcp-kommun")]
    [InlineData("https://kalla-mcp-kommun.kalla.svc.cluster.local/mcp", "kalla-mcp-kommun")]
    [InlineData("https://KALLA-MCP-KOMMUN:8443/mcp", "kalla-mcp-kommun")]
    [InlineData("https://kalla-mcp-evenemang:8443/mcp", "kalla-mcp-evenemang")]
    [InlineData("https://Kalla-Mcp-Evenemang.kalla.svc.cluster.local:8443/mcp", "kalla-mcp-evenemang")]
    [InlineData("https://kalla-mcp-kommun-other:8443/mcp", null)]
    [InlineData("https://kalla-mcp-evenemang-other:8443/mcp", null)]
    [InlineData("https://tools.example.org/mcp", null)]
    [InlineData("not a url", null)]
    public void The_platforms_own_tool_servers_are_known_by_their_host(string url, string? service) => PlatformHealth.OwnToolServer(url).ShouldBe(service);

    [Fact]
    public void Home_has_one_item_for_every_part_that_needs_attention()
    {
        var health = Build(
            Row(ServiceRoles.Worker, "kalla-worker", "1.0.0", TimeSpan.FromMinutes(3), null, ("config", "healthy")),
            Row(ServiceRoles.Api, "kalla-api-b", "1.0.0", TimeSpan.FromSeconds(3), null, ("config", "unhealthy")),
            Row(ServiceRoles.Admin, "kalla-admin", "1.0.0", TimeSpan.FromSeconds(3), null, ("config", "degraded")));

        var item = AttentionList.HealthItems(health).Single();
        item.Kind.ShouldBe(AttentionKinds.PlatformHealth);
        item.ObjectType.ShouldBe(AttentionObjects.Health);
        item.ObjectName.ShouldBe("kalla-api (kalla-api-b)");
        item.Details["parts"].ShouldBe("2");
        item.Details["state"].ShouldBe(HealthStates.Unhealthy);
        item.Details["names"].ShouldBe($"kalla-api (kalla-api-b), kalla-worker ({health.Parts.Single(p => p.Service == "kalla-worker").Instances[0].InstanceId.ToString()[^8..]})");
        item.Since.ShouldBe(Now.AddMinutes(-3));
        AttentionList.HealthItems(null).ShouldBeEmpty();
        AttentionList.HealthItems(Build(Row(ServiceRoles.Api, "kalla-api", "1.0.0", TimeSpan.FromSeconds(3), null, ("config", "healthy")))).ShouldBeEmpty();
    }
}
