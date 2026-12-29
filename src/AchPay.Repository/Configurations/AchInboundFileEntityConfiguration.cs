using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchInboundFileEntityConfiguration : AuditableEntityTypeConfiguration<AchInboundFileEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchInboundFile";

    protected override void ConfigureTableConstraints(TableBuilder<AchInboundFileEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchInboundFile_FileType",
            "[FileType] IN (N'RETURN', N'NOC', N'SETTLEMENT', N'MIXED', N'UNKNOWN')");

        table.HasCheckConstraint(
            "CK_AchInboundFile_Status",
            "[Status] IN (N'PROCESSED', N'FAILED')");

        table.HasCheckConstraint(
            "CK_AchInboundFile_ContentSha256",
            "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-f]%'");

        table.HasCheckConstraint(
            "CK_AchInboundFile_Counts",
            "[BatchCount] >= 0 AND [BlockCount] >= 0 AND [EntryAddendaCount] >= 0 AND [TotalDebitCents] >= 0 AND [TotalCreditCents] >= 0 AND [ReturnCount] >= 0 AND [NocCount] >= 0 AND [SettlementCount] >= 0 AND [MatchedEntryCount] >= 0 AND [UnmatchedEntryCount] >= 0");

        table.HasCheckConstraint(
            "CK_AchInboundFile_EntryHash",
            "[EntryHash] IS NULL OR (DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%')");

        table.HasCheckConstraint(
            "CK_AchInboundFile_FileCreationTime",
            "[FileCreationTime] IS NULL OR (DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%')");

        table.HasCheckConstraint(
            "CK_AchInboundFile_ProcessedAtUtc",
            "DATEPART(TZOFFSET, [ProcessedAt]) = 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchInboundFileEntity> builder)
    {
        builder.Property(e => e.FileName)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxFileNameLength})")
            .HasMaxLength(PersistenceConstants.MaxFileNameLength);

        builder.Property(e => e.ContentSha256)
            .HasColumnType($"nvarchar({PersistenceConstants.ContentSha256Length})")
            .HasMaxLength(PersistenceConstants.ContentSha256Length)
            .IsRequired();

        builder.Property(e => e.FileType)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxInboundFileTypeLength})")
            .HasMaxLength(PersistenceConstants.MaxInboundFileTypeLength)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxStatusLength})")
            .HasMaxLength(PersistenceConstants.MaxStatusLength)
            .IsRequired();

        builder.Property(e => e.ImmediateDestination)
            .HasColumnType($"nvarchar({PersistenceConstants.ImmediateDestinationLength})")
            .HasMaxLength(PersistenceConstants.ImmediateDestinationLength);

        builder.Property(e => e.ImmediateOrigin)
            .HasColumnType($"nvarchar({PersistenceConstants.ImmediateOriginLength})")
            .HasMaxLength(PersistenceConstants.ImmediateOriginLength);

        builder.Property(e => e.FileCreationDate)
            .HasColumnType("date");

        builder.Property(e => e.FileCreationTime)
            .HasColumnType($"nvarchar({PersistenceConstants.FileCreationTimeLength})")
            .HasMaxLength(PersistenceConstants.FileCreationTimeLength);

        builder.Property(e => e.FileIdModifier)
            .HasColumnType($"nvarchar({PersistenceConstants.FileIdModifierLength})")
            .HasMaxLength(PersistenceConstants.FileIdModifierLength);

        builder.Property(e => e.BatchCount).IsRequired();
        builder.Property(e => e.BlockCount).IsRequired();
        builder.Property(e => e.EntryAddendaCount).IsRequired();

        builder.Property(e => e.EntryHash)
            .HasColumnType($"nvarchar({PersistenceConstants.EntryHashLength})")
            .HasMaxLength(PersistenceConstants.EntryHashLength);

        builder.Property(e => e.TotalDebitCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.TotalCreditCents).HasColumnType("bigint").IsRequired();
        builder.Property(e => e.ReturnCount).IsRequired();
        builder.Property(e => e.NocCount).IsRequired();
        builder.Property(e => e.SettlementCount).IsRequired();
        builder.Property(e => e.MatchedEntryCount).IsRequired();
        builder.Property(e => e.UnmatchedEntryCount).IsRequired();

        builder.Property(e => e.ErrorCode)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorCodeLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorCodeLength);

        builder.Property(e => e.ErrorMessage)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxErrorMessageLength})")
            .HasMaxLength(PersistenceConstants.MaxErrorMessageLength);

        builder.Property(e => e.ProcessedAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.HasIndex(e => new { e.CreatedBy, e.ContentSha256 })
            .HasDatabaseName(PersistenceConstants.InboundFileContentSha256UniqueIndexName)
            .IsUnique()
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchInboundFile_CreatedBy_CreatedAt_Id_Active")
            .HasFilter(ActiveFilter);

        builder.HasIndex(e => new { e.CreatedBy, e.Status, e.FileType, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_AchInboundFile_CreatedBy_Status_FileType_Active")
            .HasFilter(ActiveFilter);
    }
}
