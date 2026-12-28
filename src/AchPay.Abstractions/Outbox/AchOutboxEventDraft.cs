namespace AchPay.Abstractions.Outbox;

public sealed record AchOutboxEventDraft(
    Guid Id,
    string ClientId,
    string EventType,
    string AggregateType,
    Guid AggregateId,
    string IdempotencyKey,
    string PayloadJson,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
