namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentCreationResult(
    AchPaymentCreationOutcome Outcome,
    AchPaymentRecord? Payment);
