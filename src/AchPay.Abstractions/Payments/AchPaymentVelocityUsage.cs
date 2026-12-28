namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentVelocityUsage(
    long BatchPendingDirectionCents,
    long DailyDirectionTotalCents,
    int DailyPaymentCount);
