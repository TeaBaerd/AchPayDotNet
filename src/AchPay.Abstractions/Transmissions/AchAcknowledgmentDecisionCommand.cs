using AchPay.Abstractions.Outbox;

namespace AchPay.Abstractions.Transmissions;

public sealed record AchAcknowledgmentDecisionCommand(
    bool Accepted,
    string? OdfiReferenceId,
    string? AcknowledgmentCode,
    string? ErrorCode,
    string? ErrorMessage,
    string Actor,
    string CascadeReason,
    DateTimeOffset OccurredAtUtc,
    IReadOnlyList<AchOutboxEventDraft> FileOutboxEvents,
    Func<Guid, string, Guid, string, DateTimeOffset, AchOutboxEventDraft>? PaymentOutboxEventFactory);
