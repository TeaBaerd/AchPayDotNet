using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchVelocityLimitEntityConfiguration : AuditableEntityTypeConfiguration<AchVelocityLimitEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchVelocityLimit";

    protected override void ConfigureTableConstraints(TableBuilder<AchVelocityLimitEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchVelocityLimit_ClientId",
            "LEN(LTRIM(RTRIM([ClientId]))) > 0");

        table.HasCheckConstraint(
            "CK_AchVelocityLimit_DebitHierarchy",
            "[MaxSingleDebitCents] > 0 AND [MaxSingleDebitCents] <= [MaxBatchDebitCents] AND [MaxBatchDebitCents] <= [MaxDailyDebitCents]");

        table.HasCheckConstraint(
            "CK_AchVelocityLimit_CreditHierarchy",
            "[MaxSingleCreditCents] > 0 AND [MaxSingleCreditCents] <= [MaxBatchCreditCents] AND [MaxBatchCreditCents] <= [MaxDailyCreditCents]");

        table.HasCheckConstraint(
            "CK_AchVelocityLimit_DailyCount",
            "[MaxDailyPaymentCount] > 0");

        table.HasCheckConstraint(
            "CK_AchVelocityLimit_DuplicateWindowHours",
            "[DuplicateWindowHours] BETWEEN 0 AND 720");

        table.HasCheckConstraint(
            "CK_AchVelocityLimit_DuplicateAction",
            "[DuplicateAction] IN (N'REJECT', N'FLAG')");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchVelocityLimitEntity> builder)
    {
        builder.Property(e => e.ClientId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxClientIdLength})")
            .HasMaxLength(PersistenceConstants.MaxClientIdLength)
            .IsRequired();

        builder.Property(e => e.MaxSingleDebitCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxBatchDebitCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxDailyDebitCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxSingleCreditCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxBatchCreditCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxDailyCreditCents)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(e => e.MaxDailyPaymentCount)
            .IsRequired();

        builder.Property(e => e.DuplicateWindowHours)
            .IsRequired();

        builder.Property(e => e.DuplicateAction)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxDuplicateActionLength})")
            .HasMaxLength(PersistenceConstants.MaxDuplicateActionLength)
            .IsRequired();

        builder.HasIndex(e => e.ClientId)
            .HasDatabaseName(PersistenceConstants.VelocityLimitClientIdUniqueIndexName)
            .IsUnique()
            .HasFilter(ActiveFilter);
    }
}
