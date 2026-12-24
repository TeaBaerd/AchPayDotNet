using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchOutboxEventEntityConfiguration : AuditableEntityTypeConfiguration<AchOutboxEventEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchOutboxEvent";

    protected override void ConfigureTableConstraints(TableBuilder<AchOutboxEventEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchOutboxEvent_Status",
            "[Status] IN (N'PENDING', N'IN_PROGRESS', N'PROCESSED', N'DEAD_LETTERED')");

        table.HasCheckConstraint(
            "CK_AchOutboxEvent_AttemptCount",
            "[AttemptCount] >= 0");

        table.HasCheckConstraint(
            "CK_AchOutboxEvent_TimestampsUtc",
            "DATEPART(TZOFFSET, [NextAttemptAt]) = 0 AND ([LockedUntil] IS NULL OR DATEPART(TZOFFSET, [LockedUntil]) = 0) AND ([ProcessedAt] IS NULL OR DATEPART(TZOFFSET, [ProcessedAt]) = 0)");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchOutboxEventEntity> builder)
    {
        builder.Property(e => e.ClientId)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxClientIdLength})")
            .HasMaxLength(PersistenceConstants.MaxClientIdLength)
            .IsRequired();

        builder.Property(e => e.EventType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxEventTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxEventTypeLength)
            .IsRequired();

        builder.Property(e => e.AggregateType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxAggregateTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxAggregateTypeLength)
            .IsRequired();

        builder.Property(e => e.AggregateId)
            .IsRequired();

        builder.Property(e => e.IdempotencyKey)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxIdempotencyKeyLength})")
            .HasMaxLength(PersistenceConstants.MaxIdempotencyKeyLength)
            .IsRequired();

        builder.Property(e => e.PayloadJson)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.AttemptCount)
            .IsRequired();

        builder.Property(e => e.NextAttemptAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.Property(e => e.LockedUntil)
            .HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.ProcessedAt)
            .HasColumnType("datetimeoffset(7)");

        builder.HasIndex(e => new { e.ClientId, e.IdempotencyKey })
            .HasDatabaseName("UQ_AchOutboxEvent_ClientId_IdempotencyKey_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.Status, e.NextAttemptAt, e.Id })
            .HasDatabaseName("IX_AchOutboxEvent_Status_NextAttemptAt_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.ClientId, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchOutboxEvent_ClientId_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
