using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Entities;
using static Kalla.Infrastructure.Persistence.RagDbContext;

namespace Kalla.Infrastructure.Persistence.Config;

/// <summary>
/// The skills and tools tables of P2 (data-model §2.1, §2.4; tools design §3.3, §4.4, §4.5, §9.1): skills with their
/// versions, files, tool links and share list; tool servers, tools, definitions, approvals and department grants; and the
/// two tool audit tables. Raw SQL in the migration adds the outbox triggers (data-model §5), which skip draft skill
/// versions as they skip draft assistant versions.
/// </summary>
internal static class ToolConfigModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Skill>(e =>
        {
            e.ToTable("Skills", ConfigSchema, t =>
            {
                ClassificationCheck(t, "Skills");
                t.HasCheckConstraint("CK_Skills_Slug", $"\"Slug\" ~ '{Skill.SlugPattern}'");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Slug).HasMaxLength(Skill.MaxSlug);
            e.Property(x => x.Name).HasMaxLength(Skill.MaxName);
            e.Property(x => x.Classification).HasMaxLength(20);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.DepartmentId);
            // The served pointer names a version of this skill, as an assistant's pointers do (NO ACTION; deleting a skill
            // cascades to its versions).
            e.HasOne<SkillVersion>().WithMany().HasForeignKey(x => new { x.ServedVersionId, x.Id })
                .HasPrincipalKey(v => new { v.Id, v.SkillId }).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Skills_SkillVersions_ServedVersionId");
            IngestionConfigModel.ChangeStamps(e);
        });

        modelBuilder.Entity<SkillVersion>(e =>
        {
            e.ToTable("SkillVersions", ConfigSchema, t =>
            {
                ValuesCheck(t, "SkillVersions", "State", SkillVersionStates.All);
                // A draft is not a version yet; a published or retired one has its label, content hash and publish stamps,
                // and the label is its three numbers (tools design §3.5).
                t.HasCheckConstraint("CK_SkillVersions_Published",
                    "\"State\" = 'draft' OR (\"Version\" IS NOT NULL AND \"ContentHash\" IS NOT NULL AND \"PublishedAt\" IS NOT NULL AND \"PublishedBy\" IS NOT NULL)");
                t.HasCheckConstraint("CK_SkillVersions_Label",
                    "(\"Version\" IS NULL AND \"VersionMajor\" IS NULL AND \"VersionMinor\" IS NULL AND \"VersionPatch\" IS NULL) OR " +
                    "(\"VersionMajor\" >= 0 AND \"VersionMinor\" >= 0 AND \"VersionPatch\" >= 0 AND " +
                    "\"Version\" = \"VersionMajor\" || '.' || \"VersionMinor\" || '.' || \"VersionPatch\")");
                t.HasCheckConstraint("CK_SkillVersions_ContentHash", "\"ContentHash\" IS NULL OR octet_length(\"ContentHash\") = 32");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.VersionLabel).HasColumnName("Version").HasMaxLength(SkillVersion.MaxVersion);
            // The label takes the column name Version, so the row version names its column itself.
            e.Property(x => x.Version).HasColumnName("xmin");
            e.Property(x => x.Description).HasMaxLength(SkillVersion.MaxDescription);
            e.Property(x => x.License).HasMaxLength(SkillVersion.MaxLicense);
            e.Property(x => x.Metadata).HasColumnType("jsonb");
            e.Property(x => x.Manifest).HasColumnType("jsonb");
            e.Property(x => x.TestQuestions).HasColumnType("jsonb");
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.PublishedBy).HasMaxLength(200);
            e.HasIndex(x => new { x.SkillId, x.VersionLabel }).IsUnique();
            // One open draft per skill (tools design §3.5).
            e.HasIndex(x => x.SkillId, "IX_SkillVersions_Draft").IsUnique().HasFilter("\"State\" = 'draft'");
            e.HasOne<Skill>().WithMany().HasForeignKey(x => x.SkillId).OnDelete(DeleteBehavior.Cascade);
            // Its own stamps and xmin: a draft save never touches the skill.
            IngestionConfigModel.ChangeStamps(e);
        });

        modelBuilder.Entity<SkillVersionFile>(e =>
        {
            e.ToTable("SkillVersionFiles", ConfigSchema, t =>
            {
                t.HasCheckConstraint("CK_SkillVersionFiles_Bytes", "\"Bytes\" >= 0");
                t.HasCheckConstraint("CK_SkillVersionFiles_Sha256", "octet_length(\"Sha256\") = 32");
            });
            e.HasKey(x => new { x.SkillVersionId, x.Path });
            e.Property(x => x.Path).HasMaxLength(SkillVersionFile.MaxPath);
            e.Property(x => x.MediaType).HasMaxLength(SkillVersionFile.MaxMediaType);
            e.HasOne<SkillVersion>().WithMany().HasForeignKey(x => x.SkillVersionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SkillVersionLink>(e =>
        {
            e.ToTable("SkillVersionLinks", ConfigSchema);
            e.HasKey(x => new { x.SkillVersionId, x.ToolId });
            e.HasIndex(x => x.ToolId);
            e.HasOne<SkillVersion>().WithMany().HasForeignKey(x => x.SkillVersionId).OnDelete(DeleteBehavior.Cascade);
            // A tool is never deleted while a version links it; a removed tool keeps its row (State removed).
            e.HasOne<Tool>().WithMany().HasForeignKey(x => x.ToolId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SkillShare>(e =>
        {
            e.ToTable("SkillShares", ConfigSchema);
            e.HasKey(x => new { x.SkillId, x.DepartmentId });
            e.Property(x => x.SharedBy).HasMaxLength(200);
            e.HasOne<Skill>().WithMany().HasForeignKey(x => x.SkillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ToolServer>(e =>
        {
            var residencies = Enum.GetValues<Residency>().Select(ResidencyCeiling.ToHeader);
            e.ToTable("ToolServers", ConfigSchema, t =>
            {
                ValuesCheck(t, "ToolServers", "Hosting", ToolServerHostings.All);
                ValuesCheck(t, "ToolServers", "AuthMode", ToolServerAuthModes.All);
                ValuesCheck(t, "ToolServers", "Clearance", Classification.All);
                ValuesCheck(t, "ToolServers", "ResultClassification", Classification.All);
                ValuesCheck(t, "ToolServers", "Residency", residencies);
                ValuesCheck(t, "ToolServers", "State", ToolServerStates.All);
                // Data-model §2.1: conversation data of a level goes only where the level may run (identity design §4.7).
                t.HasCheckConstraint("CK_ToolServers_Clearance",
                    "(\"Clearance\" <> 'sensitive' OR \"Residency\" = 'OnPrem') AND " +
                    "(\"Clearance\" <> 'internal' OR \"Residency\" IN ('OnPrem', 'Eu')) AND " +
                    "(\"Residency\" <> 'External' OR \"Clearance\" = 'public')");
                t.HasCheckConstraint("CK_ToolServers_Slug", $"\"Slug\" ~ '{ToolServer.SlugPattern}'");
                t.HasCheckConstraint("CK_ToolServers_Limits",
                    $"\"TimeoutMs\" BETWEEN 1 AND {ToolServer.MaxTimeoutMs} AND \"MaxResponseBytes\" > 0 AND \"MaxConcurrentCalls\" > 0");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(ToolServer.MaxName);
            e.Property(x => x.Slug).HasMaxLength(ToolServer.MaxSlug);
            e.Property(x => x.Url).HasMaxLength(ToolServer.MaxUrl);
            e.Property(x => x.Hosting).HasMaxLength(20);
            e.Property(x => x.AuthMode).HasMaxLength(30);
            e.Property(x => x.AuthSettings).HasColumnType("jsonb");
            e.Property(x => x.Clearance).HasMaxLength(20);
            e.Property(x => x.ResultClassification).HasMaxLength(20);
            e.Property(x => x.Residency).HasMaxLength(10);
            // NOT NULL DEFAULT true (data-model §2.1); the sentinel lets EF send false and leave true to the default.
            e.Property(x => x.ContainsThirdPartyText).HasDefaultValue(true).HasSentinel(true);
            e.Property(x => x.TimeoutMs).HasDefaultValue(ToolServer.DefaultTimeoutMs);
            e.Property(x => x.MaxResponseBytes).HasDefaultValue(ToolServer.DefaultMaxResponseBytes);
            e.Property(x => x.MaxConcurrentCalls).HasDefaultValue(ToolServer.DefaultMaxConcurrentCalls);
            e.Property(x => x.SystemOwnerSubjects).HasColumnType("text[]");
            e.Property(x => x.ProtocolVersion).HasMaxLength(20);
            e.Property(x => x.ServerInfo).HasColumnType("jsonb");
            e.Property(x => x.State).HasMaxLength(20);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.Slug).IsUnique();
            IngestionConfigModel.ChangeStamps(e);
        });

        modelBuilder.Entity<Tool>(e =>
        {
            e.ToTable("Tools", ConfigSchema, t =>
            {
                ValuesCheck(t, "Tools", "RiskLevel", ToolRiskLevels.All);
                ValuesCheck(t, "Tools", "State", ToolStates.All);
                t.HasCheckConstraint("CK_Tools_RateLimits", "\"CallsPerMinute\" > 0 AND \"CallsPerMinutePerUser\" > 0");
                // An active tool is called at its pinned definition (tools design §4.4).
                t.HasCheckConstraint("CK_Tools_Pinned", "\"State\" <> 'active' OR \"PinnedDefinitionId\" IS NOT NULL");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Tool.MaxName);
            e.Property(x => x.Title).HasMaxLength(Tool.MaxTitle);
            e.Property(x => x.RiskLevel).HasMaxLength(10);
            e.Property(x => x.CallsPerMinute).HasDefaultValue(Tool.DefaultCallsPerMinute);
            e.Property(x => x.CallsPerMinutePerUser).HasDefaultValue(Tool.DefaultCallsPerMinutePerUser);
            e.Property(x => x.State).HasMaxLength(20);
            e.HasIndex(x => new { x.ToolServerId, x.Name }).IsUnique();
            // Tools are removed by state, not deleted; a server with tools cannot be deleted.
            e.HasOne<ToolServer>().WithMany().HasForeignKey(x => x.ToolServerId).OnDelete(DeleteBehavior.Restrict);
            // The pin names a definition of this tool.
            e.HasOne<ToolDefinition>().WithMany().HasForeignKey(x => new { x.PinnedDefinitionId, x.Id })
                .HasPrincipalKey(d => new { d.Id, d.ToolId }).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_Tools_ToolDefinitions_PinnedDefinitionId");
        });

        modelBuilder.Entity<ToolDefinition>(e =>
        {
            e.ToTable("ToolDefinitions", ConfigSchema, t =>
                t.HasCheckConstraint("CK_ToolDefinitions_DefinitionHash", "octet_length(\"DefinitionHash\") = 32"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(Tool.MaxTitle);
            e.Property(x => x.InputSchema).HasColumnType("jsonb");
            e.Property(x => x.OutputSchema).HasColumnType("jsonb");
            e.Property(x => x.Annotations).HasColumnType("jsonb");
            e.Property(x => x.PreRegisteredBy).HasMaxLength(200);
            e.HasIndex(x => new { x.ToolId, x.DefinitionHash }).IsUnique();
            e.HasOne<Tool>().WithMany().HasForeignKey(x => x.ToolId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ToolApproval>(e =>
        {
            e.ToTable("ToolApprovals", ConfigSchema, t => ValuesCheck(t, "ToolApprovals", "ApproverKind", ToolApproverKinds.All));
            e.HasKey(x => new { x.ToolDefinitionId, x.ApproverKind });
            e.Property(x => x.ApproverKind).HasMaxLength(20);
            e.Property(x => x.Approver).HasMaxLength(200);
            e.Property(x => x.Comment).HasMaxLength(ToolApproval.MaxComment);
            e.HasOne<ToolDefinition>().WithMany().HasForeignKey(x => x.ToolDefinitionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ToolDepartmentGrant>(e =>
        {
            e.ToTable("ToolDepartmentGrants", ConfigSchema);
            e.HasKey(x => new { x.ToolId, x.DepartmentId });
            e.Property(x => x.GrantedBy).HasMaxLength(200);
            e.HasOne<Tool>().WithMany().HasForeignKey(x => x.ToolId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        // --- audit (append-only; no FK, so retention and config deletes never block each other) -------------
        modelBuilder.Entity<ToolCallEvent>(e =>
        {
            e.ToTable("ToolCallEvents", AuditSchema, t =>
            {
                ClassificationCheck(t, "ToolCallEvents");
                ValuesCheck(t, "ToolCallEvents", "Outcome", ToolCallOutcomes.All);
                t.HasCheckConstraint("CK_ToolCallEvents_ResultLevel",
                    $"\"ResultLevel\" IS NULL OR \"ResultLevel\" IN ({SqlList(Classification.All)})");
            });
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.SubjectId).HasMaxLength(200);
            e.Property(x => x.Classification).HasMaxLength(20);
            e.Property(x => x.ResultLevel).HasMaxLength(20);
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.Property(x => x.ErrorCode).HasMaxLength(50);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => new { x.ToolId, x.Timestamp });
        });

        modelBuilder.Entity<ToolDefinitionObservation>(e =>
        {
            e.ToTable("ToolDefinitionObservations", AuditSchema, t => ValuesCheck(t, "ToolDefinitionObservations", "Kind", ToolObservationKinds.All));
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.ToolName).HasMaxLength(Tool.MaxName);
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Definition).HasColumnType("jsonb");
            e.Property(x => x.ObservedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.ToolId, x.ObservedAt });
            // The audit retention step deletes by age, oldest first (data-model §8).
            e.HasIndex(x => x.ObservedAt);
        });
    }
}
