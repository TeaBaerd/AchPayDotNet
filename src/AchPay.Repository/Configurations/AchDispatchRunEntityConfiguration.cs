using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchDispatchRunEntityConfiguration : AuditableEntityTypeConfiguration<AchDispatchRunEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchDispatchRun";

    protected override void ConfigureTableConstraints(TableBuilder<AchDispatchRunEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchDispatchRun_RunType",
            "[RunType] IN (N'MANUAL', N'SCHEDULED_SAME_DAY', N'SCHEDULED_STANDARD', N'RETRY_SWEEP', N'ACK_POLL_SWEEP', N'RECOVERY_SWEEP')");

        table.HasCheckConstraint(
            "CK_AchDispatchRun_Scope",
            "([Scope] = N'CLIENT' AND [TargetClientId] IS NOT NULL AND LEN(LTRIM(RTRIM([TargetClientId]))) > 0) OR ([Scope] = N'ALL_CLIENTS' AND [TargetClientId] IS NULL)");

        table.HasCheckConstraint(
            "CK_AchDispatchRun_Status",
            "[Status] IN (N'IN_PROGRESS', N'COMPLETED', N'COMPLETED_WITH_ERRORS', N'SKIPPED_LOCK_UNAVAILABLE', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchDispatchRun_Counts",
            "[FilesAttempted] >= 0 AND [FilesTransmitted] >= 0 AND [FilesAcknowledged] >= 0 AND [FilesRetryScheduled] >= 0 AND [FilesFailed] >= 0");

        table.HasCheckConstraint(
            "CK_AchDispatchRun_TimestampsUtc",
            "DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt]))");

        table.HasCheckConstraint(
            "CK_AchDispatchRun_SkippedCutoffKey",
            "[Status] <> N'SKIPPED_LOCK_UNAVAILABLE' OR [CutoffWindowKey] IS NULL");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchDispatchRunEntity> builder)
    {
        builder.Property(e => e.RunType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.Scope)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxScopeLength})")
            .HasMaxLength(PersistenceConstants.MaxScopeLength)
            .IsRequired();

        builder.Property(e => e.TargetClientId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxClientIdLength})")
            .HasMaxLength(PersistenceConstants.MaxClientIdLength);

        builder.Property(e => e.CutoffWindowKey)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCutoffWindowKeyLength})")
            .HasMaxLength(PersistenceConstants.MaxCutoffWindowKeyLength);

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.LockOwnerId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxOwnerIdLength})")
            .HasMaxLength(PersistenceConstants.MaxOwnerIdLength);

        builder.Property(e => e.StartedAt).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(e => e.CompletedAt).HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.FilesAttempted).IsRequired();
        builder.Property(e => e.FilesTransmitted).IsRequired();
        builder.Property(e => e.FilesAcknowledged).IsRequired();
        builder.Property(e => e.FilesRetryScheduled).IsRequired();
        builder.Property(e => e.FilesFailed).IsRequired();

        builder.Property(e => e.ErrorMessage)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorMessageLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorMessageLength);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchDispatchRun_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchDispatchRun_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.Status, e.UpdatedAt })
            .HasDatabaseName("IX_AchDispatchRun_Status_UpdatedAt_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.CutoffWindowKey)
            .HasDatabaseName(PersistenceConstants.DispatchRunCutoffWindowUniqueIndexName)
            .IsUnique()
            .HasFilter("[RemovedAt] IS NULL AND [CutoffWindowKey] IS NOT NULL");
    }
}
