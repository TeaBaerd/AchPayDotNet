namespace AchPay.Abstractions.Payments;

public sealed record CreateAchPaymentResult(
    CreateAchPaymentOutcome Outcome,
    AchPaymentRecord Payment);
