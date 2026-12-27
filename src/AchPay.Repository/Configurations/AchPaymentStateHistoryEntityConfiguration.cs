using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchPaymentStateHistoryEntityConfiguration : AuditableEntityTypeConfiguration<AchPaymentStateHistoryEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchPaymentStateHistory";

    protected override void ConfigureTableConstraints(TableBuilder<AchPaymentStateHistoryEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_SequenceNumber",
            "[SequenceNumber] >= 1");

        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_FromStatus",
            "[FromStatus] IS NULL OR [FromStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_ToStatus",
            "[ToStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_StatusChanged",
            "[FromStatus] IS NULL OR [FromStatus] <> [ToStatus]");

        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_OccurredAtUtc",
            "DATEPART(TZOFFSET, [OccurredAt]) = 0");

        table.HasCheckConstraint(
            "CK_AchPaymentStateHistory_Actor",
            "LEN(LTRIM(RTRIM([Actor]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchPaymentStateHistoryEntity> builder)
    {
        builder.Property(e => e.AchPaymentId)
            .IsRequired();

        builder.Property(e => e.SequenceNumber)
            .IsRequired();

        builder.Property(e => e.FromStatus)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength);

        builder.Property(e => e.ToStatus)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.Reason)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxCancellationReasonLength})")
            .HasMaxLength(PersistenceConstants.MaxCancellationReasonLength);

        builder.Property(e => e.OccurredAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.Property(e => e.Actor)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength)
            .IsRequired();

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPaymentStateHistory_AchPayment");

        builder.HasIndex(e => new { e.AchPaymentId, e.SequenceNumber })
            .HasDatabaseName("UQ_AchPaymentStateHistory_AchPaymentId_SequenceNumber_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);
    }
}
