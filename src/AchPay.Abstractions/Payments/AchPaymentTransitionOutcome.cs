namespace AchPay.Abstractions.Payments;

public enum AchPaymentTransitionOutcome
{
    Transitioned,
    NotFound,
    StatusMismatch,
    ConcurrencyConflict
}
