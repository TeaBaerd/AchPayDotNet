using AchPay.Abstractions.Persistence;
using AchPay.Repository.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Concurrency;

internal sealed class SqlServerDistributedLockStore : IDistributedLockStore
{
    private readonly AchPayDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public SqlServerDistributedLockStore(
        AchPayDbContext dbContext,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<DistributedLockAcquireResult> TryAcquireAsync(
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), leaseDuration, "Lease duration must be positive.");
        }

        string normalizedLockName = lockName.Trim();
        string normalizedOwnerId = ownerId.Trim();
        string normalizedActor = actor.Trim();

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
                AchDistributedLockEntity? existing = await _dbContext.DistributedLocks
                    .AsTracking()
                    .SingleOrDefaultAsync(l => l.LockName == normalizedLockName, cancellationToken)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    if (existing.ExpiresAt > nowUtc)
                    {
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        _dbContext.ChangeTracker.Clear();
                        return new DistributedLockAcquireResult(false, null, normalizedLockName, normalizedOwnerId, null, null);
                    }

                    // Soft-delete expired lease first so the filtered unique index allows the new holder.
                    existing.MarkRemoved(normalizedActor, nowUtc);
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                Guid lockId = Guid.NewGuid();
                DateTimeOffset expiresAtUtc = nowUtc.Add(leaseDuration);
                AchDistributedLockEntity newLock = AchDistributedLockEntity.Create(
                    lockId,
                    normalizedLockName,
                    normalizedOwnerId,
                    nowUtc,
                    expiresAtUtc,
                    normalizedActor);

                await _dbContext.DistributedLocks.AddAsync(newLock, cancellationToken).ConfigureAwait(false);
                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();

                return new DistributedLockAcquireResult(true, lockId, normalizedLockName, normalizedOwnerId, nowUtc, expiresAtUtc);
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                return new DistributedLockAcquireResult(false, null, normalizedLockName, normalizedOwnerId, null, null);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                return new DistributedLockAcquireResult(false, null, normalizedLockName, normalizedOwnerId, null, null);
            }
        }).ConfigureAwait(false);
    }

    public async Task<DateTimeOffset?> TryRenewAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        if (lockId == Guid.Empty)
        {
            return null;
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), leaseDuration, "Lease duration must be positive.");
        }

        string normalizedLockName = lockName.Trim();
        string normalizedOwnerId = ownerId.Trim();
        string normalizedActor = actor.Trim();
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

        try
        {
            AchDistributedLockEntity? entity = await _dbContext.DistributedLocks
                .AsTracking()
                .SingleOrDefaultAsync(
                    l => l.Id == lockId && l.LockName == normalizedLockName && l.OwnerId == normalizedOwnerId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (entity is null || entity.ExpiresAt <= nowUtc)
            {
                _dbContext.ChangeTracker.Clear();
                return null;
            }

            DateTimeOffset newExpiresAtUtc = nowUtc.Add(leaseDuration);
            entity.Renew(normalizedOwnerId, newExpiresAtUtc, nowUtc, normalizedActor);
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _dbContext.ChangeTracker.Clear();
            return newExpiresAtUtc;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return null;
        }
    }

    public async Task<bool> TryReleaseAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        if (lockId == Guid.Empty)
        {
            return false;
        }

        string normalizedLockName = lockName.Trim();
        string normalizedOwnerId = ownerId.Trim();
        string normalizedActor = actor.Trim();
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

        try
        {
            AchDistributedLockEntity? entity = await _dbContext.DistributedLocks
                .AsTracking()
                .SingleOrDefaultAsync(
                    l => l.Id == lockId && l.LockName == normalizedLockName && l.OwnerId == normalizedOwnerId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (entity is null)
            {
                _dbContext.ChangeTracker.Clear();
                return false;
            }

            entity.MarkRemoved(normalizedActor, nowUtc);
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _dbContext.ChangeTracker.Clear();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return false;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.InnerException is SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }

    private static async Task TryRollbackAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
        }
        catch (SqlException)
        {
        }
    }
}
