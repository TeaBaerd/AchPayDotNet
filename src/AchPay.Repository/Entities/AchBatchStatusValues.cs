using AchPay.Abstractions.Files;

namespace AchPay.Repository.Entities;

internal static class AchBatchStatusValues
{
    public const string Batched = "BATCHED";
    public const string FileGenerated = "FILE_GENERATED";
    public const string Transmitted = "TRANSMITTED";
    public const string Settled = "SETTLED";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchBatchStatus status)
    {
        return status switch
        {
            AchBatchStatus.Batched => Batched,
            AchBatchStatus.FileGenerated => FileGenerated,
            AchBatchStatus.Transmitted => Transmitted,
            AchBatchStatus.Settled => Settled,
            AchBatchStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported ACH batch status.")
        };
    }

    public static AchBatchStatus FromStorageValue(string value)
    {
        return value switch
        {
            Batched => AchBatchStatus.Batched,
            FileGenerated => AchBatchStatus.FileGenerated,
            Transmitted => AchBatchStatus.Transmitted,
            Settled => AchBatchStatus.Settled,
            Failed => AchBatchStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported ACH batch status in database.")
        };
    }
}
