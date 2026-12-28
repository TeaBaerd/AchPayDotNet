using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchFileTraceMappingEntityConfiguration : AuditableEntityTypeConfiguration<AchFileTraceMappingEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchFileTraceMapping";

    protected override void ConfigureTableConstraints(TableBuilder<AchFileTraceMappingEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_TraceNumber",
            "DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_BatchNumber",
            "[BatchNumber] BETWEEN 1 AND 9999999");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_EntrySequenceNumber",
            "[EntrySequenceNumber] >= 1");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_TransactionCode",
            "[TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_Direction",
            "[Direction] IN (N'DEBIT', N'CREDIT')");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_AmountCents",
            "[AmountCents] BETWEEN 0 AND 9999999999");

        table.HasCheckConstraint(
            "CK_AchFileTraceMapping_AddendaCount",
            "[AddendaCount] BETWEEN 0 AND 9999");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchFileTraceMappingEntity> builder)
    {
        builder.Property(e => e.AchGeneratedFileId).IsRequired();
        builder.Property(e => e.AchBatchId).IsRequired();
        builder.Property(e => e.AchPaymentId).IsRequired();

        builder.Property(e => e.TraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength)
            .IsRequired();

        builder.Property(e => e.BatchNumber).IsRequired();
        builder.Property(e => e.EntrySequenceNumber).IsRequired();

        builder.Property(e => e.TransactionCode)
            .HasColumnType($"nvarchar({PersistenceConstants.TransactionCodeLength})")
            .HasMaxLength(PersistenceConstants.TransactionCodeLength)
            .IsRequired();

        builder.Property(e => e.Direction)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxPaymentDirectionLength})")
            .HasMaxLength(PersistenceConstants.MaxPaymentDirectionLength)
            .IsRequired();

        builder.Property(e => e.AmountCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.EffectiveEntryDate).HasColumnType("date").IsRequired();
        builder.Property(e => e.AddendaCount).IsRequired();

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchFileTraceMapping_AchGeneratedFile");

        builder.HasOne<AchBatchEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchFileTraceMapping_AchBatch");

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchFileTraceMapping_AchPayment");

        // Unfiltered unique index guarantees globally unique TraceNumber values are never reused.
        builder.HasIndex(e => e.TraceNumber)
            .HasDatabaseName(PersistenceConstants.TraceMappingTraceNumberUniqueIndexName)
            .IsUnique();

        builder.HasIndex(e => e.AchPaymentId)
            .HasDatabaseName("UQ_AchFileTraceMapping_AchPaymentId_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.AchGeneratedFileId, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchFileTraceMapping_FileId_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchBatchId)
            .HasDatabaseName("IX_AchFileTraceMapping_AchBatchId_Active")
            .HasFilter(ActiveFilter);
    }
}
