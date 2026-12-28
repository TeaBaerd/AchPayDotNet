namespace AchPay.Abstractions.Persistence;

public interface IDistributedLockStore
{
    Task<DistributedLockAcquireResult> TryAcquireAsync(
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default);

    Task<DateTimeOffset?> TryRenewAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        TimeSpan leaseDuration,
        string actor,
        CancellationToken cancellationToken = default);

    Task<bool> TryReleaseAsync(
        Guid lockId,
        string lockName,
        string ownerId,
        string actor,
        CancellationToken cancellationToken = default);
}
