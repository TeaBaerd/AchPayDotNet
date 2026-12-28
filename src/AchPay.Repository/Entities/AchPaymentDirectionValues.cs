using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal static class AchPaymentDirectionValues
{
    public const string Debit = "DEBIT";
    public const string Credit = "CREDIT";

    public static string ToStorageValue(AchPaymentDirection direction)
    {
        return direction switch
        {
            AchPaymentDirection.Debit => Debit,
            AchPaymentDirection.Credit => Credit,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unsupported payment direction.")
        };
    }

    public static AchPaymentDirection FromStorageValue(string value)
    {
        return value switch
        {
            Debit => AchPaymentDirection.Debit,
            Credit => AchPaymentDirection.Credit,
            _ => throw new InvalidOperationException("Unsupported payment direction value in storage.")
        };
    }
}
