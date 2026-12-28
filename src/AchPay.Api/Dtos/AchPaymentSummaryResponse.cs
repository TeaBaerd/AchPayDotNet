namespace AchPay.Api.Dtos;

public sealed record AchPaymentSummaryResponse(
    Guid Id,
    string IdempotencyKey,
    Guid AchBatchHeaderTemplateId,
    Guid AccountTokenId,
    string Direction,
    string EntryType,
    string TransactionCode,
    long AmountCents,
    bool SameDay,
    DateOnly EffectiveEntryDate,
    string? IndividualIdentificationNumber,
    string IndividualName,
    string? DiscretionaryData,
    int AddendaCount,
    string Status,
    DateTimeOffset? CanceledAtUtc,
    string? CancellationReason,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
