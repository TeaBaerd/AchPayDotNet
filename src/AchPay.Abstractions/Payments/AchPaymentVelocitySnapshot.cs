using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentVelocitySnapshot(
    AchVelocityLimitRecord? CustomLimit,
    long BatchPendingDirectionCents,
    long DailyDirectionTotalCents,
    int DailyPaymentCount,
    Guid? DuplicateOfPaymentId);
