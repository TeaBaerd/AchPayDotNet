using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchInboundMatchStatusValues
{
    public const string Matched = "MATCHED";
    public const string Unmatched = "UNMATCHED";
    public const string InvalidPaymentState = "INVALID_PAYMENT_STATE";
    public const string AlreadyProcessed = "ALREADY_PROCESSED";

    public static string ToStorageValue(AchInboundMatchStatus value)
    {
        return value switch
        {
            AchInboundMatchStatus.Matched => Matched,
            AchInboundMatchStatus.Unmatched => Unmatched,
            AchInboundMatchStatus.InvalidPaymentState => InvalidPaymentState,
            AchInboundMatchStatus.AlreadyProcessed => AlreadyProcessed,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported inbound match status.")
        };
    }

    public static AchInboundMatchStatus FromStorageValue(string value)
    {
        return value switch
        {
            Matched => AchInboundMatchStatus.Matched,
            Unmatched => AchInboundMatchStatus.Unmatched,
            InvalidPaymentState => AchInboundMatchStatus.InvalidPaymentState,
            AlreadyProcessed => AchInboundMatchStatus.AlreadyProcessed,
            _ => throw new InvalidOperationException("Unsupported inbound match status in database.")
        };
    }
}
