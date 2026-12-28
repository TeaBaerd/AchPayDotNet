namespace AchPay.Abstractions.VelocityLimits;

public interface IAchVelocityLimitRepository
{
    Task<AchVelocityLimitRecord?> FindByClientIdAsync(
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchVelocityLimitRecord> UpsertAsync(
        AchVelocityLimitRecord record,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default);

    Task<bool> TrySoftDeleteAsync(
        string clientId,
        DateTimeOffset removedAtUtc,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default);
}
