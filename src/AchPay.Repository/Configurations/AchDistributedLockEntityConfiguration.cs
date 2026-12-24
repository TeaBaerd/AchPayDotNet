using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchDistributedLockEntityConfiguration : AuditableEntityTypeConfiguration<AchDistributedLockEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchDistributedLock";

    protected override void ConfigureTableConstraints(TableBuilder<AchDistributedLockEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchDistributedLock_LeaseWindow",
            "[ExpiresAt] >= [AcquiredAt]");

        table.HasCheckConstraint(
            "CK_AchDistributedLock_LeaseUtcOffsets",
            "DATEPART(TZOFFSET, [AcquiredAt]) = 0 AND DATEPART(TZOFFSET, [ExpiresAt]) = 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchDistributedLockEntity> builder)
    {
        builder.Property(e => e.LockName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxLockNameLength})")
            .HasMaxLength(PersistenceConstants.MaxLockNameLength)
            .IsRequired();

        builder.Property(e => e.OwnerId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxOwnerIdLength})")
            .HasMaxLength(PersistenceConstants.MaxOwnerIdLength)
            .IsRequired();

        builder.Property(e => e.AcquiredAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.Property(e => e.ExpiresAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.HasIndex(e => e.LockName)
            .HasDatabaseName("UQ_AchDistributedLock_LockName_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchDistributedLock_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
