namespace AchPay.Abstractions.Persistence;

public interface IDistributedLockLease : IAsyncDisposable
{
    Guid LockId { get; }

    string LockName { get; }

    string OwnerId { get; }

    DateTimeOffset AcquiredAtUtc { get; }

    DateTimeOffset ExpiresAtUtc { get; }

    CancellationToken LeaseLostToken { get; }
}
