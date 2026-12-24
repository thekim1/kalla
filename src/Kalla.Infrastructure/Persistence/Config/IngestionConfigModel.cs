using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Kalla.Domain;
using Kalla.Domain.Entities;
using static Kalla.Infrastructure.Persistence.RagDbContext;

namespace Kalla.Infrastructure.Persistence.Config;

/// <summary>
/// The <c>config</c> tables of P1 ingestion (data-model §2.1): settings, data protection, embedding profiles,
/// collections, sources and pipelines. Every editable aggregate root carries <c>UpdatedAt</c>/<c>UpdatedBy</c> and maps
/// <c>xmin</c> as its concurrency token (admin design §4.3); the config outbox triggers are raw SQL in the migration.
/// </summary>
internal static class IngestionConfigModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlatformSettings>(e =>
        {
            e.ToTable("Settings", ConfigSchema, t =>
            {
                t.HasCheckConstraint("CK_Settings_Singleton", $"\"Id\" = {PlatformSettings.SingletonId}");
                t.HasCheckConstraint("CK_Settings_DeletionGuardPercent", "\"DeletionGuardPercent\" BETWEEN 1 AND 100");
                t.HasCheckConstraint("CK_Settings_DeletionGuardCounts", "\"DeletionGuardMinCount\" >= 1 AND \"DeletionGuardMaxCount\" >= \"DeletionGuardMinCount\"");
                // As the gateway's CK_GatewaySettings_AuditRetention: at least 90 days, or null for ever (data-model §8).
                t.HasCheckConstraint("CK_Settings_AuditRetention", "\"AuditRetentionDays\" IS NULL OR \"AuditRetentionDays\" BETWEEN 90 AND 3650");
                t.HasCheckConstraint("CK_Settings_BlobPurgeDelay", "\"BlobPurgeDelayDays\" BETWEEN 1 AND 3650");
                t.HasCheckConstraint("CK_Settings_QuarantineRetention", "\"QuarantineRetentionDays\" BETWEEN 1 AND 3650");
                t.HasCheckConstraint("CK_Settings_DegradedFailureRatio", "\"DegradedFailureRatio\" BETWEEN 0 AND 1");
                t.HasCheckConstraint("CK_Settings_ScheduleJitter", "\"ScheduleJitterMinutes\" BETWEEN 0 AND 1440");
                t.HasCheckConstraint("CK_Settings_PreviewMaxUsd", "\"PreviewMaxUsd\" >= 0");
                t.HasCheckConstraint("CK_Settings_NerMinScore", "\"NerMinScore\" BETWEEN 0 AND 1");
                t.HasCheckConstraint("CK_Settings_EvaluationMaxQuestions", "\"EvaluationMaxQuestions\" BETWEEN 1 AND 10000");
                t.HasCheckConstraint("CK_Settings_EvaluationAnswerQuestions", "\"EvaluationAnswerQuestions\" BETWEEN 0 AND 100");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TrustedProxies).HasColumnType("text[]");
            e.Property(x => x.RetentionLastRunError).HasMaxLength(500);
            e.Property(x => x.DegradedFailureRatio).HasPrecision(5, 4);
            e.Property(x => x.PreviewMaxUsd).HasPrecision(10, 4);
            e.Property(x => x.DefaultSchedules).HasColumnType("jsonb");
            e.Property(x => x.Crawl).HasColumnType("jsonb");
            e.Property(x => x.PiiFlagRules).HasColumnType("jsonb");
            e.Property(x => x.IdentityRoleGroups).HasColumnType("jsonb");
            e.Property(x => x.IdentityOidc).HasColumnType("jsonb");
            e.Property(x => x.IdentityOidcEncryptedClientSecret).HasMaxLength(2000);
            e.Property(x => x.OpenWebUiOidc).HasColumnType("jsonb");
            e.Property(x => x.OpenWebUiOidcEncryptedClientSecret).HasMaxLength(2000);
            e.Property(x => x.SetupNonce).HasMaxLength(64);
            e.Property(x => x.SetupReopenConsumed).HasMaxLength(200);
            e.Property(x => x.PiiOwnDomains).HasColumnType("text[]");
            e.Property(x => x.NerMinScore).HasPrecision(3, 2);
            e.Property(x => x.EvaluationModel).HasMaxLength(200);
            e.Property(x => x.EvaluationJudgeModel).HasMaxLength(200);
            e.Property(x => x.Retrieval).HasColumnType("jsonb");
            e.Property(x => x.Chat).HasColumnType("jsonb");
            e.Property(x => x.AdminAssistant).HasColumnType("jsonb");
            ChangeStamps(e);
        });

        modelBuilder.Entity<DataProtectionPolicy>(e =>
        {
            e.ToTable("DataProtectionPolicies", ConfigSchema, t =>
            {
                ClassificationCheck(t, "DataProtectionPolicies");
                // data-model §2.1: internal and sensitive require encryption; default ≤ max ≤ 90 days.
                t.HasCheckConstraint("CK_DataProtectionPolicies_Encryption", "\"Classification\" = 'public' OR \"EncryptionRequired\"");
                t.HasCheckConstraint("CK_DataProtectionPolicies_Retention",
                    "\"RetentionDefaultDays\" BETWEEN 1 AND \"RetentionMaxDays\" AND \"RetentionMaxDays\" <= 90");
                // Only history mode none until A1 allows stored chat content (weakness review §4, data-model §15).
                t.HasCheckConstraint("CK_DataProtectionPolicies_HistoryModes",
                    $"\"AllowedHistoryModes\" <@ ARRAY[{SqlList(HistoryModes.All)}]::varchar(20)[] AND \"DefaultHistoryMode\" = ANY (\"AllowedHistoryModes\")");
            });
            e.HasKey(x => x.Classification);
            e.Property(x => x.Classification).HasMaxLength(20);
            e.Property(x => x.AllowedHistoryModes).HasColumnType("varchar(20)[]");
            e.Property(x => x.DefaultHistoryMode).HasMaxLength(20);
            e.Property(x => x.BlobMasterKeyName).HasMaxLength(100);
            ChangeStamps(e);
        });

        modelBuilder.Entity<EmbeddingProfile>(e =>
        {
            e.ToTable("EmbeddingProfiles", ConfigSchema, t =>
            {
                // halfvec HNSW indexes take up to 4,000 dimensions (data-model §3.2).
                t.HasCheckConstraint("CK_EmbeddingProfiles_Dimensions", "\"Dimensions\" BETWEEN 1 AND 4000");
                t.HasCheckConstraint("CK_EmbeddingProfiles_MaxInputTokens", "\"MaxInputTokens\" > 0");
                t.HasCheckConstraint("CK_EmbeddingProfiles_Distance", "\"Distance\" IN ('cosine')");
                ValuesCheck(t, "EmbeddingProfiles", "State", EmbeddingProfileStates.All);
                ValuesCheck(t, "EmbeddingProfiles", "MaxResidency", Enum.GetValues<Residency>().Select(ResidencyCeiling.ToHeader));
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.GatewayModel).HasMaxLength(200);
            e.Property(x => x.Distance).HasMaxLength(20);
            e.Property(x => x.RequestDimensions).HasDefaultValue(false);
            e.Property(x => x.State).HasMaxLength(20);
            // The header values OnPrem, Eu, External (P1 README §8 O1).
            e.Property(x => x.MaxResidency).HasMaxLength(10).HasConversion<string>();
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.IsDefault).IsUnique().HasFilter("\"IsDefault\"");
            ChangeStamps(e);
        });

        modelBuilder.Entity<Collection>(e =>
        {
            e.ToTable("Collections", ConfigSchema, t =>
            {
                ClassificationCheck(t, "Collections");
                ValuesCheck(t, "Collections", "SharedWith", CollectionSharingLevels.All);
                ValuesCheck(t, "Collections", "Kind", CollectionKinds.All);
                // Only the handbook's row is platform-owned, and it always is (admin design §19.1; data-model §2.1).
                t.HasCheckConstraint("CK_Collections_Department",
                    $"(\"Kind\" = '{CollectionKinds.Handbook}' AND \"DepartmentId\" IS NULL) OR (\"Kind\" <> '{CollectionKinds.Handbook}' AND \"DepartmentId\" IS NOT NULL)");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Slug).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Classification).HasMaxLength(20);
            e.Property(x => x.RetrievalSettings).HasColumnType("jsonb");
            e.Property(x => x.SharedWith).HasMaxLength(20).HasDefaultValue(CollectionSharingLevels.Department);
            e.Property(x => x.Kind).HasMaxLength(20).HasDefaultValue(CollectionKinds.Standard);
            e.Property(x => x.ContactName).HasMaxLength(200);
            e.Property(x => x.ContactEmail).HasMaxLength(254);
            e.Property(x => x.McpAllowedBy).HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique().HasFilter("\"DeletedAt\" IS NULL"); // a deleted one's name is free at once (Decisions "Deleting knowledge bases, sources and assistants")
            e.HasIndex(x => x.DepartmentId);
            e.HasIndex(x => x.Kind).IsUnique().HasDatabaseName("IX_Collections_Handbook").HasFilter($"\"Kind\" = '{CollectionKinds.Handbook}'"); // at most one handbook
            e.HasOne<EmbeddingProfile>().WithMany().HasForeignKey(x => x.EmbeddingProfileId).OnDelete(DeleteBehavior.Restrict);
            ChangeStamps(e);
        });

        modelBuilder.Entity<CollectionShare>(e =>
        {
            e.ToTable("CollectionShares", ConfigSchema);
            e.HasKey(x => new { x.CollectionId, x.DepartmentId });
            e.Property(x => x.SharedBy).HasMaxLength(200);
            e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        // P2 (data-model §2.1, knowledge design §4.2): which token callers may search a collection over HTTP or MCP, shaped
        // as AssistantAudiences; the unique index on (collection, kind, subject or group value) is in the migration.
        modelBuilder.Entity<CollectionAudience>(e =>
        {
            e.ToTable("CollectionAudiences", ConfigSchema, t =>
            {
                ValuesCheck(t, "CollectionAudiences", "Kind", CollectionAudienceKinds.All);
                t.HasCheckConstraint("CK_CollectionAudiences_Subject",
                    "(\"SubjectId\" IS NULL) <> (\"GroupValue\" IS NULL) AND (\"Kind\" = 'group') = (\"GroupValue\" IS NOT NULL)");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.GroupValue).HasMaxLength(256);
            e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Source>(e =>
        {
            e.ToTable("Sources", ConfigSchema, t =>
            {
                ClassificationCheck(t, "Sources");
                ValuesCheck(t, "Sources", "Type", SourceTypes.All);
                ValuesCheck(t, "Sources", "State", SourceStates.All);
                // A closed source is a website with a stated audience and its confirmations, and never public; that the mark stays and
                // what it does to the collection's level are the migration's triggers.
                const string answers = "\"Readers\", \"ClosedAt\", \"ClosedBy\", \"OwnerAgreedBy\", \"OwnerAgreedOn\"";
                t.HasCheckConstraint("CK_Sources_Closed",
                    $"(NOT \"Closed\" AND num_nonnulls({answers}) = 0) OR (\"Closed\" AND num_nulls({answers}) = 0 " +
                    $"AND \"Classification\" <> '{Classification.Public}' AND \"Type\" IN ('{SourceTypes.Crawl}', '{SourceTypes.UrlList}'))");
                t.HasCheckConstraint("CK_Sources_Readers", $"\"Readers\" IN ({string.Join(", ", SourceReaders.Accepted.Select(r => $"'{r}'"))})");
                // An approval is whole or absent, of a closed source, and no longer than its term (12 months, a leap day and a change of the
                // clocks included); the hosts it covers are reserved.
                const string approval = "\"ApprovedAt\", \"ApprovedBy\", \"ApprovedUntil\", \"ApprovedMethod\", \"ApprovedReaders\"";
                t.HasCheckConstraint("CK_Sources_Approval",
                    $"(num_nonnulls({approval}, \"ApprovalEndedAt\", \"ApprovalEndedBy\") = 0 AND cardinality(\"ApprovedHosts\") = 0) OR (\"Closed\" AND num_nulls({approval}) = 0 " +
                    "AND \"ApprovedUntil\" - \"ApprovedAt\" <= interval '367 days' AND num_nulls(\"ApprovalEndedAt\", \"ApprovalEndedBy\") <> 1 " +
                    "AND (\"ApprovalEndedAt\" IS NULL OR \"ApprovedUntil\" <= \"ApprovalEndedAt\"))");
                // Taken out of the answers by a named admin, and never while an approval holds.
                t.HasCheckConstraint("CK_Sources_Withheld",
                    "num_nulls(\"WithheldAt\", \"WithheldBy\") <> 1 AND (\"WithheldAt\" IS NULL OR (\"Closed\" AND (\"ApprovedUntil\" IS NULL OR \"ApprovedUntil\" <= \"WithheldAt\")))");
                t.HasCheckConstraint("CK_Sources_ReservedHosts", "\"ApprovedHosts\" <@ \"ReservedHosts\" AND (\"Closed\" OR cardinality(\"ReservedHosts\") = 0)");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Classification).HasMaxLength(20);
            e.Property(x => x.Settings).HasColumnType("jsonb");
            e.Property(x => x.DemoteRules).HasColumnType("jsonb").HasComputedColumnSql("\"Settings\" -> 'demote'", stored: true);
            e.Property(x => x.Schedule).HasMaxLength(100);
            // NOT NULL DEFAULT true (data-model §2.1); the sentinel lets EF send false and leave true to the default.
            e.Property(x => x.ContainsThirdPartyText).HasDefaultValue(true).HasSentinel(true);
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.Closed).HasDefaultValue(false);
            e.Property(x => x.Readers).HasMaxLength(20);
            e.Property(x => x.ClosedBy).HasMaxLength(200);
            e.Property(x => x.OwnerAgreedBy).HasMaxLength(200);
            e.Property(x => x.ApprovedBy).HasMaxLength(200);
            e.Property(x => x.ApprovedMethod).HasMaxLength(20);
            e.Property(x => x.ApprovedReaders).HasMaxLength(20);
            e.Property(x => x.ApprovalEndedBy).HasMaxLength(200);
            e.Property(x => x.WithheldBy).HasMaxLength(200);
            e.Property(x => x.ApprovedHosts).HasDefaultValueSql("'{}'");
            e.Property(x => x.ReservedHosts).HasDefaultValueSql("'{}'");
            // Immutable: chunks copy the collection id (data-model §2.2).
            e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pipeline>().WithMany().HasForeignKey(x => x.PipelineId).OnDelete(DeleteBehavior.Restrict);
            // The scheduler's first schedule of a never-run source (engine design §6; #110).
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            ChangeStamps(e);
        });

        modelBuilder.Entity<Pipeline>(e =>
        {
            e.ToTable("Pipelines", ConfigSchema);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TemplateId).HasMaxLength(50);
            // Platform defaults have no department: their names are unique too.
            e.HasIndex(x => new { x.DepartmentId, x.Name }).IsUnique().AreNullsDistinct(false);
            e.HasOne<PipelineVersion>().WithMany().HasForeignKey(x => x.PublishedVersionId).OnDelete(DeleteBehavior.Restrict);
            ChangeStamps(e);
        });

        modelBuilder.Entity<PipelineVersion>(e =>
        {
            e.ToTable("PipelineVersions", ConfigSchema, t => ValuesCheck(t, "PipelineVersions", "State", PipelineVersionStates.All));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.Definition).HasColumnType("jsonb");
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasIndex(x => new { x.PipelineId, x.Number }).IsUnique();
            e.HasOne<Pipeline>().WithMany().HasForeignKey(x => x.PipelineId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary><c>UpdatedAt</c>, <c>UpdatedBy</c> (the admin's audit actor) and <c>xmin</c> as the row version (data-model §2.1).</summary>
    internal static void ChangeStamps<T>(EntityTypeBuilder<T> e) where T : class
    {
        e.Property<string?>("UpdatedBy").HasMaxLength(200);
        e.Property<uint>("Version").IsRowVersion();
    }
}
