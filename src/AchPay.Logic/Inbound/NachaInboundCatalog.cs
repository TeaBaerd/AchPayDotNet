using System.Collections.Frozen;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Inbound;
using AchPay.Logic.Validation;

namespace AchPay.Logic.Inbound;

internal static class NachaInboundCatalog
{
    private static readonly FrozenSet<string> ValidReturnCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "R01", "R02", "R03", "R04", "R05", "R06", "R07", "R08", "R09", "R10",
        "R11", "R12", "R13", "R14", "R15", "R16", "R17", "R18", "R19", "R20",
        "R21", "R22", "R23", "R24", "R25", "R26", "R27", "R28", "R29", "R30",
        "R31", "R32", "R33", "R34", "R35", "R36", "R37", "R38", "R39", "R40",
        "R41", "R42", "R43", "R44", "R45", "R46", "R47", "R50", "R51", "R52",
        "R53", "R61", "R62", "R67", "R68", "R69", "R70", "R71", "R72", "R73",
        "R74", "R75", "R76", "R77", "R80", "R81", "R82", "R83", "R84", "R85"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> UnauthorizedReturnCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "R05", "R07", "R10", "R11", "R29", "R51"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ReinitiationBlockedReturnCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "R02", "R03", "R04"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ValidNocCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "C01", "C02", "C03", "C04", "C05", "C06", "C07",
        "C08", "C09", "C10", "C11", "C12", "C13"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> HoldTriggeringNocCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "C01", "C02", "C03", "C04", "C05", "C06", "C07"
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool TryGetReturnCodeInfo(
        string? code,
        out AchReturnCategory category,
        out AchComplianceHoldType? holdType,
        out bool blocksDebits,
        out bool blocksCredits)
    {
        category = AchReturnCategory.Other;
        holdType = null;
        blocksDebits = false;
        blocksCredits = false;

        if (string.IsNullOrEmpty(code) || code.Length != 3 || !ValidReturnCodes.Contains(code))
        {
            return false;
        }

        if (UnauthorizedReturnCodes.Contains(code))
        {
            category = AchReturnCategory.Unauthorized;
            holdType = AchComplianceHoldType.UnauthorizedReturn;
            blocksDebits = true;
            blocksCredits = false;
            return true;
        }

        if (string.Equals(code, "R08", StringComparison.Ordinal))
        {
            category = AchReturnCategory.Other;
            holdType = AchComplianceHoldType.StopPayment;
            blocksDebits = true;
            blocksCredits = false;
            return true;
        }

        if (ReinitiationBlockedReturnCodes.Contains(code))
        {
            category = AchReturnCategory.Administrative;
            holdType = AchComplianceHoldType.ReinitiationBlocked;
            blocksDebits = true;
            blocksCredits = true;
            return true;
        }

        return true;
    }

    public static bool IsValidNocChangeCode(string? code)
    {
        return !string.IsNullOrEmpty(code) && code.Length == 3 && ValidNocCodes.Contains(code);
    }

    public static bool IsHoldTriggeringNocCode(string? code)
    {
        return !string.IsNullOrEmpty(code) && code.Length == 3 && HoldTriggeringNocCodes.Contains(code);
    }

