namespace AchPay.Api.Dtos;

public sealed record AchFileTraceMappingResponse(
    Guid Id,
    Guid AchGeneratedFileId,
    Guid AchBatchId,
    Guid AchPaymentId,
    string TraceNumber,
    int BatchNumber,
    int EntrySequenceNumber,
    string TransactionCode,
    string Direction,
    long AmountCents,
    DateOnly EffectiveEntryDate,
    int AddendaCount,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
