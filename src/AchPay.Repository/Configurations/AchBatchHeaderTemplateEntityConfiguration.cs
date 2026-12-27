using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchBatchHeaderTemplateEntityConfiguration : AuditableEntityTypeConfiguration<AchBatchHeaderTemplateEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchBatchHeaderTemplate";

    protected override void ConfigureTableConstraints(TableBuilder<AchBatchHeaderTemplateEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchBatchHeaderTemplate_ServiceClassCode",
            "[ServiceClassCode] IN (N'200', N'220', N'225')");

        table.HasCheckConstraint(
            "CK_AchBatchHeaderTemplate_StandardEntryClassCode",
            "[StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')");

        table.HasCheckConstraint(
            "CK_AchBatchHeaderTemplate_OriginatingDfi",
            "DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'");

        table.HasCheckConstraint(
            "CK_AchBatchHeaderTemplate_RequiredText",
            "LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchBatchHeaderTemplateEntity> builder)
    {
        builder.Property(e => e.AchFileHeaderTemplateId)
            .IsRequired();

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

        builder.Property(e => e.OriginatingDfiIdentification)
            .HasColumnType($"nvarchar({PersistenceConstants.OriginatingDfiIdentificationLength})")
            .HasMaxLength(PersistenceConstants.OriginatingDfiIdentificationLength)
            .IsRequired();

        builder.HasOne<AchFileHeaderTemplateEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchFileHeaderTemplateId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchBatchHeaderTemplate_AchFileHeaderTemplate");

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchBatchHeaderTemplate_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => e.AchFileHeaderTemplateId)
            .HasDatabaseName("IX_AchBatchHeaderTemplate_FileHeaderTemplateId_Active")
            .HasFilter(ActiveFilter);
    }
}
