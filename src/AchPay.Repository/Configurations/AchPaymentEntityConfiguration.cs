using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchPaymentEntityConfiguration : AuditableEntityTypeConfiguration<AchPaymentEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchPayment";

    protected override void ConfigureTableConstraints(TableBuilder<AchPaymentEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchPayment_Direction",
            "[Direction] IN (N'DEBIT', N'CREDIT')");

        table.HasCheckConstraint(
            "CK_AchPayment_EntryType",
            "[EntryType] IN (N'LIVE', N'PRENOTE')");

        table.HasCheckConstraint(
            "CK_AchPayment_TransactionCode",
            "[TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')");

        table.HasCheckConstraint(
            "CK_AchPayment_AmountCents",
            "([EntryType] = N'PRENOTE' AND [AmountCents] = 0) OR ([EntryType] = N'LIVE' AND [AmountCents] BETWEEN 1 AND 9999999999)");

        table.HasCheckConstraint(
            "CK_AchPayment_AddendaCount",
            "[AddendaCount] BETWEEN 0 AND 9999");

        table.HasCheckConstraint(
            "CK_AchPayment_Status",
            "[Status] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchPayment_StateSequence",
            "[StateSequence] >= 1");

        table.HasCheckConstraint(
            "CK_AchPayment_CanceledConsistency",
            "([Status] = N'CANCELED' AND [CanceledAt] IS NOT NULL AND DATEPART(TZOFFSET, [CanceledAt]) = 0) OR ([Status] <> N'CANCELED' AND [CanceledAt] IS NULL)");

        table.HasCheckConstraint(
            "CK_AchPayment_RequiredText",
            "LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0 AND DATALENGTH([RequestHash]) = 128 AND LEN(LTRIM(RTRIM([IndividualName]))) > 0");

        table.HasCheckConstraint(
            "CK_AchPayment_DuplicateConsistency",
            "([DuplicateFlag] IS NULL AND [DuplicateOfPaymentId] IS NULL) OR ([DuplicateFlag] = N'FLAGGED_DUPLICATE' AND [DuplicateOfPaymentId] IS NOT NULL)");

        table.HasCheckConstraint(
            "CK_AchPayment_BatchLinkConsistency",
            "([Status] IN (N'PENDING', N'CANCELED') AND [AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([Status] IN (N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED') AND [AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%') OR ([Status] = N'FAILED' AND (([AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%')))");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchPaymentEntity> builder)
    {
        builder.Property(e => e.IdempotencyKey)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxIdempotencyKeyLength})")
            .HasMaxLength(PersistenceConstants.MaxIdempotencyKeyLength)
            .IsRequired();

        builder.Property(e => e.RequestHash)
            .HasColumnType($"nvarchar({PersistenceConstants.RequestHashLength})")
            .HasMaxLength(PersistenceConstants.RequestHashLength)
            .IsRequired();

        builder.Property(e => e.AchBatchHeaderTemplateId)
            .IsRequired();

        builder.Property(e => e.AccountTokenId)
            .IsRequired();

        builder.Property(e => e.Direction)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxPaymentDirectionLength})")
            .HasMaxLength(PersistenceConstants.MaxPaymentDirectionLength)
            .IsRequired();

        builder.Property(e => e.EntryType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEntryTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxEntryTypeLength)
            .IsRequired();

        builder.Property(e => e.TransactionCode)
            .HasColumnType($"nvarchar({PersistenceConstants.TransactionCodeLength})")
            .HasMaxLength(PersistenceConstants.TransactionCodeLength)
            .IsRequired();

        builder.Property(e => e.AmountCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.SameDay)
            .HasColumnType("bit")
            .IsRequired();

        builder.Property(e => e.EffectiveEntryDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(e => e.IndividualIdentificationNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxIndividualIdentificationNumberLength})")
            .HasMaxLength(PersistenceConstants.MaxIndividualIdentificationNumberLength);

        builder.Property(e => e.IndividualName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxIndividualNameLength})")
            .HasMaxLength(PersistenceConstants.MaxIndividualNameLength)
            .IsRequired();

        builder.Property(e => e.DiscretionaryData)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxDiscretionaryDataLength})")
            .HasMaxLength(PersistenceConstants.MaxDiscretionaryDataLength);

        builder.Property(e => e.AddendaCount)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.StateSequence)
            .IsRequired();

        builder.Property(e => e.CanceledAt)
            .HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.CancellationReason)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCancellationReasonLength})")
            .HasMaxLength(PersistenceConstants.MaxCancellationReasonLength);

        builder.Property(e => e.DuplicateFlag)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxDuplicateFlagLength})")
            .HasMaxLength(PersistenceConstants.MaxDuplicateFlagLength);

        builder.Property(e => e.DuplicateOfPaymentId);

        builder.Property(e => e.AchBatchId);

        builder.Property(e => e.AchGeneratedFileId);

        builder.Property(e => e.TraceNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.TraceNumberLength})")
            .HasMaxLength(PersistenceConstants.TraceNumberLength);

        builder.HasOne<AchBatchHeaderTemplateEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchHeaderTemplateId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPayment_AchBatchHeaderTemplate");

        builder.HasOne<AchAccountTokenEntity>()
            .WithMany()
            .HasForeignKey(e => e.AccountTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPayment_AchAccountToken");

        builder.HasOne<AchBatchEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPayment_AchBatch");

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPayment_AchGeneratedFile");

        builder.HasIndex(e => new { e.CreatedBy, e.IdempotencyKey })
            .HasDatabaseName(PersistenceConstants.PaymentIdempotencyUniqueIndexName)
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchPayment_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.Status, e.EffectiveEntryDate, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchPayment_CreatedBy_Status_EffectiveEntryDate_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchBatchHeaderTemplateId)
            .HasDatabaseName("IX_AchPayment_AchBatchHeaderTemplateId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AccountTokenId)
            .HasDatabaseName("IX_AchPayment_AccountTokenId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.AccountTokenId, e.EffectiveEntryDate, e.CreatedAt })
            .HasDatabaseName("IX_AchPayment_CreatedBy_AccountTokenId_EffectiveEntryDate_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.TraceNumber)
            .HasDatabaseName(PersistenceConstants.PaymentTraceNumberUniqueIndexName)
            .IsUnique()
            .HasFilter("[TraceNumber] IS NOT NULL");

        builder.HasIndex(e => e.AchBatchId)
            .HasDatabaseName("IX_AchPayment_AchBatchId_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchGeneratedFileId)
            .HasDatabaseName("IX_AchPayment_AchGeneratedFileId_Active")
            .HasFilter(ActiveFilter);
    }
}
