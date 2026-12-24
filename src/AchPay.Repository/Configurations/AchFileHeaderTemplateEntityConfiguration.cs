using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchFileHeaderTemplateEntityConfiguration : AuditableEntityTypeConfiguration<AchFileHeaderTemplateEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchFileHeaderTemplate";

    protected override void ConfigureTableConstraints(TableBuilder<AchFileHeaderTemplateEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchFileHeaderTemplate_ImmediateDestination",
            "DATALENGTH([ImmediateDestination]) = 20 AND LEFT([ImmediateDestination], 1) = N' ' AND SUBSTRING([ImmediateDestination], 2, 9) NOT LIKE N'%[^0-9]%' AND SUBSTRING([ImmediateDestination], 2, 9) <> N'000000000'");

        table.HasCheckConstraint(
            "CK_AchFileHeaderTemplate_ImmediateOrigin",
            "DATALENGTH([ImmediateOrigin]) = 20 AND (LEFT([ImmediateOrigin], 1) = N' ' OR LEFT([ImmediateOrigin], 1) LIKE N'[0-9]') AND SUBSTRING([ImmediateOrigin], 2, 9) NOT LIKE N'%[^0-9]%' AND [ImmediateOrigin] NOT IN (N' 000000000', N'0000000000')");

        table.HasCheckConstraint(
            "CK_AchFileHeaderTemplate_Names",
            "LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchFileHeaderTemplateEntity> builder)
    {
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

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchFileHeaderTemplate_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
