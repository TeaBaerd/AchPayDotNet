using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchVelocityLimitRepository : IAchVelocityLimitRepository
{
    private readonly AchPayDbContext _dbContext;
    private readonly IAdvisoryLockProvider _advisoryLockProvider;

    public SqlServerAchVelocityLimitRepository(
        AchPayDbContext dbContext,
        IAdvisoryLockProvider advisoryLockProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _advisoryLockProvider = advisoryLockProvider ?? throw new ArgumentNullException(nameof(advisoryLockProvider));
    }

    public async Task<AchVelocityLimitRecord?> FindByClientIdAsync(
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchVelocityLimitEntity? entity = await _dbContext.VelocityLimits
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.ClientId == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : MapRecord(entity);
    }

    public async Task<AchVelocityLimitRecord> UpsertAsync(
        AchVelocityLimitRecord record,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        string lockResource = $"{AchVelocityLimitConstants.VelocityAdvisoryLockPrefix}{record.ClientId}";
        DateTimeOffset nowUtc = record.UpdatedAtUtc ?? record.CreatedAtUtc ?? DateTimeOffset.UtcNow;
        string actor = record.UpdatedBy ?? record.CreatedBy ?? record.ClientId;

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(lockResource, advisoryLockTimeout, cancellationToken)
                    .ConfigureAwait(false);

                AchVelocityLimitEntity? existing = await _dbContext.VelocityLimits
                    .AsTracking()
                    .SingleOrDefaultAsync(v => v.ClientId == record.ClientId, cancellationToken)
                    .ConfigureAwait(false);

                string duplicateActionStorage = DuplicateActionValues.ToStorageValue(record.DuplicateAction);

                AchVelocityLimitEntity target;
                if (existing is null)
                {
                    target = AchVelocityLimitEntity.Create(
                        record.Id ?? Guid.NewGuid(),
                        record.ClientId,
                        record.MaxSingleDebitCents,
                        record.MaxBatchDebitCents,
                        record.MaxDailyDebitCents,
                        record.MaxSingleCreditCents,
                        record.MaxBatchCreditCents,
                        record.MaxDailyCreditCents,
                        record.MaxDailyPaymentCount,
                        record.DuplicateWindowHours,
                        duplicateActionStorage,
                        record.CreatedAtUtc ?? nowUtc,
                        record.CreatedBy ?? actor);

                    await _dbContext.VelocityLimits.AddAsync(target, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    existing.Update(
                        record.MaxSingleDebitCents,
                        record.MaxBatchDebitCents,
                        record.MaxDailyDebitCents,
                        record.MaxSingleCreditCents,
                        record.MaxBatchCreditCents,
                        record.MaxDailyCreditCents,
                        record.MaxDailyPaymentCount,
                        record.DuplicateWindowHours,
                        duplicateActionStorage,
                        nowUtc,
                        actor);

                    target = existing;
                }

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                AchVelocityLimitRecord mapped = MapRecord(target);
                _dbContext.ChangeTracker.Clear();
                return mapped;
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<bool> TrySoftDeleteAsync(
        string clientId,
        DateTimeOffset removedAtUtc,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        string lockResource = $"{AchVelocityLimitConstants.VelocityAdvisoryLockPrefix}{clientId}";

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(lockResource, advisoryLockTimeout, cancellationToken)
                    .ConfigureAwait(false);

                AchVelocityLimitEntity? existing = await _dbContext.VelocityLimits
                    .AsTracking()
                    .SingleOrDefaultAsync(v => v.ClientId == clientId, cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return false;
                }

                existing.MarkRemoved(clientId, removedAtUtc);
                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                return true;
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    internal static AchVelocityLimitRecord MapRecord(AchVelocityLimitEntity entity)
    {
        return new AchVelocityLimitRecord(
            entity.Id,
            entity.ClientId,
            IsCustom: true,
            entity.MaxSingleDebitCents,
            entity.MaxBatchDebitCents,
            entity.MaxDailyDebitCents,
            entity.MaxSingleCreditCents,
            entity.MaxBatchCreditCents,
            entity.MaxDailyCreditCents,
            entity.MaxDailyPaymentCount,
            entity.DuplicateWindowHours,
            DuplicateActionValues.FromStorageValue(entity.DuplicateAction),
            entity.CreatedAt,
            entity.CreatedBy,
            entity.UpdatedAt,
            entity.UpdatedBy);
    }
}
