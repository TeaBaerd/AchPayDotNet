using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchGeneratedFileContentEntityConfiguration : AuditableEntityTypeConfiguration<AchGeneratedFileContentEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchGeneratedFileContent";

    protected override void ConfigureTableConstraints(TableBuilder<AchGeneratedFileContentEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchGeneratedFileContent_Ciphertext",
            "LEN(LTRIM(RTRIM([Ciphertext]))) > 0");

        table.HasCheckConstraint(
            "CK_AchGeneratedFileContent_EncryptionKeyVersion",
            "LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0");

        table.HasCheckConstraint(
            "CK_AchGeneratedFileContent_ContentSha256",
            "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");

        table.HasCheckConstraint(
            "CK_AchGeneratedFileContent_PlaintextByteLength",
            "[PlaintextByteLength] > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchGeneratedFileContentEntity> builder)
    {
        builder.Property(e => e.FileId).IsRequired();

        builder.Property(e => e.Ciphertext)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(e => e.EncryptionKeyVersion)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptionKeyVersionLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptionKeyVersionLength)
            .IsRequired();

        builder.Property(e => e.ContentSha256)
            .HasColumnType($"nvarchar({PersistenceConstants.ContentSha256Length})")
            .HasMaxLength(PersistenceConstants.ContentSha256Length)
            .IsRequired();

        builder.Property(e => e.PlaintextByteLength)
            .HasColumnType("bigint")
            .IsRequired();

        builder.HasIndex(e => e.FileId)
            .HasDatabaseName("UQ_AchGeneratedFileContent_FileId_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.EncryptionKeyVersion, e.Id })
            .HasDatabaseName("IX_AchGeneratedFileContent_KeyVersion_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
