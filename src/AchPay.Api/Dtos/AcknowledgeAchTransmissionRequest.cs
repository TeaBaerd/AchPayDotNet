namespace AchPay.Api.Dtos;

public sealed record AcknowledgeAchTransmissionRequest(
    bool Accepted,
    string? OdfiReferenceId = null,
    string? AcknowledgmentCode = null,
    string? Reason = null);
