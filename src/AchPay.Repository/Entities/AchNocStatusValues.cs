using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchNocStatusValues
{
    public const string Pending = "PENDING";
    public const string Applied = "APPLIED";
    public const string Dismissed = "DISMISSED";

    public static string ToStorageValue(AchNocStatus value)
    {
        return value switch
        {
            AchNocStatus.Pending => Pending,
            AchNocStatus.Applied => Applied,
            AchNocStatus.Dismissed => Dismissed,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported NOC status.")
        };
    }

    public static AchNocStatus FromStorageValue(string value)
    {
        return value switch
        {
            Pending => AchNocStatus.Pending,
            Applied => AchNocStatus.Applied,
            Dismissed => AchNocStatus.Dismissed,
            _ => throw new InvalidOperationException("Unsupported NOC status in database.")
        };
    }
}
