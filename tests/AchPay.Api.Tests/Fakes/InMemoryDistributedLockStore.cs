using AchPay.Abstractions.Persistence;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryDistributedLockStore : IDistributedLockStore
{
    private readonly Lock _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, (Guid LockId, string OwnerId, DateTimeOffset AcquiredAtUtc, DateTimeOffset ExpiresAtUtc)> _locks = new(StringComparer.Ordinal);

    public InMemoryDistributedLockStore(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public Task<DistributedLockAcquireResult> TryAcquireAsync(
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (_locks.TryGetValue(lockName, out var existing) && existing.ExpiresAtUtc > now)
            {
                return Task.FromResult(new DistributedLockAcquireResult(false, null, lockName, ownerId, null, null));
            }

            Guid lockId = Guid.NewGuid();
            DateTimeOffset expires = now.Add(leaseDuration);
            _locks[lockName] = (lockId, ownerId, now, expires);
            return Task.FromResult(new DistributedLockAcquireResult(true, lockId, lockName, ownerId, now, expires));
        }
    }

    public Task<DateTimeOffset?> TryRenewAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (!_locks.TryGetValue(lockName, out var existing)
                || existing.LockId != lockId
                || !string.Equals(existing.OwnerId, ownerId, StringComparison.Ordinal)
                || existing.ExpiresAtUtc <= now)
            {
                return Task.FromResult<DateTimeOffset?>(null);
            }

            DateTimeOffset expires = now.Add(leaseDuration);
            _locks[lockName] = (existing.LockId, existing.OwnerId, existing.AcquiredAtUtc, expires);
            return Task.FromResult<DateTimeOffset?>(expires);
        }
    }

    public Task<bool> TryReleaseAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_locks.TryGetValue(lockName, out var existing)
                || existing.LockId != lockId
                || !string.Equals(existing.OwnerId, ownerId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            _locks.Remove(lockName);
            return Task.FromResult(true);
        }
    }
}
