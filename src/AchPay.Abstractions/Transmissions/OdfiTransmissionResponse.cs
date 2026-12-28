namespace AchPay.Abstractions.Transmissions;

public sealed record OdfiTransmissionResponse(
    OdfiTransmissionOutcome Outcome,
    string? OdfiReferenceId,
    string? AcknowledgmentCode,
    string? Message,
    int? HttpStatusCode,
    bool IsRetryable,
    DateTimeOffset OccurredAtUtc);
