namespace AchPay.Abstractions.Files;

public sealed record AchGeneratedFileDetailRecord(
    AchGeneratedFileRecord File,
    IReadOnlyList<AchBatchRecord> Batches);
