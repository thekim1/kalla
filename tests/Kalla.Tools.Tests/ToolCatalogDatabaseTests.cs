using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Tools.Audit;
using Kalla.Tools.Verification;

namespace Kalla.Tools.Tests;

/// <summary>
/// The tool catalog read from the config tables with the api role's grants (tools design §4.1; data-model §1.2), and an
/// observation row written with them (§4.4).
/// </summary>
public sealed class ToolCatalogDatabaseTests(ToolCatalogDatabaseTests.Fixture database) : IClassFixture<ToolCatalogDatabaseTests.Fixture>
{
    private readonly RagDatabase _database = database;

    [Fact]
    public async Task The_api_reads_servers_tools_and_the_pinned_and_pre_registered_definitions()
    {
        var (server, tool, pinned, preRegistered, old) = await SeedAsync();
        await using var data = NpgsqlDataSource.Create(_database.Connection(RagDatabase.Api));
        using var source = new DatabaseToolRegistrySource(data, NullLogger<DatabaseToolRegistrySource>.Instance);

        var registry = await source.GetAsync(TestContext.Current.CancellationToken);

        var entry = registry.Server(server).ShouldNotBeNull();
        entry.Url.ShouldBe("https://mcp-kommun:8443/mcp");
        entry.AuthScope.ShouldBe("kalla-mcp-kommun");
        entry.State.ShouldBe(ToolServerStates.Active);
        entry.InstructionsHash.ShouldBe(new byte[] { 1, 2, 3 });
        var listed = registry.ToolsOf(server).ShouldHaveSingleItem();
        listed.Id.ShouldBe(tool);
        listed.PinnedDefinitionId.ShouldBe(pinned);
        var definition = registry.Pinned(listed).ShouldNotBeNull();
        definition.Hash.ShouldBe(Enumerable.Repeat((byte)7, 32).ToArray());
        definition.IsApproved.ShouldBeTrue();
        definition.Annotations.ReadOnlyHint.ShouldBe(true);
        registry.PreRegisteredHashes(listed).ShouldHaveSingleItem().ShouldBe(Enumerable.Repeat((byte)8, 32).ToArray());
        registry.Catalog.Definitions.ShouldContainKey(pinned);
        registry.Catalog.Definitions.ShouldContainKey(preRegistered);
        registry.Catalog.Definitions.ContainsKey(old).ShouldBeFalse();
        registry.IsUsable(tool, new ToolDisableList(), DateTimeOffset.UtcNow).ShouldBeTrue();
        listed.CallsPerMinute.ShouldBe(120);
        listed.CallsPerMinutePerUser.ShouldBe(7);

        // The same version again is the same registry (no reload).
        (await source.GetAsync(TestContext.Current.CancellationToken)).ShouldBeSameAs(registry);
    }

    [Fact]
    public async Task The_api_writes_an_observation_row()
    {
        var (server, tool, _, _, _) = await SeedAsync();
        await using var data = NpgsqlDataSource.Create(_database.Connection(RagDatabase.Api));

        await new NpgsqlToolObservationWriter(data).WriteAsync(new ToolObservation(server, tool, new string('n', 200), ToolObservationKinds.Changed,
            [9, 9], """{"name":"calculate_fee"}""", DateTimeOffset.UtcNow), TestContext.Current.CancellationToken);

        await using var db = TestPostgres.Context(_database.Connection(RagDatabase.Admin));
        var row = await db.ToolDefinitionObservations.SingleAsync(o => o.ToolServerId == server, TestContext.Current.CancellationToken);
        row.ToolId.ShouldBe(tool);
        row.ToolName!.Length.ShouldBe(Tool.MaxName);
        row.Kind.ShouldBe(ToolObservationKinds.Changed);
        row.Definition.ShouldNotBeNull().ShouldContain("calculate_fee");
    }

