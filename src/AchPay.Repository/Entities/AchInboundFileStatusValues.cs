using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchInboundFileStatusValues
{
    public const string Processed = "PROCESSED";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchInboundFileStatus value)
    {
        return value switch
        {
            AchInboundFileStatus.Processed => Processed,
            AchInboundFileStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported inbound file status.")
        };
    }

    public static AchInboundFileStatus FromStorageValue(string value)
    {
        return value switch
        {
            Processed => AchInboundFileStatus.Processed,
            Failed => AchInboundFileStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported inbound file status in database.")
        };
    }
}
