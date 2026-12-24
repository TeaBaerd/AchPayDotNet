using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchAccountTokenEntityConfiguration : AuditableEntityTypeConfiguration<AchAccountTokenEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchAccountToken";

    protected override void ConfigureTableConstraints(TableBuilder<AchAccountTokenEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchAccountToken_AccountType",
            "[AccountType] IN (N'CHECKING', N'SAVINGS')");

        table.HasCheckConstraint(
            "CK_AchAccountToken_RoutingNumber",
            "DATALENGTH([RoutingNumber]) = 18 AND [RoutingNumber] NOT LIKE N'%[^0-9]%' AND [RoutingNumber] <> N'000000000'");

        table.HasCheckConstraint(
            "CK_AchAccountToken_LastFour",
            "DATALENGTH([AccountNumberLastFour]) BETWEEN 2 AND 8");

        table.HasCheckConstraint(
            "CK_AchAccountToken_RequiredText",
            "LEN(LTRIM(RTRIM([AccountNumberEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([AccountHolderName]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchAccountTokenEntity> builder)
    {
        builder.Property(e => e.AccountNumberEncrypted)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptedAccountNumberLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptedAccountNumberLength)
            .IsRequired();

        builder.Property(e => e.EncryptionKeyVersion)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEncryptionKeyVersionLength})")
            .HasMaxLength(PersistenceConstants.MaxEncryptionKeyVersionLength)
            .IsRequired();

        builder.Property(e => e.AccountNumberLastFour)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAccountNumberLastFourLength})")
            .HasMaxLength(PersistenceConstants.MaxAccountNumberLastFourLength)
            .IsRequired();

        builder.Property(e => e.RoutingNumber)
            .HasColumnType($"nvarchar({PersistenceConstants.RoutingNumberLength})")
            .HasMaxLength(PersistenceConstants.RoutingNumberLength)
            .IsRequired();

        builder.Property(e => e.AccountType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAccountTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxAccountTypeLength)
            .IsRequired();

        builder.Property(e => e.AccountHolderName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAccountHolderNameLength})")
            .HasMaxLength(PersistenceConstants.MaxAccountHolderNameLength)
            .IsRequired();

        builder.HasIndex(e => new { e.CreatedBy, e.Id })
            .HasDatabaseName("IX_AchAccountToken_CreatedBy_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.EncryptionKeyVersion, e.Id })
            .HasDatabaseName("IX_AchAccountToken_EncryptionKeyVersion_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
