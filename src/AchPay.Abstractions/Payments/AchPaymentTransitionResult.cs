namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentTransitionResult(
    AchPaymentTransitionOutcome Outcome,
    AchPaymentRecord? Payment,
    AchPaymentStatus? ActualStatus);
