using AchPay.Abstractions.Compliance;

namespace AchPay.Logic.Compliance;

internal sealed class NoOpAccountComplianceHoldChecker : IAccountComplianceHoldChecker
{
    private static readonly IReadOnlyList<AccountComplianceHoldInfo> EmptyList = [];
    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>> EmptyMap =
        new Dictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>();

    public Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(EmptyList);
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(EmptyMap);
    }
}
