using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Files;

public sealed record AchFileTraceMappingRecord(
    Guid Id,
    Guid AchGeneratedFileId,
    Guid AchBatchId,
    Guid AchPaymentId,
    string TraceNumber,
    int BatchNumber,
    int EntrySequenceNumber,
    string TransactionCode,
    AchPaymentDirection Direction,
    long AmountCents,
    DateOnly EffectiveEntryDate,
    int AddendaCount,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