    [Fact]
    public async Task The_api_writes_audit_rows_by_copy_and_the_admin_reads_them()
    {
        var (server, tool, pinned, _, _) = await SeedAsync();
        await using var data = NpgsqlDataSource.Create(_database.Connection(RagDatabase.Api));
        var run = Guid.CreateVersion7();
        ToolCallEvent Row(string outcome, int? resultBytes, string? errorCode) => new()
        {
            Timestamp = DateTimeOffset.UtcNow, AssistantId = Guid.CreateVersion7(), ToolServerId = server, ToolId = tool, DefinitionId = pinned,
            SkillVersionId = outcome == ToolCallOutcomes.Ok ? Guid.CreateVersion7() : null, SubjectId = "subject", ClientId = Guid.CreateVersion7(),
            ConversationId = null, RunId = run, CallIndex = 2, Classification = Classification.Internal, ResultLevel = Classification.Public, DurationMs = 12,
            Outcome = outcome, ErrorCode = errorCode, Truncated = outcome == ToolCallOutcomes.Ok, ArgumentsBytes = 20, ResultBytes = resultBytes,
            ArgumentsHmac = [1, 2, 3],
        };

        await new NpgsqlToolCallAuditStore(data).WriteAsync([Row(ToolCallOutcomes.Ok, 300, null), Row(ToolCallOutcomes.Denied, null, "tool_drifted")],
            TestContext.Current.CancellationToken);

        await using var db = TestPostgres.Context(_database.Connection(RagDatabase.Admin));
        var rows = await db.ToolCallEvents.Where(e => e.RunId == run).OrderBy(e => e.Id).ToListAsync(TestContext.Current.CancellationToken);
        rows.Count.ShouldBe(2);
        rows[0].Outcome.ShouldBe(ToolCallOutcomes.Ok);
        rows[0].ResultBytes.ShouldBe(300);
        rows[0].Truncated.ShouldBeTrue();
        rows[0].SkillVersionId.ShouldNotBeNull();
        rows[0].ArgumentsHmac.ShouldBe(new byte[] { 1, 2, 3 });
        rows[1].Outcome.ShouldBe(ToolCallOutcomes.Denied);
        rows[1].ErrorCode.ShouldBe("tool_drifted");
        rows[1].ResultBytes.ShouldBeNull();
        rows[1].ConversationId.ShouldBeNull();
        rows[1].CallIndex.ShouldBe((short)2);
    }

    private async Task<(Guid Server, Guid Tool, Guid Pinned, Guid PreRegistered, Guid Old)> SeedAsync()
    {
        await using var db = TestPostgres.Context(_database.Connection(RagDatabase.Admin));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Bygg", CostCenterCode = Guid.NewGuid().ToString("N")[..8], IsActive = true, SyncedAt = DateTimeOffset.UtcNow };
        db.Departments.Add(department);
        var server = new ToolServer
        {
            Name = "Verktyg " + Guid.NewGuid().ToString("N")[..8], Slug = "k" + Guid.NewGuid().ToString("N")[..8], Url = "https://mcp-kommun:8443/mcp", Clearance = Classification.Internal,
            ResultClassification = Classification.Internal, Residency = "OnPrem", OwnerDepartmentId = department.Id, State = ToolServerStates.Active,
            AuthSettings = """{"scope":"kalla-mcp-kommun"}""", InstructionsHash = [1, 2, 3],
        };
        db.ToolServers.Add(server);
        var tool = new Tool
        {
            ToolServerId = server.Id, Name = "calculate_fee", State = ToolStates.PendingApproval, IsAllowed = true, AllDepartments = true, CallsPerMinute = 120,
            CallsPerMinutePerUser = 7,
        };
        db.Tools.Add(tool);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        ToolDefinition Definition(byte fill, bool preRegistered) => new()
        {
            ToolId = tool.Id, DefinitionHash = Enumerable.Repeat(fill, 32).ToArray(), Description = "Beräknar avgiften.",
            InputSchema = """{"type":"object"}""", Annotations = """{"readOnlyHint":true,"destructiveHint":false}""", PreRegistered = preRegistered,
            CapturedAt = DateTimeOffset.UtcNow,
        };
        var pinned = Definition(7, false);
        var preRegistered = Definition(8, true);
        var old = Definition(6, false);
        db.ToolDefinitions.AddRange(pinned, preRegistered, old);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ToolApprovals.AddRange(
            new ToolApproval { ToolDefinitionId = pinned.Id, ApproverKind = ToolApproverKinds.PlatformAdmin, Approver = "admin", ApprovedAt = DateTimeOffset.UtcNow },
            new ToolApproval { ToolDefinitionId = pinned.Id, ApproverKind = ToolApproverKinds.SystemOwner, Approver = "owner", ApprovedAt = DateTimeOffset.UtcNow },
            new ToolApproval { ToolDefinitionId = preRegistered.Id, ApproverKind = ToolApproverKinds.PlatformAdmin, Approver = "admin", ApprovedAt = DateTimeOffset.UtcNow });
        tool.PinnedDefinitionId = pinned.Id;
        tool.State = ToolStates.Active;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (server.Id, tool.Id, pinned.Id, preRegistered.Id, old.Id);
    }

    public sealed class Fixture : RagDatabase, IAsyncLifetime;
}
