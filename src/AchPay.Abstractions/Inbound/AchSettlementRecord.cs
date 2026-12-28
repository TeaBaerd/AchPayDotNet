namespace AchPay.Abstractions.Inbound;

public sealed record AchSettlementRecord(
    Guid Id,
    Guid? AchInboundFileId,
    Guid? AchPaymentId,
    Guid? AchBatchId,
    Guid? AchGeneratedFileId,
    string TraceNumber,
    long AmountCents,
    DateOnly SettlementDate,
    AchSettlementSource Source,
    string? OdfiReferenceId,
    AchInboundMatchStatus MatchStatus,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
