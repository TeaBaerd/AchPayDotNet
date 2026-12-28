namespace AchPay.Abstractions.Transmissions;

public sealed record AcknowledgeAchTransmissionInput(
    bool Accepted,
    string? OdfiReferenceId = null,
    string? AcknowledgmentCode = null,
    string? Reason = null);
