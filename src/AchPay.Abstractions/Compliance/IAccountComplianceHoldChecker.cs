namespace AchPay.Abstractions.Compliance;

public interface IAccountComplianceHoldChecker
{
    Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default);
}
