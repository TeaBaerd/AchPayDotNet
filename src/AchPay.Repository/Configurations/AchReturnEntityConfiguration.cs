using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchReturnEntityConfiguration : AuditableEntityTypeConfiguration<AchReturnEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchReturn";

    protected override void ConfigureTableConstraints(TableBuilder<AchReturnEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchReturn_TraceNumbers",
            "DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([ReturnTraceNumber]) = 30 AND [ReturnTraceNumber] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchReturn_ReasonCode",
            "DATALENGTH([ReturnReasonCode]) = 6 AND [ReturnReasonCode] LIKE N'R[0-9][0-9]'");

        table.HasCheckConstraint(
            "CK_AchReturn_Category",
            "[ReturnCategory] IN (N'UNAUTHORIZED', N'ADMINISTRATIVE', N'OTHER')");

        table.HasCheckConstraint(
            "CK_AchReturn_PaymentDirection",
            "[PaymentDirection] IN (N'DEBIT', N'CREDIT')");

        table.HasCheckConstraint(
            "CK_AchReturn_AmountCents",
            "[AmountCents] BETWEEN 0 AND 9999999999");

        table.HasCheckConstraint(
            "CK_AchReturn_OriginalRdfi",
            "DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchReturn_MatchStatus",
            "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");

        table.HasCheckConstraint(
            "CK_AchReturn_Status",
            "[Status] IN (N'OPEN', N'RESOLVED')");

        table.HasCheckConstraint(
            "CK_AchReturn_ResolvedConsistency",
            "([Status] = N'RESOLVED' AND [ResolvedAt] IS NOT NULL AND [ResolvedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ResolvedAt]) = 0) OR ([Status] = N'OPEN' AND [ResolvedAt] IS NULL AND [ResolvedBy] IS NULL)");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchReturnEntity> builder)
    {
        builder.Property(e => e.AchInboundFileId).IsRequired();
        builder.Property(e => e.AchPaymentId);
        builder.Property(e => e.AccountTokenId);
        builder.Property(e => e.AchBatchId);
        builder.Property(e => e.AchGeneratedFileId);

        builder.Property(e => e.OriginalTraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.ReturnTraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.ReturnReasonCode)
            .HasColumnType($"nvarchar({PersistenceConstants.ReturnReasonCodeLength})")
            .HasMaxLength(PersistenceConstants.ReturnReasonCodeLength)
            .IsRequired();

        builder.Property(e => e.ReturnCategory)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxReturnCategoryLength})")
            .HasMaxLength(PersistenceConstants.MaxReturnCategoryLength)
            .IsRequired();

        builder.Property(e => e.TransactionCode)
            .HasColumnType($"nvarchar({PersistenceConstants.TransactionCodeLength})")
            .HasMaxLength(PersistenceConstants.TransactionCodeLength)
            .IsRequired();

        builder.Property(e => e.PaymentDirection)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxPaymentDirectionLength})")
            .HasMaxLength(PersistenceConstants.MaxPaymentDirectionLength)
            .IsRequired();

        builder.Property(e => e.AmountCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.DateOfDeath).HasColumnType("date");

        builder.Property(e => e.OriginalRdfiIdentification)
            .HasColumnType($"nvarchar({PersistenceConstants.OriginatingDfiIdentificationLength})")
            .HasMaxLength(PersistenceConstants.OriginatingDfiIdentificationLength)
            .IsRequired();

        builder.Property(e => e.AddendaInformation)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAddendaInformationLength})")
            .HasMaxLength(PersistenceConstants.MaxAddendaInformationLength);

        builder.Property(e => e.MatchStatus)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxInboundMatchStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxInboundMatchStatusLength)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.ResolvedAt).HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.ResolvedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength);

        builder.Property(e => e.ResolutionNotes)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxResolutionNotesLength})")
            .HasMaxLength(PersistenceConstants.MaxResolutionNotesLength);

        builder.HasOne<AchInboundFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchInboundFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchReturn_AchInboundFile");

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchReturn_AchPayment");

        builder.HasOne<AchAccountTokenEntity>()
            .WithMany()
            .HasForeignKey(e => e.AccountTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchReturn_AchAccountToken");

        builder.HasOne<AchBatchEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchReturn_AchBatch");

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchReturn_AchGeneratedFile");

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchReturn_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.PaymentDirection, e.MatchStatus, e.CreatedAt })
            .HasDatabaseName("IX_AchReturn_CreatedBy_Direction_Match_CreatedAt_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchInboundFileId)
            .HasDatabaseName("IX_AchReturn_AchInboundFileId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchPaymentId)
            .HasDatabaseName("IX_AchReturn_AchPaymentId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.OriginalTraceNumber)
            .HasDatabaseName("IX_AchReturn_OriginalTraceNumber_Active")
            .HasFilter(ActiveFilter);
    }
}
