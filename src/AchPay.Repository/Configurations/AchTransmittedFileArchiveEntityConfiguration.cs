using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchTransmittedFileArchiveEntityConfiguration : AuditableEntityTypeConfiguration<AchTransmittedFileArchiveEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchTransmittedFileArchive";

    protected override void ConfigureTableConstraints(TableBuilder<AchTransmittedFileArchiveEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchTransmittedFileArchive_TransportType",
            "[TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')");

        table.HasCheckConstraint(
            "CK_AchTransmittedFileArchive_Storage",
            "[StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0");

        table.HasCheckConstraint(
            "CK_AchTransmittedFileArchive_FileName",
            "LEN(LTRIM(RTRIM([FileName]))) > 0");

        table.HasCheckConstraint(
            "CK_AchTransmittedFileArchive_ContentSha256",
            "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");

        table.HasCheckConstraint(
            "CK_AchTransmittedFileArchive_ArchivedAtUtc",
            "DATEPART(TZOFFSET, [ArchivedAt]) = 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchTransmittedFileArchiveEntity> builder)
    {
        builder.Property(e => e.AchGeneratedFileId).IsRequired();
        builder.Property(e => e.AchFileTransmissionId).IsRequired();

        builder.Property(e => e.FileName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxFileNameLength})")
            .HasMaxLength(PersistenceConstants.MaxFileNameLength)
            .IsRequired();

        builder.Property(e => e.TransportType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxTransportTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxTransportTypeLength)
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
        builder.Property(e => e.ArchivedAt).HasColumnType("datetimeoffset(7)").IsRequired();

        builder.HasOne<AchGeneratedFileEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchGeneratedFileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchTransmittedFileArchive_AchGeneratedFile");

        builder.HasOne<AchFileTransmissionEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchFileTransmissionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchTransmittedFileArchive_AchFileTransmission");

        builder.HasIndex(e => e.AchFileTransmissionId)
            .HasDatabaseName(PersistenceConstants.ArchiveTransmissionUniqueIndexName)
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.AchGeneratedFileId, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchTransmittedFileArchive_FileId_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchTransmittedFileArchive_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
