using AchPay.Abstractions.Files;

namespace AchPay.Repository.Entities;

internal static class AchFileStatusValues
{
    public const string Generated = "GENERATED";
    public const string Transmitting = "TRANSMITTING";
    public const string Transmitted = "TRANSMITTED";
    public const string Acknowledged = "ACKNOWLEDGED";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchFileStatus status)
    {
        return status switch
        {
            AchFileStatus.Generated => Generated,
            AchFileStatus.Transmitting => Transmitting,
            AchFileStatus.Transmitted => Transmitted,
            AchFileStatus.Acknowledged => Acknowledged,
            AchFileStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported ACH file status.")
        };
    }

    public static AchFileStatus FromStorageValue(string value)
    {
        return value switch
        {
            Generated => AchFileStatus.Generated,
            Transmitting => AchFileStatus.Transmitting,
            Transmitted => AchFileStatus.Transmitted,
            Acknowledged => AchFileStatus.Acknowledged,
            Failed => AchFileStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported ACH file status in database.")
        };
    }
}
