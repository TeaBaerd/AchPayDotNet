using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchSettlementEntityConfiguration : AuditableEntityTypeConfiguration<AchSettlementEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchSettlement";

    protected override void ConfigureTableConstraints(TableBuilder<AchSettlementEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchSettlement_TraceNumber",
            "DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchSettlement_AmountCents",
            "[AmountCents] BETWEEN 0 AND 9999999999");

        table.HasCheckConstraint(
            "CK_AchSettlement_Source",
            "[Source] IN (N'INBOUND_FILE', N'MANUAL_CONFIRMATION')");

        table.HasCheckConstraint(
            "CK_AchSettlement_MatchStatus",
            "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");

        table.HasCheckConstraint(
            "CK_AchSettlement_SourceConsistency",
            "([Source] <> N'INBOUND_FILE') OR ([AchInboundFileId] IS NOT NULL)");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchSettlementEntity> builder)
    {
        builder.Property(e => e.AchInboundFileId);
        builder.Property(e => e.AchPaymentId);
        builder.Property(e => e.AchBatchId);
        builder.Property(e => e.AchGeneratedFileId);

        builder.Property(e => e.TraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.AmountCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.SettlementDate).HasColumnType("date").IsRequired();

        builder.Property(e => e.Source)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxSettlementSourceLength})")
            .HasMaxLength(PersistenceConstants.MaxSettlementSourceLength)
            .IsRequired();

        builder.Property(e => e.OdfiReferenceId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxOdfiReferenceIdLength})")
            .HasMaxLength(PersistenceConstants.MaxOdfiReferenceIdLength);

        builder.Property(e => e.MatchStatus)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxInboundMatchStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxInboundMatchStatusLength)
            .IsRequired();

        builder.HasOne<AchInboundFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchInboundFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchSettlement_AchInboundFile");

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchSettlement_AchPayment");

        builder.HasOne<AchBatchEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchSettlement_AchBatch");

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchSettlement_AchGeneratedFile");

        builder.HasIndex(e => e.AchPaymentId)
            .HasDatabaseName(PersistenceConstants.SettlementMatchedPaymentUniqueIndexName)
            .IsUnique()
            .HasFilter("[RemovedAt] IS NULL AND [MatchStatus] = N'MATCHED' AND [AchPaymentId] IS NOT NULL");

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchSettlement_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchInboundFileId)
            .HasDatabaseName("IX_AchSettlement_AchInboundFileId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchBatchId)
            .HasDatabaseName("IX_AchSettlement_AchBatchId_Active")
            .HasFilter(ActiveFilter);
    }
}
