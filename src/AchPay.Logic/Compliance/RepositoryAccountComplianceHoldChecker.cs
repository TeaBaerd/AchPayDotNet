using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Inbound;

namespace AchPay.Logic.Compliance;

internal sealed class RepositoryAccountComplianceHoldChecker : IAccountComplianceHoldChecker
{
    private readonly IAchInboundRepository _inboundRepository;

    public RepositoryAccountComplianceHoldChecker(IAchInboundRepository inboundRepository)
    {
        _inboundRepository = inboundRepository ?? throw new ArgumentNullException(nameof(inboundRepository));
    }

    public Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        return _inboundRepository.GetActiveHoldsAsync(accountTokenId, clientId, cancellationToken);
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        return _inboundRepository.GetActiveHoldsByAccountTokensAsync(accountTokenIds, clientId, cancellationToken);
    }
}
