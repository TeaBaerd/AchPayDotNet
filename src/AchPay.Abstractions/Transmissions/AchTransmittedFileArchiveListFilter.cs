namespace AchPay.Abstractions.Transmissions;

public sealed record AchTransmittedFileArchiveListFilter(
    Guid? AchGeneratedFileId = null,
    Guid? AchFileTransmissionId = null);