    public static bool TryParseNocCorrectedData(
        string changeCode,
        string rawCorrectedData,
        out ParsedNocCorrectedData? parsed,
        out string? errorCode)
    {
        parsed = null;
        errorCode = null;

        if (!IsValidNocChangeCode(changeCode))
        {
            errorCode = "INVALID_NOC_CHANGE_CODE";
            return false;
        }

        if (rawCorrectedData.Length != 29 || !NachaFieldValidator.IsPrintableAscii(rawCorrectedData))
        {
            errorCode = "INVALID_NOC_CORRECTED_DATA";
            return false;
        }

        switch (changeCode)
        {
            case "C01":
            {
                string accountNumber = rawCorrectedData[..17].Trim();
                if (!NachaFieldValidator.IsValidAccountNumber(accountNumber))
                {
                    errorCode = "INVALID_NOC_ACCOUNT_NUMBER";
                    return false;
                }

                string masked = MaskAccountNumber(accountNumber);
                parsed = new ParsedNocCorrectedData(
                    AccountNumber: accountNumber,
                    RoutingNumber: null,
                    AccountType: null,
                    TransactionCode: null,
                    AccountHolderName: null,
                    MaskedAccountNumber: masked,
                    MaskedSummary: $"ACCOUNT={masked}");
                return true;
            }

            case "C02":
            {
                string routingNumber = rawCorrectedData[..9];
                if (!NachaFieldValidator.IsValidAbaRoutingNumber(routingNumber))
                {
                    errorCode = "INVALID_NOC_ROUTING_NUMBER";
                    return false;
                }

                parsed = new ParsedNocCorrectedData(
                    AccountNumber: null,
                    RoutingNumber: routingNumber,
                    AccountType: null,
                    TransactionCode: null,
                    AccountHolderName: null,
                    MaskedAccountNumber: null,
                    MaskedSummary: $"ROUTING={routingNumber}");
                return true;
            }

            case "C03":
            {
                string routingNumber = rawCorrectedData[..9];
                string spacer = rawCorrectedData.Substring(9, 3);
                string accountNumber = rawCorrectedData.Substring(12, 17).Trim();

                if (!NachaFieldValidator.IsValidAbaRoutingNumber(routingNumber)
                    || !string.Equals(spacer, "   ", StringComparison.Ordinal)
                    || !NachaFieldValidator.IsValidAccountNumber(accountNumber))
                {
                    errorCode = "INVALID_NOC_ROUTING_OR_ACCOUNT";
                    return false;
                }

                string masked = MaskAccountNumber(accountNumber);
                parsed = new ParsedNocCorrectedData(
                    AccountNumber: accountNumber,
                    RoutingNumber: routingNumber,
                    AccountType: null,
                    TransactionCode: null,
                    AccountHolderName: null,
                    MaskedAccountNumber: masked,
                    MaskedSummary: $"ROUTING={routingNumber}, ACCOUNT={masked}");
                return true;
            }

            case "C04":
            {
                string holderName = rawCorrectedData[..22].Trim();
                if (holderName.Length == 0 || !NachaFieldValidator.IsPrintableAscii(holderName))
                {
                    errorCode = "INVALID_NOC_ACCOUNT_HOLDER_NAME";
                    return false;
                }

                parsed = new ParsedNocCorrectedData(
                    AccountNumber: null,
                    RoutingNumber: null,
                    AccountType: null,
                    TransactionCode: null,
                    AccountHolderName: holderName,
                    MaskedAccountNumber: null,
                    MaskedSummary: "NAME_CORRECTION");
                return true;
            }

            case "C05":
            {
                string transactionCode = rawCorrectedData[..2];
                if (!TryMapTransactionCodeToAccountType(transactionCode, out AccountType accountType))
                {
                    errorCode = "INVALID_NOC_TRANSACTION_CODE";
                    return false;
                }

                string accountTypeText = accountType == AccountType.Checking ? "CHECKING" : "SAVINGS";
                parsed = new ParsedNocCorrectedData(
                    AccountNumber: null,
                    RoutingNumber: null,
                    AccountType: accountType,
                    TransactionCode: transactionCode,
                    AccountHolderName: null,
                    MaskedAccountNumber: null,
                    MaskedSummary: $"TRANSACTION_CODE={transactionCode}, ACCOUNT_TYPE={accountTypeText}");
                return true;
            }

            case "C06":
            {
                string accountNumber = rawCorrectedData[..17].Trim();
                string spacer = rawCorrectedData.Substring(17, 3);
                string transactionCode = rawCorrectedData.Substring(20, 2);

                if (!NachaFieldValidator.IsValidAccountNumber(accountNumber)
                    || !string.Equals(spacer, "   ", StringComparison.Ordinal)
                    || !TryMapTransactionCodeToAccountType(transactionCode, out AccountType accountType))
                {
                    errorCode = "INVALID_NOC_ACCOUNT_OR_TX_CODE";
                    return false;
                }

                string masked = MaskAccountNumber(accountNumber);
                string accountTypeText = accountType == AccountType.Checking ? "CHECKING" : "SAVINGS";
                parsed = new ParsedNocCorrectedData(
                    AccountNumber: accountNumber,
                    RoutingNumber: null,
                    AccountType: accountType,
                    TransactionCode: transactionCode,
                    AccountHolderName: null,
                    MaskedAccountNumber: masked,
                    MaskedSummary: $"ACCOUNT={masked}, TRANSACTION_CODE={transactionCode}, ACCOUNT_TYPE={accountTypeText}");
                return true;
            }

            case "C07":
            {
                string routingNumber = rawCorrectedData[..9];
                string accountNumber = rawCorrectedData.Substring(9, 17).Trim();
                string transactionCode = rawCorrectedData.Substring(26, 2);

                if (!NachaFieldValidator.IsValidAbaRoutingNumber(routingNumber)
                    || !NachaFieldValidator.IsValidAccountNumber(accountNumber)
                    || !TryMapTransactionCodeToAccountType(transactionCode, out AccountType accountType))
                {
                    errorCode = "INVALID_NOC_ROUTING_ACCOUNT_OR_TX_CODE";
                    return false;
                }

                string masked = MaskAccountNumber(accountNumber);
                string accountTypeText = accountType == AccountType.Checking ? "CHECKING" : "SAVINGS";
                parsed = new ParsedNocCorrectedData(
                    AccountNumber: accountNumber,
                    RoutingNumber: routingNumber,
                    AccountType: accountType,
                    TransactionCode: transactionCode,
                    AccountHolderName: null,
                    MaskedAccountNumber: masked,
                    MaskedSummary: $"ROUTING={routingNumber}, ACCOUNT={masked}, TRANSACTION_CODE={transactionCode}, ACCOUNT_TYPE={accountTypeText}");
                return true;
            }

            case "C08":
            case "C09":
            case "C10":
            case "C11":
            case "C12":
            {
                if (string.IsNullOrWhiteSpace(rawCorrectedData))
                {
                    errorCode = "INVALID_NOC_CORRECTED_DATA";
                    return false;
                }

                string summary = changeCode switch
                {
                    "C08" => "FOREIGN_RECEIVING_DFI_CORRECTION",
                    "C09" => "INDIVIDUAL_ID_CORRECTION",
                    "C10" => "COMPANY_NAME_CORRECTION",
                    "C11" => "COMPANY_IDENTIFICATION_CORRECTION",
                    _ => "COMPANY_NAME_AND_ID_CORRECTION"
                };

                parsed = new ParsedNocCorrectedData(null, null, null, null, null, null, summary);
                return true;
            }

            case "C13":
            {
                parsed = new ParsedNocCorrectedData(null, null, null, null, null, null, "ADDENDA_FORMAT_CORRECTION");
                return true;
            }

            default:
                errorCode = "INVALID_NOC_CHANGE_CODE";
                return false;
        }
    }

    public static bool TryMapTransactionCodeToAccountType(string transactionCode, out AccountType accountType)
    {
        switch (transactionCode)
        {
            case "22":
            case "23":
            case "27":
            case "28":
                accountType = AccountType.Checking;
                return true;
            case "32":
            case "33":
            case "37":
            case "38":
                accountType = AccountType.Savings;
                return true;
            default:
                accountType = default;
                return false;
        }
    }

    public static string MaskAccountNumber(string accountNumber)
    {
        if (string.IsNullOrEmpty(accountNumber) || accountNumber.Length <= 4)
        {
            return "****";
        }

        return $"****{accountNumber[^4..]}";
    }
}

internal sealed record ParsedNocCorrectedData(
    string? AccountNumber,
    string? RoutingNumber,
    AccountType? AccountType,
    string? TransactionCode,
    string? AccountHolderName,
    string? MaskedAccountNumber,
    string MaskedSummary);
