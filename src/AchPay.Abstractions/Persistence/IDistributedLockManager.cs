namespace AchPay.Abstractions.Persistence;

public interface IDistributedLockManager
{
    Task<IDistributedLockLease?> TryAcquireWithHeartbeatAsync(
        string lockName,
        TimeSpan leaseDuration,
        TimeSpan renewInterval,
        string actor,
        CancellationToken cancellationToken = default);
}
