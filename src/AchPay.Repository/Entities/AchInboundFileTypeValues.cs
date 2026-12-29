using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchInboundFileTypeValues
{
    public const string Return = "RETURN";
    public const string Noc = "NOC";
    public const string Settlement = "SETTLEMENT";
    public const string Mixed = "MIXED";
    public const string Unknown = "UNKNOWN";

    public static string ToStorageValue(AchInboundFileType value)
    {
        return value switch
        {
            AchInboundFileType.Return => Return,
            AchInboundFileType.Noc => Noc,
            AchInboundFileType.Settlement => Settlement,
            AchInboundFileType.Mixed => Mixed,
            AchInboundFileType.Unknown => Unknown,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported inbound file type.")
        };
    }

    public static AchInboundFileType FromStorageValue(string value)
    {
        return value switch
        {
            Return => AchInboundFileType.Return,
            Noc => AchInboundFileType.Noc,
            Settlement => AchInboundFileType.Settlement,
            Mixed => AchInboundFileType.Mixed,
            Unknown => AchInboundFileType.Unknown,
            _ => throw new InvalidOperationException("Unsupported inbound file type in database.")
        };
    }
}
