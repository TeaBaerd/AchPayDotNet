using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchBatchEntityConfiguration : AuditableEntityTypeConfiguration<AchBatchEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchBatch";

    protected override void ConfigureTableConstraints(TableBuilder<AchBatchEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchBatch_Status",
            "[Status] IN (N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchBatch_ServiceClassCode",
            "[ServiceClassCode] IN (N'200', N'220', N'225')");

        table.HasCheckConstraint(
            "CK_AchBatch_StandardEntryClassCode",
            "[StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')");

        table.HasCheckConstraint(
            "CK_AchBatch_BatchNumber",
            "[BatchNumber] BETWEEN 1 AND 9999999");

        table.HasCheckConstraint(
            "CK_AchBatch_Counts",
            "[PaymentCount] >= 1 AND [EntryAddendaCount] BETWEEN 1 AND 999999");

        table.HasCheckConstraint(
            "CK_AchBatch_EntryHash",
            "DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchBatch_Totals",
            "[TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999");

        table.HasCheckConstraint(
            "CK_AchBatch_OriginatingDfi",
            "DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'");

        table.HasCheckConstraint(
            "CK_AchBatch_RequiredText",
            "LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchBatchEntity> builder)
    {
        builder.Property(e => e.AchGeneratedFileId).IsRequired();
        builder.Property(e => e.AchBatchHeaderTemplateId).IsRequired();
        builder.Property(e => e.BatchNumber).IsRequired();

        builder.Property(e => e.ServiceClassCode)
            .HasColumnType($"nvarchar({PersistenceConstants.ServiceClassCodeLength})")
            .HasMaxLength(PersistenceConstants.ServiceClassCodeLength)
            .IsRequired();

        builder.Property(e => e.CompanyName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCompanyNameLength})")
            .HasMaxLength(PersistenceConstants.MaxCompanyNameLength)
            .IsRequired();

        builder.Property(e => e.CompanyDiscretionaryData)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCompanyDiscretionaryDataLength})")
            .HasMaxLength(PersistenceConstants.MaxCompanyDiscretionaryDataLength);

        builder.Property(e => e.CompanyIdentification)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCompanyIdentificationLength})")
            .HasMaxLength(PersistenceConstants.MaxCompanyIdentificationLength)
            .IsRequired();

        builder.Property(e => e.StandardEntryClassCode)
            .HasColumnType($"nvarchar({PersistenceConstants.StandardEntryClassCodeLength})")
            .HasMaxLength(PersistenceConstants.StandardEntryClassCodeLength)
            .IsRequired();

        builder.Property(e => e.CompanyEntryDescription)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCompanyEntryDescriptionLength})")
            .HasMaxLength(PersistenceConstants.MaxCompanyEntryDescriptionLength)
            .IsRequired();

        builder.Property(e => e.CompanyDescriptiveDate)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCompanyDescriptiveDateLength})")
            .HasMaxLength(PersistenceConstants.MaxCompanyDescriptiveDateLength);

        builder.Property(e => e.EffectiveEntryDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(e => e.OriginatingDfiIdentification)
            .HasColumnType($"nvarchar({PersistenceConstants.OriginatingDfiIdentificationLength})")
            .HasMaxLength(PersistenceConstants.OriginatingDfiIdentificationLength)
            .IsRequired();

        builder.Property(e => e.PaymentCount).IsRequired();
        builder.Property(e => e.EntryAddendaCount).IsRequired();

        builder.Property(e => e.EntryHash)
            .HasColumnType($"nvarchar({PersistenceConstants.EntryHashLength})")
            .HasMaxLength(PersistenceConstants.EntryHashLength)
            .IsRequired();

        builder.Property(e => e.TotalDebitCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.TotalCreditCents).HasColumnType("bigint").IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchBatch_AchGeneratedFile");

        builder.HasOne<AchBatchHeaderTemplateEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchBatchHeaderTemplateId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchBatch_AchBatchHeaderTemplate");

        builder.HasIndex(e => new { e.AchGeneratedFileId, e.BatchNumber })
            .HasDatabaseName("UQ_AchBatch_FileId_BatchNumber_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchBatch_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.Status, e.EffectiveEntryDate, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchBatch_CreatedBy_Status_EffectiveEntryDate_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchBatchHeaderTemplateId)
            .HasDatabaseName("IX_AchBatch_BatchHeaderTemplateId_Active")
            .HasFilter(ActiveFilter);
    }
}
