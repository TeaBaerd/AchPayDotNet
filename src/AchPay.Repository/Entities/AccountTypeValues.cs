using AchPay.Abstractions.AccountTokens;

namespace AchPay.Repository.Entities;

internal static class AccountTypeValues
{
    public const string Checking = "CHECKING";
    public const string Savings = "SAVINGS";

    public static string ToStorageValue(AccountType accountType)
    {
        return accountType switch
        {
            AccountType.Checking => Checking,
            AccountType.Savings => Savings,
            _ => throw new ArgumentOutOfRangeException(nameof(accountType), "Unsupported account type.")
        };
    }

    public static AccountType FromStorageValue(string value)
    {
        return value switch
        {
            Checking => AccountType.Checking,
            Savings => AccountType.Savings,
            _ => throw new InvalidOperationException("Persisted account type value is unsupported.")
        };
    }

    public static AccountType? FromOptionalStorageValue(string? value)
    {
        return value is null ? null : FromStorageValue(value);
    }
}
