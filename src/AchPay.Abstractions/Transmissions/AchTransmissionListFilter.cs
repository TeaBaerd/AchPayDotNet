namespace AchPay.Abstractions.Transmissions;

public sealed record AchTransmissionListFilter(
    Guid? AchGeneratedFileId = null,
    Guid? AchDispatchRunId = null,
    AchTransmissionStatus? Status = null,
    string? TransportType = null);
