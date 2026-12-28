namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentSummaryRecord(
    Guid Id,
    string IdempotencyKey,
    Guid AchBatchHeaderTemplateId,
    Guid AccountTokenId,
    AchPaymentDirection Direction,
    AchEntryType EntryType,
    string TransactionCode,
    long AmountCents,
    bool SameDay,
    DateOnly EffectiveEntryDate,
    string? IndividualIdentificationNumber,
    string IndividualName,
    string? DiscretionaryData,
    int AddendaCount,
    AchPaymentStatus Status,
    DateTimeOffset? CanceledAtUtc,
    string? CancellationReason,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
