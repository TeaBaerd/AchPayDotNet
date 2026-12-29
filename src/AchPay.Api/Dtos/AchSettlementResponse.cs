namespace AchPay.Api.Dtos;

public sealed record AchSettlementResponse(
    Guid Id,
    Guid? AchInboundFileId,
    Guid? AchPaymentId,
    Guid? AchBatchId,
    Guid? AchGeneratedFileId,
    string TraceNumber,
    long AmountCents,
    DateOnly SettlementDate,
    string Source,
    string? OdfiReferenceId,
    string MatchStatus,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
