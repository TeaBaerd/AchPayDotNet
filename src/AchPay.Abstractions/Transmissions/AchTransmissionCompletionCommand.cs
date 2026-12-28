using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;

namespace AchPay.Abstractions.Transmissions;

public sealed record AchTransmissionCompletionCommand(
    Guid TransmissionId,
    Guid FileId,
    AchTransmissionStatus FinalTransmissionStatus,
    AchFileStatus FinalFileStatus,
    string? OdfiReferenceId,
    string? AcknowledgmentCode,
    int? HttpStatusCode,
    string? ErrorCode,
    string? ErrorMessage,
    DateTimeOffset? AcknowledgedAtUtc,
    DateTimeOffset? NextRetryAtUtc,
    DateTimeOffset CompletedAtUtc,
    string Actor,
    string CascadeReason,
    AchTransmittedFileArchiveRecord? ArchiveRecord,
    IReadOnlyList<AchOutboxEventDraft> FileOutboxEvents,
    Func<Guid, string, Guid, string, DateTimeOffset, AchOutboxEventDraft>? PaymentOutboxEventFactory);
