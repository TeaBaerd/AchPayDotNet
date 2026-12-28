namespace AchPay.Abstractions.Transmissions;

public sealed record OdfiAcknowledgmentPollRequest(
    Guid FileId,
    Guid TransmissionId,
    string FileName,
    string? OdfiReferenceId);
