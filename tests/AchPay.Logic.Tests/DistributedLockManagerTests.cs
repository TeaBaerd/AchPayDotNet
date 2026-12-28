using AchPay.Abstractions.Persistence;
using AchPay.Logic.Concurrency;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AchPay.Logic.Tests;

public sealed class DistributedLockManagerTests
{
    [Fact]
    public async Task TryAcquireWithHeartbeat_RenewsLeaseMultipleTimesAndReleasesOnDispose()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeDistributedLockStore store = new(timeProvider);
        using ServiceProvider provider = BuildProvider(store);

        DistributedLockManager manager = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider,
            NullLogger<DistributedLockManager>.Instance);

        IDistributedLockLease? lease = await manager.TryAcquireWithHeartbeatAsync(
            "achpay:dispatch:cutoff",
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(20),
            "system:scheduler");

        Assert.NotNull(lease);
        DateTimeOffset initialExpiry = lease.ExpiresAtUtc;
        Assert.Equal(timeProvider.GetUtcNow().AddSeconds(60), initialExpiry);

        timeProvider.Advance(TimeSpan.FromSeconds(20));
        await WaitUntilAsync(() => store.RenewCalls >= 1);

        timeProvider.Advance(TimeSpan.FromSeconds(20));
        await WaitUntilAsync(() => store.RenewCalls >= 2);

        Assert.True(lease.ExpiresAtUtc > initialExpiry);
        Assert.False(lease.LeaseLostToken.IsCancellationRequested);

        await lease.DisposeAsync();
        Assert.Equal(1, store.ReleaseCalls);
        Assert.False(store.IsLockHeld("achpay:dispatch:cutoff"));
    }

    [Fact]
    public async Task Heartbeat_CancelsLeaseLostToken_WhenRenewalIsRejected()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeDistributedLockStore store = new(timeProvider) { RejectNextRenew = true };
        using ServiceProvider provider = BuildProvider(store);

        DistributedLockManager manager = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider,
            NullLogger<DistributedLockManager>.Instance);

        await using IDistributedLockLease? lease = await manager.TryAcquireWithHeartbeatAsync(
            "achpay:dispatch:cutoff",
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(20),
            "system:scheduler");

        Assert.NotNull(lease);
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        await WaitUntilAsync(() => lease.LeaseLostToken.IsCancellationRequested);
        Assert.True(lease.LeaseLostToken.IsCancellationRequested);
    }

    [Fact]
    public async Task Heartbeat_CancelsLeaseLostToken_WhenTransientErrorOccursPastExpiry()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeDistributedLockStore store = new(timeProvider) { ThrowOnRenew = true };
        using ServiceProvider provider = BuildProvider(store);

        DistributedLockManager manager = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider,
            NullLogger<DistributedLockManager>.Instance);

        await using IDistributedLockLease? lease = await manager.TryAcquireWithHeartbeatAsync(
            "achpay:dispatch:cutoff",
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            "system:scheduler");

        Assert.NotNull(lease);

        // Before expiry, transient error does not cancel lease.
        timeProvider.Advance(TimeSpan.FromSeconds(10));
        await WaitUntilAsync(() => store.RenewCalls >= 1);
        Assert.False(lease.LeaseLostToken.IsCancellationRequested);

        // Once clock advances past original expiry, transient failure triggers lease loss.
        timeProvider.Advance(TimeSpan.FromSeconds(25));
        await WaitUntilAsync(() => lease.LeaseLostToken.IsCancellationRequested);
        Assert.True(lease.LeaseLostToken.IsCancellationRequested);
    }

    [Fact]
    public async Task TryAcquireWithHeartbeat_ReturnsNull_WhenLockAlreadyHeld()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeDistributedLockStore store = new(timeProvider);
        using ServiceProvider provider = BuildProvider(store);

        DistributedLockManager manager = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider,
            NullLogger<DistributedLockManager>.Instance);

        await using IDistributedLockLease? first = await manager.TryAcquireWithHeartbeatAsync(
            "achpay:dispatch:cutoff",
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(20),
            "worker-1");
        Assert.NotNull(first);

        IDistributedLockLease? second = await manager.TryAcquireWithHeartbeatAsync(
            "achpay:dispatch:cutoff",
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(20),
            "worker-2");
        Assert.Null(second);
    }

    private static ServiceProvider BuildProvider(FakeDistributedLockStore store)
    {
        ServiceCollection services = new();
        services.AddScoped<IDistributedLockStore>(_ => store);
        return services.BuildServiceProvider();
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!predicate())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Condition was not met before timeout.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class FakeDistributedLockStore : IDistributedLockStore
    {
        private readonly Lock _sync = new();
        private readonly TimeProvider _timeProvider;
        private readonly Dictionary<string, (Guid LockId, string OwnerId, DateTimeOffset ExpiresAt)> _locks = new(StringComparer.Ordinal);

        public FakeDistributedLockStore(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider;
        }

        public int RenewCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public bool RejectNextRenew { get; set; }

        public bool ThrowOnRenew { get; set; }

        public bool IsLockHeld(string lockName)
        {
            lock (_sync)
            {
                return _locks.ContainsKey(lockName);
            }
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
                if (_locks.TryGetValue(lockName, out var existing) && existing.ExpiresAt > now)
                {
                    return Task.FromResult(new DistributedLockAcquireResult(false, null, lockName, ownerId, null, null));
                }

                Guid id = Guid.NewGuid();
                DateTimeOffset expires = now.Add(leaseDuration);
                _locks[lockName] = (id, ownerId, expires);
                return Task.FromResult(new DistributedLockAcquireResult(true, id, lockName, ownerId, now, expires));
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
                RenewCalls++;
                if (ThrowOnRenew)
                {
                    throw new IOException("Simulated transient lock store outage.");
                }

                if (RejectNextRenew)
                {
                    return Task.FromResult<DateTimeOffset?>(null);
                }

                if (!_locks.TryGetValue(lockName, out var existing) || existing.LockId != lockId || existing.OwnerId != ownerId)
                {
                    return Task.FromResult<DateTimeOffset?>(null);
                }

                DateTimeOffset renewed = _timeProvider.GetUtcNow().Add(leaseDuration);
                _locks[lockName] = (lockId, ownerId, renewed);
                return Task.FromResult<DateTimeOffset?>(renewed);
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
                ReleaseCalls++;
                if (_locks.TryGetValue(lockName, out var existing) && existing.LockId == lockId && existing.OwnerId == ownerId)
                {
                    _locks.Remove(lockName);
                    return Task.FromResult(true);
                }

                return Task.FromResult(false);
            }
        }
    }

    internal sealed class ManualTimeProvider : TimeProvider
    {
        private readonly Lock _sync = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset initialUtc)
        {
            _utcNow = initialUtc.ToUniversalTime();
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_sync)
            {
                return _utcNow;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_sync)
            {
                ManualTimer timer = new(this, callback, state, dueTime, period, _utcNow);
                _timers.Add(timer);
                return timer;
            }
        }

        public void Advance(TimeSpan delta)
        {
            List<(TimerCallback Callback, object? State)> toFire = [];
            lock (_sync)
            {
                _utcNow = _utcNow.Add(delta);
                foreach (ManualTimer timer in _timers.ToArray())
                {
                    if (timer.TryFire(_utcNow))
                    {
                        toFire.Add((timer.Callback, timer.State));
                    }
                }
            }

            foreach ((TimerCallback callback, object? state) in toFire)
            {
                callback(state);
            }
        }

        private void RemoveTimer(ManualTimer timer)
        {
            lock (_sync)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;
            private DateTimeOffset? _nextDue;
            private TimeSpan _period;
            private bool _disposed;

            public ManualTimer(
                ManualTimeProvider owner,
                TimerCallback callback,
                object? state,
                TimeSpan dueTime,
                TimeSpan period,
                DateTimeOffset nowUtc)
            {
                _owner = owner;
                Callback = callback;
                State = state;
                _period = period;
                _nextDue = dueTime == Timeout.InfiniteTimeSpan ? null : nowUtc.Add(dueTime);
            }

            public TimerCallback Callback { get; }

            public object? State { get; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed)
                {
                    return false;
                }

                _period = period;
                _nextDue = dueTime == Timeout.InfiniteTimeSpan ? null : _owner.GetUtcNow().Add(dueTime);
                return true;
            }

            public bool TryFire(DateTimeOffset nowUtc)
            {
                if (_disposed || !_nextDue.HasValue || nowUtc < _nextDue.Value)
                {
                    return false;
                }

                _nextDue = _period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero
                    ? null
                    : nowUtc.Add(_period);
                return true;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            public void Dispose()
            {
                _disposed = true;
                _nextDue = null;
                _owner.RemoveTimer(this);
            }
        }
    }
}
