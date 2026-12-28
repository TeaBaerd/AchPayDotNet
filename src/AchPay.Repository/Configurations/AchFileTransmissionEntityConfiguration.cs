using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchFileTransmissionEntityConfiguration : AuditableEntityTypeConfiguration<AchFileTransmissionEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchFileTransmission";

    protected override void ConfigureTableConstraints(TableBuilder<AchFileTransmissionEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchFileTransmission_Attempts",
            "[AttemptNumber] >= 1 AND [MaxAttempts] >= 1 AND [AttemptNumber] <= [MaxAttempts]");

        table.HasCheckConstraint(
            "CK_AchFileTransmission_TransportType",
            "[TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')");

        table.HasCheckConstraint(
            "CK_AchFileTransmission_Status",
            "[Status] IN (N'IN_PROGRESS', N'PENDING_ACK', N'ACKNOWLEDGED', N'REJECTED', N'RETRY_SCHEDULED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchFileTransmission_HttpStatusCode",
            "[HttpStatusCode] IS NULL OR [HttpStatusCode] BETWEEN 100 AND 599");

        table.HasCheckConstraint(
            "CK_AchFileTransmission_NextRetryConsistency",
            "([Status] = N'RETRY_SCHEDULED' AND [NextRetryAt] IS NOT NULL) OR ([Status] <> N'RETRY_SCHEDULED' AND [NextRetryAt] IS NULL)");

        table.HasCheckConstraint(
            "CK_AchFileTransmission_TimestampsUtc",
            "DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt])) AND ([AcknowledgedAt] IS NULL OR DATEPART(TZOFFSET, [AcknowledgedAt]) = 0) AND ([NextRetryAt] IS NULL OR DATEPART(TZOFFSET, [NextRetryAt]) = 0) AND ([LastAckPolledAt] IS NULL OR DATEPART(TZOFFSET, [LastAckPolledAt]) = 0)");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchFileTransmissionEntity> builder)
    {
        builder.Property(e => e.AchGeneratedFileId).IsRequired();
        builder.Property(e => e.AchDispatchRunId);
        builder.Property(e => e.AttemptNumber).IsRequired();
        builder.Property(e => e.MaxAttempts).IsRequired();

        builder.Property(e => e.TransportType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxTransportTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxTransportTypeLength)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.OdfiReferenceId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxOdfiReferenceIdLength})")
            .HasMaxLength(PersistenceConstants.MaxOdfiReferenceIdLength);

        builder.Property(e => e.AcknowledgmentCode)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAcknowledgmentCodeLength})")
            .HasMaxLength(PersistenceConstants.MaxAcknowledgmentCodeLength);

        builder.Property(e => e.HttpStatusCode);

        builder.Property(e => e.ErrorCode)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorCodeLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorCodeLength);

        builder.Property(e => e.ErrorMessage)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorMessageLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorMessageLength);

        builder.Property(e => e.StartedAt).HasColumnType("datetimeoffset(7)").IsRequired();
        builder.Property(e => e.CompletedAt).HasColumnType("datetimeoffset(7)");
        builder.Property(e => e.AcknowledgedAt).HasColumnType("datetimeoffset(7)");
        builder.Property(e => e.NextRetryAt).HasColumnType("datetimeoffset(7)");
        builder.Property(e => e.LastAckPolledAt).HasColumnType("datetimeoffset(7)");

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchFileTransmission_AchGeneratedFile");

        builder.HasOne<AchDispatchRunEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchDispatchRunId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchFileTransmission_AchDispatchRun");

        builder.HasIndex(e => new { e.AchGeneratedFileId, e.AttemptNumber })
            .HasDatabaseName(PersistenceConstants.TransmissionAttemptUniqueIndexName)
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchGeneratedFileId)
            .HasDatabaseName(PersistenceConstants.TransmissionInProgressUniqueIndexName)
            .IsUnique()
            .HasFilter("[RemovedAt] IS NULL AND [Status] = N'IN_PROGRESS'");

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchFileTransmission_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.Status, e.NextRetryAt, e.Id })
            .HasDatabaseName("IX_AchFileTransmission_Status_NextRetryAt_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.Status, e.StartedAt, e.Id })
            .HasDatabaseName("IX_AchFileTransmission_Status_StartedAt_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.Status, e.LastAckPolledAt, e.Id })
            .HasDatabaseName("IX_AchFileTransmission_Status_LastAckPolledAt_Active")
            .HasFilter(ActiveFilter);
    }
}
