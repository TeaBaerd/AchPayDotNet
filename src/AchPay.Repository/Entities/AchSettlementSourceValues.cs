using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchSettlementSourceValues
{
    public const string InboundFile = "INBOUND_FILE";
    public const string ManualConfirmation = "MANUAL_CONFIRMATION";

    public static string ToStorageValue(AchSettlementSource value)
    {
        return value switch
        {
            AchSettlementSource.InboundFile => InboundFile,
            AchSettlementSource.ManualConfirmation => ManualConfirmation,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported settlement source.")
        };
    }

    public static AchSettlementSource FromStorageValue(string value)
    {
        return value switch
        {
            InboundFile => AchSettlementSource.InboundFile,
            ManualConfirmation => AchSettlementSource.ManualConfirmation,
            _ => throw new InvalidOperationException("Unsupported settlement source in database.")
        };
    }
}
