using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchReturnStatusValues
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";

    public static string ToStorageValue(AchReturnStatus value)
    {
        return value switch
        {
            AchReturnStatus.Open => Open,
            AchReturnStatus.Resolved => Resolved,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported ACH return status.")
        };
    }

    public static AchReturnStatus FromStorageValue(string value)
    {
        return value switch
        {
            Open => AchReturnStatus.Open,
            Resolved => AchReturnStatus.Resolved,
            _ => throw new InvalidOperationException("Unsupported ACH return status in database.")
        };
    }
}
