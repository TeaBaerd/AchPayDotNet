namespace AchPay.Abstractions.Persistence;

public interface IAdvisoryLockProvider
{
    Task<bool> TryAcquireTransactionLockAsync(
        string resourceName,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    Task AcquireTransactionLockAsync(
        string resourceName,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
