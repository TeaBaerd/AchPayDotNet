namespace AchPay.Abstractions.Inbound;

public sealed record AchSettlementListFilter(
    Guid? AchInboundFileId,
    Guid? AchGeneratedFileId,
    Guid? AchBatchId,
    Guid? AchPaymentId,
    AchInboundMatchStatus? MatchStatus,
    DateOnly? SettlementDateFrom,
    DateOnly? SettlementDateTo);
