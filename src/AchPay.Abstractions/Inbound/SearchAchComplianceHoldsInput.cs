namespace AchPay.Abstractions.Inbound;

public sealed record SearchAchComplianceHoldsInput(
    Guid AccountTokenId,
    AchComplianceHoldType? HoldType,
    AchComplianceHoldStatus? Status);
