using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Inbound;

public sealed record PreparedInboundReturnCommand(
    Guid Id,
    string OriginalTraceNumber,
    string ReturnTraceNumber,
    string ReturnReasonCode,
    AchReturnCategory ReturnCategory,
    string TransactionCode,
    AchPaymentDirection PaymentDirection,
    long AmountCents,
    DateOnly? DateOfDeath,
    string OriginalRdfiIdentification,
    string? AddendaInformation,
    AchComplianceHoldType? HoldType,
    bool HoldBlocksDebits,
    bool HoldBlocksCredits);
