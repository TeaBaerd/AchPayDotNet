using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchNotificationOfChangeEntityConfiguration : AuditableEntityTypeConfiguration<AchNotificationOfChangeEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchNotificationOfChange";

    protected override void ConfigureTableConstraints(TableBuilder<AchNotificationOfChangeEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_TraceNumbers",
            "DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([NocTraceNumber]) = 30 AND [NocTraceNumber] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_ChangeCode",
            "DATALENGTH([ChangeCode]) = 6 AND [ChangeCode] LIKE N'C[0-9][0-9]'");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_OriginalRdfi",
            "DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_CorrectedRouting",
            "[CorrectedRoutingNumber] IS NULL OR (DATALENGTH([CorrectedRoutingNumber]) = 18 AND [CorrectedRoutingNumber] NOT LIKE N'%[^0-9]%')");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_CorrectedAccountType",
            "[CorrectedAccountType] IS NULL OR [CorrectedAccountType] IN (N'CHECKING', N'SAVINGS')");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_MatchStatus",
            "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_Status",
            "[Status] IN (N'PENDING', N'APPLIED', N'DISMISSED')");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_StatusConsistency",
            "([Status] = N'PENDING' AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'APPLIED' AND [AppliedAt] IS NOT NULL AND [AppliedBy] IS NOT NULL AND DATEPART(TZOFFSET, [AppliedAt]) = 0 AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'DISMISSED' AND [DismissedAt] IS NOT NULL AND [DismissedBy] IS NOT NULL AND DATEPART(TZOFFSET, [DismissedAt]) = 0 AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL)");

        table.HasCheckConstraint(
            "CK_AchNotificationOfChange_RequiredEncryption",
            "LEN(LTRIM(RTRIM([CorrectedDataEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([MaskedCorrectedDataSummary]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchNotificationOfChangeEntity> builder)
    {
        builder.Property(e => e.AchInboundFileId).IsRequired();
        builder.Property(e => e.AchPaymentId);
        builder.Property(e => e.AccountTokenId);

        builder.Property(e => e.OriginalTraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.NocTraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.ChangeCode)
            .HasColumnType($"nvarchar({PersistenceConstants.NocChangeCodeLength})")
            .HasMaxLength(PersistenceConstants.NocChangeCodeLength)
            .IsRequired();

        builder.Property(e => e.OriginalRdfiIdentification)
            .HasColumnType($"nvarchar({PersistenceConstants.OriginatingDfiIdentificationLength})")
            .HasMaxLength(PersistenceConstants.OriginatingDfiIdentificationLength)
            .IsRequired();

        builder.Property(e => e.CorrectedDataEncrypted)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptedNocCorrectedDataLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptedNocCorrectedDataLength)
            .IsRequired();

        builder.Property(e => e.EncryptionKeyVersion)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptionKeyVersionLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptionKeyVersionLength)
            .IsRequired();

        builder.Property(e => e.MaskedCorrectedAccountNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxMaskedAccountNumberLength})")
            .HasMaxLength(PersistenceConstants.MaxMaskedAccountNumberLength);

        builder.Property(e => e.CorrectedRoutingNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.RoutingNumberLength})")
            .HasMaxLength(PersistenceConstants.RoutingNumberLength);

        builder.Property(e => e.CorrectedAccountType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAccountTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxAccountTypeLength);

        builder.Property(e => e.CorrectedTransactionCode)
            .HasColumnType($"nvarchar({PersistenceConstants.TransactionCodeLength})")
            .HasMaxLength(PersistenceConstants.TransactionCodeLength);

        builder.Property(e => e.MaskedCorrectedDataSummary)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxMaskedCorrectedDataSummaryLength})")
            .HasMaxLength(PersistenceConstants.MaxMaskedCorrectedDataSummaryLength)
            .IsRequired();

        builder.Property(e => e.ComplianceDeadlineDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(e => e.MatchStatus)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxInboundMatchStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxInboundMatchStatusLength)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.AppliedAt).HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.AppliedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength);

        builder.Property(e => e.DismissedAt).HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.DismissedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength);

        builder.Property(e => e.ResolutionNotes)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxResolutionNotesLength})")
            .HasMaxLength(PersistenceConstants.MaxResolutionNotesLength);

        builder.HasOne<AchInboundFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchInboundFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchNotificationOfChange_AchInboundFile");

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchNotificationOfChange_AchPayment");

        builder.HasOne<AchAccountTokenEntity>()
            .WithMany()
            .HasForeignKey(e => e.AccountTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchNotificationOfChange_AchAccountToken");

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchNotificationOfChange_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.AccountTokenId, e.Status })
            .HasDatabaseName("IX_AchNotificationOfChange_AccountTokenId_Status_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchInboundFileId)
            .HasDatabaseName("IX_AchNotificationOfChange_AchInboundFileId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchPaymentId)
            .HasDatabaseName("IX_AchNotificationOfChange_AchPaymentId_Active")
            .HasFilter(ActiveFilter);
    }
}
