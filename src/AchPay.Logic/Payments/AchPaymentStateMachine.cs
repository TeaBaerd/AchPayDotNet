using System.Collections.Frozen;
using AchPay.Abstractions.Payments;

namespace AchPay.Logic.Payments;

internal sealed class AchPaymentStateMachine : IAchPaymentStateMachine
{
    private static readonly FrozenDictionary<AchPaymentStatus, AchPaymentStatus[]> AllowedTransitions =
        new Dictionary<AchPaymentStatus, AchPaymentStatus[]>
        {
            [AchPaymentStatus.Pending] =
            [
                AchPaymentStatus.Batched,
                AchPaymentStatus.Canceled,
                AchPaymentStatus.Failed
            ],
            [AchPaymentStatus.Batched] =
            [
                AchPaymentStatus.FileGenerated,
                AchPaymentStatus.Failed
            ],
            [AchPaymentStatus.FileGenerated] =
            [
                AchPaymentStatus.Transmitted,
                AchPaymentStatus.Failed
            ],
            [AchPaymentStatus.Transmitted] =
            [
                AchPaymentStatus.Settled,
                AchPaymentStatus.Returned,
                AchPaymentStatus.Failed
            ],
            [AchPaymentStatus.Settled] =
            [
                AchPaymentStatus.Returned
            ],
            [AchPaymentStatus.Returned] = [],
            [AchPaymentStatus.Canceled] = [],
            [AchPaymentStatus.Failed] = []
        }.ToFrozenDictionary();

    public bool CanTransition(AchPaymentStatus fromStatus, AchPaymentStatus toStatus)
    {
        if (!AllowedTransitions.TryGetValue(fromStatus, out AchPaymentStatus[]? allowed))
        {
            return false;
        }

        return allowed.Contains(toStatus);
    }

    public IReadOnlyCollection<AchPaymentStatus> GetAllowedTransitions(AchPaymentStatus fromStatus)
    {
        return AllowedTransitions.TryGetValue(fromStatus, out AchPaymentStatus[]? allowed)
            ? allowed
            : [];
    }
}
