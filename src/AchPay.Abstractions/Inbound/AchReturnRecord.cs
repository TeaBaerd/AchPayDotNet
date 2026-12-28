using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Inbound;

public sealed record AchReturnRecord(
    Guid Id,
    Guid AchInboundFileId,
    Guid? AchPaymentId,
    Guid? AccountTokenId,
    Guid? AchBatchId,
    Guid? AchGeneratedFileId,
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
    AchInboundMatchStatus MatchStatus,
    AchReturnStatus Status,
    DateTimeOffset? ResolvedAtUtc,
    string? ResolvedBy,
    string? ResolutionNotes,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
