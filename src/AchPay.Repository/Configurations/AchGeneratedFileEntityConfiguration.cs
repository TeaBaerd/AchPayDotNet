using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchGeneratedFileEntityConfiguration : AuditableEntityTypeConfiguration<AchGeneratedFileEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchGeneratedFile";

    protected override void ConfigureTableConstraints(TableBuilder<AchGeneratedFileEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchGeneratedFile_Status",
            "[Status] IN (N'GENERATED', N'TRANSMITTING', N'TRANSMITTED', N'ACKNOWLEDGED', N'FAILED')");

        // Use UNICODE bounds so lowercase letters are rejected even under case-insensitive SQL collations.
        table.HasCheckConstraint(
            "CK_AchGeneratedFile_FileIdModifier",
            "DATALENGTH([FileIdModifier]) = 2 AND ((UNICODE([FileIdModifier]) BETWEEN 65 AND 90) OR (UNICODE([FileIdModifier]) BETWEEN 48 AND 57))");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_FileCreationTime",
            "DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_EntryHash",
            "DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_Counts",
            "[BatchCount] BETWEEN 1 AND 999999 AND [BlockCount] BETWEEN 1 AND 999999 AND [EntryAddendaCount] BETWEEN 1 AND 99999999");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_TotalLineCount",
            "[TotalLineCount] >= 10 AND [TotalLineCount] % 10 = 0 AND [TotalLineCount] = [BlockCount] * 10");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_Totals",
            "[TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_Storage",
            "[StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_ContentSha256",
            "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_GeneratedAtUtc",
            "DATEPART(TZOFFSET, [GeneratedAt]) = 0");

        table.HasCheckConstraint(
            "CK_AchGeneratedFile_RequiredText",
            "LEN(LTRIM(RTRIM([FileName]))) > 0 AND DATALENGTH([ImmediateDestination]) = 20 AND DATALENGTH([ImmediateOrigin]) = 20 AND LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchGeneratedFileEntity> builder)
    {
        builder.Property(e => e.AchFileHeaderTemplateId).IsRequired();

        builder.Property(e => e.FileName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxFileNameLength})")
            .HasMaxLength(PersistenceConstants.MaxFileNameLength)
            .IsRequired();

        builder.Property(e => e.ImmediateDestination)
            .HasColumnType($"nvarchar({PersistenceConstants.ImmediateDestinationLength})")
            .HasMaxLength(PersistenceConstants.ImmediateDestinationLength)
            .IsRequired();

        builder.Property(e => e.ImmediateOrigin)
            .HasColumnType($"nvarchar({PersistenceConstants.ImmediateOriginLength})")
            .HasMaxLength(PersistenceConstants.ImmediateOriginLength)
            .IsRequired();

        builder.Property(e => e.ImmediateDestinationName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxImmediateDestinationNameLength})")
            .HasMaxLength(PersistenceConstants.MaxImmediateDestinationNameLength)
            .IsRequired();

        builder.Property(e => e.ImmediateOriginName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxImmediateOriginNameLength})")
            .HasMaxLength(PersistenceConstants.MaxImmediateOriginNameLength)
            .IsRequired();

        builder.Property(e => e.ReferenceCode)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxReferenceCodeLength})")
            .HasMaxLength(PersistenceConstants.MaxReferenceCodeLength);

        builder.Property(e => e.FileCreationDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(e => e.FileCreationTime)
            .HasColumnType($"nvarchar({PersistenceConstants.FileCreationTimeLength})")
            .HasMaxLength(PersistenceConstants.FileCreationTimeLength)
            .IsRequired();

        builder.Property(e => e.FileIdModifier)
            .HasColumnType($"nvarchar({PersistenceConstants.FileIdModifierLength})")
            .HasMaxLength(PersistenceConstants.FileIdModifierLength)
            .IsRequired();

        builder.Property(e => e.BatchCount).IsRequired();
        builder.Property(e => e.BlockCount).IsRequired();
        builder.Property(e => e.EntryAddendaCount).IsRequired();

        builder.Property(e => e.EntryHash)
            .HasColumnType($"nvarchar({PersistenceConstants.EntryHashLength})")
            .HasMaxLength(PersistenceConstants.EntryHashLength)
            .IsRequired();

        builder.Property(e => e.TotalDebitCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.TotalCreditCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.TotalLineCount).IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.StorageProvider)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStorageProviderLength})")
            .HasMaxLength(PersistenceConstants.MaxStorageProviderLength)
            .IsRequired();

        builder.Property(e => e.StorageReference)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStorageReferenceLength})")
            .HasMaxLength(PersistenceConstants.MaxStorageReferenceLength)
            .IsRequired();

        builder.Property(e => e.EncryptionKeyVersion)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptionKeyVersionLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptionKeyVersionLength)
            .IsRequired();

        builder.Property(e => e.ContentSha256)
            .HasColumnType($"nvarchar({PersistenceConstants.ContentSha256Length})")
            .HasMaxLength(PersistenceConstants.ContentSha256Length)
            .IsRequired();

        builder.Property(e => e.ContentByteLength).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.GeneratedAt).HasColumnType("datetimeoffset(7)").IsRequired();

        builder.HasOne<AchFileHeaderTemplateEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchFileHeaderTemplateId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchGeneratedFile_AchFileHeaderTemplate");

        // Unfiltered unique index retains soft-deleted daily FileIdModifier values.
        builder.HasIndex(e => new { e.AchFileHeaderTemplateId, e.FileCreationDate, e.FileIdModifier })
            .HasDatabaseName(PersistenceConstants.FileModifierUniqueIndexName)
            .IsUnique();

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchGeneratedFile_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.Status, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchGeneratedFile_CreatedBy_Status_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.AchFileHeaderTemplateId, e.FileCreationDate })
            .HasDatabaseName("IX_AchGeneratedFile_Template_CreationDate_Active")
            .HasFilter(ActiveFilter);
    }
}
