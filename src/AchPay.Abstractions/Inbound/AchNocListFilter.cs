namespace AchPay.Abstractions.Inbound;

public sealed record AchNocListFilter(
    Guid? AchInboundFileId,
    Guid? AchPaymentId,
    string? ChangeCode,
    AchNocStatus? Status,
    AchInboundMatchStatus? MatchStatus);
