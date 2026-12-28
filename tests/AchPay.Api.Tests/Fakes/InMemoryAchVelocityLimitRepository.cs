using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Api.Tests.Fakes;

public sealed class InMemoryAchVelocityLimitRepository : IAchVelocityLimitRepository
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, AchVelocityLimitRecord> _limits = new(StringComparer.Ordinal);

    public Task<AchVelocityLimitRecord?> FindByClientIdAsync(
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _limits.TryGetValue(clientId, out AchVelocityLimitRecord? record);
            return Task.FromResult(record);
        }
    }

    public Task<AchVelocityLimitRecord> UpsertAsync(
        AchVelocityLimitRecord record,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchVelocityLimitRecord saved;
            if (_limits.TryGetValue(record.ClientId, out AchVelocityLimitRecord? existing))
            {
                saved = record with
                {
                    Id = existing.Id,
                    IsCustom = true,
                    CreatedAtUtc = existing.CreatedAtUtc,
                    CreatedBy = existing.CreatedBy
                };
            }
            else
            {
                saved = record with
                {
                    Id = record.Id ?? Guid.NewGuid(),
                    IsCustom = true
                };
            }

            _limits[record.ClientId] = saved;
            return Task.FromResult(saved);
        }
    }

    public Task<bool> TrySoftDeleteAsync(
        string clientId,
        DateTimeOffset removedAtUtc,
        TimeSpan advisoryLockTimeout,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_limits.Remove(clientId));
        }
    }
}
