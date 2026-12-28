using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchComplianceHoldStatusValues
{
    public const string Active = "ACTIVE";
    public const string Released = "RELEASED";

    public static string ToStorageValue(AchComplianceHoldStatus value)
    {
        return value switch
        {
            AchComplianceHoldStatus.Active => Active,
            AchComplianceHoldStatus.Released => Released,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported compliance hold status.")
        };
    }

    public static AchComplianceHoldStatus FromStorageValue(string value)
    {
        return value switch
        {
            Active => AchComplianceHoldStatus.Active,
            Released => AchComplianceHoldStatus.Released,
            _ => throw new InvalidOperationException("Unsupported compliance hold status in database.")
        };
    }
}
