namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentOriginationRequest(
    string ClientId,
    string IdempotencyKey,
    string RequestHash,
    Guid AchBatchHeaderTemplateId,
    Guid AccountTokenId,
    AchPaymentDirection Direction,
    AchEntryType EntryType,
    long AmountCents,
    DateOnly EffectiveEntryDate,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset DailyWindowStartUtc,
    DateTimeOffset DailyWindowEndUtc,
    int DefaultDuplicateWindowHours,
    TimeSpan AdvisoryLockTimeout);
