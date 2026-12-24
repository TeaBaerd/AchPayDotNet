using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal abstract class AuditableEntityTypeConfiguration<TEntity> : IEntityTypeConfiguration<TEntity>
    where TEntity : AuditableEntity
{
    protected abstract string TableName { get; }

    public void Configure(EntityTypeBuilder<TEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(TableName, PersistenceConstants.Schema, table =>
        {
            table.HasCheckConstraint(
                $"CK_{TableName}_AuditUtcOffsets",
                "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");

            table.HasCheckConstraint(
                $"CK_{TableName}_SoftDeleteConsistency",
                "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");

            ConfigureTableConstraints(table);
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .ValueGeneratedNever();

        builder.Property(e => e.CreatedAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.Property(e => e.CreatedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength)
            .IsRequired();

        builder.Property(e => e.UpdatedAt)
            .HasColumnType("datetimeoffset(7)")
            .IsRequired();

        builder.Property(e => e.UpdatedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength)
            .IsRequired();

        builder.Property(e => e.RemovedAt)
            .HasColumnType("datetimeoffset(7)");

        builder.Property(e => e.RemovedBy)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxActorLength})")
            .HasMaxLength(PersistenceConstants.MaxActorLength);

        builder.Property(e => e.RowVersion)
            .IsRowVersion()
            .IsConcurrencyToken()
            .IsRequired();

        builder.HasQueryFilter(e => e.RemovedAt == null);

        ConfigureEntity(builder);
    }

    protected abstract void ConfigureEntity(EntityTypeBuilder<TEntity> builder);

    protected virtual void ConfigureTableConstraints(TableBuilder<TEntity> table)
    {
    }
}
