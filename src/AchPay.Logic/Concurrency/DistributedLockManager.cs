using AchPay.Abstractions.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AchPay.Logic.Concurrency;

internal sealed partial class DistributedLockManager : IDistributedLockManager
{
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DistributedLockManager> _logger;

    public DistributedLockManager(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<DistributedLockManager> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IDistributedLockLease?> TryAcquireWithHeartbeatAsync(
        string lockName,
        TimeSpan leaseDuration,
        TimeSpan renewInterval,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockName);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), leaseDuration, "Lease duration must be positive.");
        }

        if (renewInterval <= TimeSpan.Zero || renewInterval >= leaseDuration)
        {
            throw new ArgumentOutOfRangeException(nameof(renewInterval), renewInterval, "Renew interval must be positive and shorter than lease duration.");
        }

        string ownerId = BuildOwnerId();
        DistributedLockAcquireResult acquired;
        await using (AsyncServiceScope acquireScope = _scopeFactory.CreateAsyncScope())
        {
            IDistributedLockStore store = acquireScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
            acquired = await store
                .TryAcquireAsync(lockName, ownerId, leaseDuration, actor, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!acquired.Acquired || !acquired.LockId.HasValue || !acquired.AcquiredAtUtc.HasValue || !acquired.ExpiresAtUtc.HasValue)
        {
            LogLockUnavailable(_logger, lockName);
            return null;
        }

        LogLockAcquired(_logger, lockName, ownerId, acquired.ExpiresAtUtc.Value);

        return new DistributedLockLease(
            acquired.LockId.Value,
            acquired.LockName,
            ownerId,
            acquired.AcquiredAtUtc.Value,
            acquired.ExpiresAtUtc.Value,
            leaseDuration,
            renewInterval,
            actor,
            _scopeFactory,
            _timeProvider,
            _logger);
    }

    private static string BuildOwnerId()
    {
        string machine = Environment.MachineName;
        if (machine.Length > 40)
        {
            machine = machine[..40];
        }

        string candidate = $"{machine}:{Environment.ProcessId}:{Guid.NewGuid():N}";
        return candidate.Length <= 100 ? candidate : candidate[..100];
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Distributed lock acquired (lockName={LockName}, ownerId={OwnerId}, expiresAtUtc={ExpiresAtUtc}).")]
    private static partial void LogLockAcquired(ILogger logger, string lockName, string ownerId, DateTimeOffset expiresAtUtc);

    [LoggerMessage(Level = LogLevel.Information, Message = "Distributed lock unavailable (lockName={LockName}).")]
    private static partial void LogLockUnavailable(ILogger logger, string lockName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Distributed lock renewed (lockName={LockName}, ownerId={OwnerId}, expiresAtUtc={ExpiresAtUtc}).")]
    private static partial void LogLockRenewed(ILogger logger, string lockName, string ownerId, DateTimeOffset expiresAtUtc);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Distributed lock lease lost (lockName={LockName}, ownerId={OwnerId}, reason={Reason}).")]
    private static partial void LogLockLeaseLost(ILogger logger, string lockName, string ownerId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Transient error renewing distributed lock (lockName={LockName}, ownerId={OwnerId}, exceptionType={ExceptionType}).")]
    private static partial void LogLockRenewTransientError(ILogger logger, string lockName, string ownerId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to release distributed lock cleanly (lockName={LockName}, ownerId={OwnerId}, exceptionType={ExceptionType}).")]
    private static partial void LogLockReleaseError(ILogger logger, string lockName, string ownerId, string exceptionType);

    private sealed class DistributedLockLease : IDistributedLockLease
    {
        private readonly TimeSpan _leaseDuration;
        private readonly TimeSpan _renewInterval;
        private readonly string _actor;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _heartbeatCts = new();
        private readonly CancellationTokenSource _leaseLostCts = new();
        private readonly Task _heartbeatTask;
        private long _expiresAtTicks;
        private int _disposed;

        public DistributedLockLease(
            Guid lockId,
            string lockName,
            string ownerId,
            DateTimeOffset acquiredAtUtc,
            DateTimeOffset expiresAtUtc,
            TimeSpan leaseDuration,
            TimeSpan renewInterval,
            string actor,
            IServiceScopeFactory scopeFactory,
            TimeProvider timeProvider,
            ILogger logger)
        {
            LockId = lockId;
            LockName = lockName;
            OwnerId = ownerId;
            AcquiredAtUtc = acquiredAtUtc;
            _expiresAtTicks = expiresAtUtc.UtcTicks;
            _leaseDuration = leaseDuration;
            _renewInterval = renewInterval;
            _actor = actor;
            _scopeFactory = scopeFactory;
            _timeProvider = timeProvider;
            _logger = logger;
            _heartbeatTask = RunHeartbeatAsync();
        }

        public Guid LockId { get; }

        public string LockName { get; }

        public string OwnerId { get; }

        public DateTimeOffset AcquiredAtUtc { get; }

        public DateTimeOffset ExpiresAtUtc => new(Interlocked.Read(ref _expiresAtTicks), TimeSpan.Zero);

        public CancellationToken LeaseLostToken => _leaseLostCts.Token;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await _heartbeatCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                await _heartbeatTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            try
            {
                using CancellationTokenSource releaseCts = new(ReleaseTimeout);
                await using AsyncServiceScope releaseScope = _scopeFactory.CreateAsyncScope();
                IDistributedLockStore store = releaseScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
                await store.TryReleaseAsync(LockId, LockName, OwnerId, _actor, releaseCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogLockReleaseError(_logger, LockName, OwnerId, ex.GetType().Name);
            }
            finally
            {
                _heartbeatCts.Dispose();
                _leaseLostCts.Dispose();
            }
        }

        private async Task RunHeartbeatAsync()
        {
            using PeriodicTimer timer = new(_renewInterval, _timeProvider);
            CancellationToken token = _heartbeatCts.Token;

            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    await RenewOnceAsync(token).ConfigureAwait(false);
                    if (_leaseLostCts.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }

        private async Task RenewOnceAsync(CancellationToken token)
        {
            try
            {
                DateTimeOffset? renewedExpiresAt;
                await using (AsyncServiceScope renewScope = _scopeFactory.CreateAsyncScope())
                {
                    IDistributedLockStore store = renewScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
                    renewedExpiresAt = await store
                        .TryRenewAsync(LockId, LockName, OwnerId, _leaseDuration, _actor, token)
                        .ConfigureAwait(false);
                }

                if (renewedExpiresAt is null)
                {
                    LogLockLeaseLost(_logger, LockName, OwnerId, "renewal_rejected");
                    await _leaseLostCts.CancelAsync().ConfigureAwait(false);
                    return;
                }

                Interlocked.Exchange(ref _expiresAtTicks, renewedExpiresAt.Value.UtcTicks);
                LogLockRenewed(_logger, LockName, OwnerId, renewedExpiresAt.Value);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogLockRenewTransientError(_logger, LockName, OwnerId, ex.GetType().Name);
                if (_timeProvider.GetUtcNow() >= ExpiresAtUtc)
                {
                    LogLockLeaseLost(_logger, LockName, OwnerId, "lease_expired_after_error");
                    await _leaseLostCts.CancelAsync().ConfigureAwait(false);
                }
            }
        }
    }
}
