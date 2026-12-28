using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Payments;

namespace AchPay.Logic.Payments;

internal static class AchPaymentTransactionCodeResolver
{
    public static bool IsCompatibleWithServiceClass(string serviceClassCode, AchPaymentDirection direction)
    {
        return serviceClassCode switch
        {
            "200" => true,
            "220" => direction == AchPaymentDirection.Credit,
            "225" => direction == AchPaymentDirection.Debit,
            _ => false
        };
    }

    public static string DeriveTransactionCode(
        AccountType accountType,
        AchPaymentDirection direction,
        AchEntryType entryType)
    {
        return (accountType, direction, entryType) switch
        {
            (AccountType.Checking, AchPaymentDirection.Credit, AchEntryType.Live) => "22",
            (AccountType.Checking, AchPaymentDirection.Credit, AchEntryType.Prenote) => "23",
            (AccountType.Checking, AchPaymentDirection.Debit, AchEntryType.Live) => "27",
            (AccountType.Checking, AchPaymentDirection.Debit, AchEntryType.Prenote) => "28",
            (AccountType.Savings, AchPaymentDirection.Credit, AchEntryType.Live) => "32",
            (AccountType.Savings, AchPaymentDirection.Credit, AchEntryType.Prenote) => "33",
            (AccountType.Savings, AchPaymentDirection.Debit, AchEntryType.Live) => "37",
            (AccountType.Savings, AchPaymentDirection.Debit, AchEntryType.Prenote) => "38",
            _ => throw new InvalidOperationException("Unsupported account type, direction, or entry type combination.")
        };
    }
}
