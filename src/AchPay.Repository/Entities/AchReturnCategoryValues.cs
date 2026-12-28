using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchReturnCategoryValues
{
    public const string Unauthorized = "UNAUTHORIZED";
    public const string Administrative = "ADMINISTRATIVE";
    public const string Other = "OTHER";

    public static string ToStorageValue(AchReturnCategory value)
    {
        return value switch
        {
            AchReturnCategory.Unauthorized => Unauthorized,
            AchReturnCategory.Administrative => Administrative,
            AchReturnCategory.Other => Other,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported ACH return category.")
        };
    }

    public static AchReturnCategory FromStorageValue(string value)
    {
        return value switch
        {
            Unauthorized => AchReturnCategory.Unauthorized,
            Administrative => AchReturnCategory.Administrative,
            Other => AchReturnCategory.Other,
            _ => throw new InvalidOperationException("Unsupported ACH return category in database.")
        };
    }
}
