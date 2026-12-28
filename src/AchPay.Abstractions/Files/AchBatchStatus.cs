namespace AchPay.Abstractions.Files;

public enum AchBatchStatus
{
    Batched,
    FileGenerated,
    Transmitted,
    Settled,
    Failed
}
