namespace AchPay.Abstractions.Inbound;

public sealed record AchReturnListFilter(
    Guid? AchInboundFileId,
    Guid? AchPaymentId,
    string? ReturnReasonCode,
    AchReturnCategory? ReturnCategory,
    AchReturnStatus? Status,
    AchInboundMatchStatus? MatchStatus);
