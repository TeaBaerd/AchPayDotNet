using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchComplianceHoldEntityConfiguration : AuditableEntityTypeConfiguration<AchComplianceHoldEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchComplianceHold";

    protected override void ConfigureTableConstraints(TableBuilder<AchComplianceHoldEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchComplianceHold_HoldType",
            "[HoldType] IN (N'UNAUTHORIZED_RETURN', N'STOP_PAYMENT', N'REINITIATION_BLOCKED', N'NOC_CORRECTION_REQUIRED')");

        table.HasCheckConstraint(
            "CK_AchComplianceHold_Status",
            "[Status] IN (N'ACTIVE', N'RELEASED')");

        table.HasCheckConstraint(
            "CK_AchComplianceHold_BlockFlags",
            "[BlocksDebits] = 1 OR [BlocksCredits] = 1");

        table.HasCheckConstraint(
            "CK_AchComplianceHold_ReleasedConsistency",
            "([Status] = N'RELEASED' AND [ReleasedAt] IS NOT NULL AND [ReleasedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ReleasedAt]) = 0 AND LEN(LTRIM(RTRIM([ReleaseReason]))) > 0) OR ([Status] = N'ACTIVE' AND [ReleasedAt] IS NULL AND [ReleasedBy] IS NULL AND [ReleaseReason] IS NULL)");

        table.HasCheckConstraint(
            "CK_AchComplianceHold_RequiredReasonCode",
            "LEN(LTRIM(RTRIM([ReasonCode]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchComplianceHoldEntity> builder)
    {
        builder.Property(e => e.AccountTokenId).IsRequired();

        builder.Property(e => e.HoldType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxHoldTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxHoldTypeLength)
            .IsRequired();

        builder.Property(e => e.ReasonCode)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorCodeLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorCodeLength)
            .IsRequired();

        builder.Property(e => e.BlocksDebits).HasColumnType("bit").IsRequired();
        builder.Property(e => e.BlocksCredits).HasColumnType("bit").IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.SourceReturnId);
        builder.Property(e => e.SourceNocId);

        builder.Property(e => e.ReleasedAt).HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.ReleasedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength);

        builder.Property(e => e.ReleaseReason)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxResolutionNotesLength})")
            .HasMaxLength(PersistenceConstants.MaxResolutionNotesLength);

        builder.HasOne<AchAccountTokenEntity>()
            .WithMany()
            .HasForeignKey(e => e.AccountTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchComplianceHold_AchAccountToken");

        builder.HasOne<AchReturnEntity>()
            .WithMany()
            .HasForeignKey(e => e.SourceReturnId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchComplianceHold_AchReturn");

        builder.HasOne<AchNotificationOfChangeEntity>()
            .WithMany()
            .HasForeignKey(e => e.SourceNocId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchComplianceHold_AchNotificationOfChange");

        builder.HasIndex(e => new { e.AccountTokenId, e.HoldType })
            .HasDatabaseName(PersistenceConstants.ComplianceHoldActiveUniqueIndexName)
            .IsUnique()
            .HasFilter("[RemovedAt] IS NULL AND [Status] = N'ACTIVE'");

        builder.HasIndex(e => new { e.CreatedBy, e.AccountTokenId, e.Status })
            .HasDatabaseName("IX_AchComplianceHold_CreatedBy_AccountTokenId_Status_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchComplianceHold_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);
    }
}
