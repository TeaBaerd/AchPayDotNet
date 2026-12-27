using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal static class AchEntryTypeValues
{
    public const string Live = "LIVE";
    public const string Prenote = "PRENOTE";

    public static string ToStorageValue(AchEntryType entryType)
    {
        return entryType switch
        {
            AchEntryType.Live => Live,
            AchEntryType.Prenote => Prenote,
            _ => throw new ArgumentOutOfRangeException(nameof(entryType), entryType, "Unsupported entry type.")
        };
    }

    public static AchEntryType FromStorageValue(string value)
    {
        return value switch
        {
            Live => AchEntryType.Live,
            Prenote => AchEntryType.Prenote,
            _ => throw new InvalidOperationException("Unsupported entry type value in storage.")
        };
    }
}
