namespace AchPay.Abstractions.Payments;

public interface IAchPaymentStateMachine
{
    bool CanTransition(AchPaymentStatus fromStatus, AchPaymentStatus toStatus);

    IReadOnlyCollection<AchPaymentStatus> GetAllowedTransitions(AchPaymentStatus fromStatus);
}
