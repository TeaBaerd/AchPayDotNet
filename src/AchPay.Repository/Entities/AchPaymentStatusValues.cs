using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal static class AchPaymentStatusValues
{
    public const string Pending = "PENDING";
    public const string Batched = "BATCHED";
    public const string FileGenerated = "FILE_GENERATED";
    public const string Transmitted = "TRANSMITTED";
    public const string Settled = "SETTLED";
    public const string Returned = "RETURNED";
    public const string Canceled = "CANCELED";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchPaymentStatus status)
    {
        return status switch
        {
            AchPaymentStatus.Pending => Pending,
            AchPaymentStatus.Batched => Batched,
            AchPaymentStatus.FileGenerated => FileGenerated,
            AchPaymentStatus.Transmitted => Transmitted,
            AchPaymentStatus.Settled => Settled,
            AchPaymentStatus.Returned => Returned,
            AchPaymentStatus.Canceled => Canceled,
            AchPaymentStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported payment status.")
        };
    }

    public static AchPaymentStatus FromStorageValue(string value)
    {
        return value switch
        {
            Pending => AchPaymentStatus.Pending,
            Batched => AchPaymentStatus.Batched,
            FileGenerated => AchPaymentStatus.FileGenerated,
            Transmitted => AchPaymentStatus.Transmitted,
            Settled => AchPaymentStatus.Settled,
            Returned => AchPaymentStatus.Returned,
            Canceled => AchPaymentStatus.Canceled,
            Failed => AchPaymentStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported payment status value in storage.")
        };
    }
}
