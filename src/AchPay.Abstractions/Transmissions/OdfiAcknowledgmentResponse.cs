namespace AchPay.Abstractions.Transmissions;

public sealed record OdfiAcknowledgmentResponse(
    OdfiAcknowledgmentStatus Status,
    string? OdfiReferenceId,
    string? AcknowledgmentCode,
    string? Message,
    DateTimeOffset CheckedAtUtc);
