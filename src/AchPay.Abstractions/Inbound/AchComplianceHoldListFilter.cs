namespace AchPay.Abstractions.Inbound;

public sealed record AchComplianceHoldListFilter(
    AchComplianceHoldType? HoldType,
    AchComplianceHoldStatus? Status);
