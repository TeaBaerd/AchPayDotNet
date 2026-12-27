using AchPay.Abstractions.AccountTokens;

namespace AchPay.Logic.Validation;

internal static class NachaFieldValidator
{
    public static bool IsValidAbaRoutingNumber(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != AccountTokenLimits.RoutingNumberLength)
        {
            return false;
        }

        if (string.Equals(value, "000000000", StringComparison.Ordinal))
        {
            return false;
        }

        int checksum = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < '0' || c > '9')
            {
                return false;
            }

            int digit = c - '0';
            int weight = (i % 3) switch
            {
                0 => 3,
                1 => 7,
                _ => 1
            };
            checksum += digit * weight;
        }

        return checksum % 10 == 0;
    }

    public static bool IsValidAccountNumber(string? value)
    {
        if (string.IsNullOrEmpty(value)
            || value.Length < AccountTokenLimits.MinAccountNumberLength
            || value.Length > AccountTokenLimits.MaxAccountNumberLength)
        {
            return false;
        }

        bool hasAlphanumeric = false;
        foreach (char c in value)
        {
            bool isAsciiLetter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
            bool isAsciiDigit = c >= '0' && c <= '9';
            if (isAsciiLetter || isAsciiDigit)
            {
                hasAlphanumeric = true;
                continue;
            }

            if (c != '-')
            {
                return false;
            }
        }

        return hasAlphanumeric;
    }

    public static bool IsPrintableAscii(string value)
    {
        foreach (char c in value)
        {
            if (c < 0x20 || c > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidImmediateDestination(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 10)
        {
            return false;
        }

        return value[0] == ' ' && IsValidAbaRoutingNumber(value[1..]);
    }

    public static bool IsValidImmediateOrigin(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 10)
        {
            return false;
        }

        if (value[0] != ' ' && (value[0] < '0' || value[0] > '9'))
        {
            return false;
        }

        for (int i = 1; i < value.Length; i++)
        {
            if (value[i] < '0' || value[i] > '9')
            {
                return false;
            }
        }

        return !string.Equals(value, " 000000000", StringComparison.Ordinal)
            && !string.Equals(value, "0000000000", StringComparison.Ordinal);
    }

    public static bool IsValidOriginatingDfiIdentification(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 8)
        {
            return false;
        }

        if (string.Equals(value, "00000000", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }

    public static bool TryParseAccountType(string? value, out AccountType accountType)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            accountType = default;
            return false;
        }

        string normalized = value.Trim();
        if (string.Equals(normalized, "CHECKING", StringComparison.OrdinalIgnoreCase))
        {
            accountType = AccountType.Checking;
            return true;
        }

        if (string.Equals(normalized, "SAVINGS", StringComparison.OrdinalIgnoreCase))
        {
            accountType = AccountType.Savings;
            return true;
        }

        accountType = default;
        return false;
    }
}
