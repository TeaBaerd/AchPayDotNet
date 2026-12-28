using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository;

internal sealed class AchPayDbContext : DbContext
{
    public AchPayDbContext(DbContextOptions<AchPayDbContext> options)
        : base(options)
    {
    }

    public DbSet<AchDistributedLockEntity> DistributedLocks => Set<AchDistributedLockEntity>();

    public DbSet<AchOutboxEventEntity> OutboxEvents => Set<AchOutboxEventEntity>();

    public DbSet<AchAccountTokenEntity> AccountTokens => Set<AchAccountTokenEntity>();

    public DbSet<AchFileHeaderTemplateEntity> FileHeaderTemplates => Set<AchFileHeaderTemplateEntity>();

    public DbSet<AchBatchHeaderTemplateEntity> BatchHeaderTemplates => Set<AchBatchHeaderTemplateEntity>();

    public DbSet<AchPaymentEntity> Payments => Set<AchPaymentEntity>();

    public DbSet<AchPaymentAddendaEntity> PaymentAddenda => Set<AchPaymentAddendaEntity>();

    public DbSet<AchPaymentStateHistoryEntity> PaymentStateHistory => Set<AchPaymentStateHistoryEntity>();

    public DbSet<AchVelocityLimitEntity> VelocityLimits => Set<AchVelocityLimitEntity>();

    public DbSet<AchGeneratedFileEntity> GeneratedFiles => Set<AchGeneratedFileEntity>();

    public DbSet<AchBatchEntity> Batches => Set<AchBatchEntity>();

    public DbSet<AchFileTraceMappingEntity> FileTraceMappings => Set<AchFileTraceMappingEntity>();

    public DbSet<AchGeneratedFileContentEntity> GeneratedFileContents => Set<AchGeneratedFileContentEntity>();

    public DbSet<AchDispatchRunEntity> DispatchRuns => Set<AchDispatchRunEntity>();

    public DbSet<AchFileTransmissionEntity> FileTransmissions => Set<AchFileTransmissionEntity>();

    public DbSet<AchTransmittedFileArchiveEntity> TransmittedFileArchives => Set<AchTransmittedFileArchiveEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(PersistenceConstants.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AchPayDbContext).Assembly);

        modelBuilder.HasSequence<long>(PersistenceConstants.TraceNumberSequenceName, PersistenceConstants.Schema)
            .StartsAt(1)
            .IncrementsBy(1)
            .HasMin(1)
            .HasMax(PersistenceConstants.MaxTraceSequenceValue)
            .IsCyclic(false);

        base.OnModelCreating(modelBuilder);
    }
}
