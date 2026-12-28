namespace AchPay.Abstractions.Persistence;

public sealed record DistributedLockAcquireResult(
    bool Acquired,
    Guid? LockId,
    string LockName,
    string OwnerId,
    DateTimeOffset? AcquiredAtUtc,
    DateTimeOffset? ExpiresAtUtc);
