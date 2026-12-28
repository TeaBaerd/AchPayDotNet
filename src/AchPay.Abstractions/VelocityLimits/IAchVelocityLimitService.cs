namespace AchPay.Abstractions.VelocityLimits;

public interface IAchVelocityLimitService
{
    Task<AchVelocityLimitRecord> GetEffectiveAsync(
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchVelocityLimitRecord> UpsertAsync(
        UpsertAchVelocityLimitInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string clientId,
        CancellationToken cancellationToken = default);
}
