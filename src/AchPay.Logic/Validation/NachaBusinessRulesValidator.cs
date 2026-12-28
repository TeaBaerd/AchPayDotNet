using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Logic.Payments;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Validation;

internal sealed class NachaBusinessRulesValidator : INachaBusinessRulesValidator
{
    private const long CheckConversionMaxAmountCents = 2_500_000L; // $25,000.00
    private const long RckMaxAmountCents = 250_000L; // $2,500.00
    private const string RckRequiredEntryDescription = "REDEPCHECK";

    private readonly AchBusinessRulesOptions _options;

    public NachaBusinessRulesValidator(IOptions<AchBusinessRulesOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    public IReadOnlyList<BusinessRuleViolation> ValidateTemplateAsciiAndSec(
        AchBatchHeaderTemplateRecord batchTemplate,
        AchFileHeaderTemplateRecord? fileTemplate = null)
    {
        ArgumentNullException.ThrowIfNull(batchTemplate);

        List<BusinessRuleViolation> violations = [];

        string sec = batchTemplate.StandardEntryClassCode ?? string.Empty;
        if (string.Equals(sec, "IAT", StringComparison.OrdinalIgnoreCase))
        {
            if (!_options.EnableIatOrigination)
            {
                violations.Add(new BusinessRuleViolation(
                    "standardEntryClassCode",
                    "UNSUPPORTED_SEC",
                    "IAT origination is rejected because full IAT Record Type 5 and 710-716 generation is not enabled."));
            }
        }
        else if (!NachaTemplateConstants.SupportedStandardEntryClassCodes.Contains(sec))
        {
            violations.Add(new BusinessRuleViolation(
                "standardEntryClassCode",
                "UNSUPPORTED_SEC",
                "Standard entry class code is unsupported. Use one of: PPD, CCD, WEB, TEL, CTX, ARC, BOC, POP, RCK, CIE."));
        }

        ValidateAscii("companyName", batchTemplate.CompanyName, violations);
        ValidateAscii("companyDiscretionaryData", batchTemplate.CompanyDiscretionaryData, violations);
        ValidateAscii("companyIdentification", batchTemplate.CompanyIdentification, violations);
        ValidateAscii("companyEntryDescription", batchTemplate.CompanyEntryDescription, violations);
        ValidateAscii("companyDescriptiveDate", batchTemplate.CompanyDescriptiveDate, violations);

        if (fileTemplate is not null)
        {
            ValidateAscii("immediateDestination", fileTemplate.ImmediateDestination, violations);
            ValidateAscii("immediateOrigin", fileTemplate.ImmediateOrigin, violations);
            ValidateAscii("immediateDestinationName", fileTemplate.ImmediateDestinationName, violations);
            ValidateAscii("immediateOriginName", fileTemplate.ImmediateOriginName, violations);
            ValidateAscii("referenceCode", fileTemplate.ReferenceCode, violations);
        }

        return violations;
    }

    public IReadOnlyList<BusinessRuleViolation> ValidatePaymentRules(
        AchPaymentValidationCandidate candidate,
        AchBatchHeaderTemplateRecord batchTemplate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(batchTemplate);

        List<BusinessRuleViolation> violations = [];
        violations.AddRange(ValidateTemplateAsciiAndSec(batchTemplate));

        if (!AchPaymentTransactionCodeResolver.IsCompatibleWithServiceClass(batchTemplate.ServiceClassCode, candidate.Direction))
        {
            violations.Add(new BusinessRuleViolation(
                "direction",
                "SERVICE_CLASS_DIRECTION_MISMATCH",
                "Payment direction is incompatible with the batch header template service class code."));
        }

        ValidateAscii("individualName", candidate.IndividualName, violations);
        ValidateAscii("individualIdentificationNumber", candidate.IndividualIdentificationNumber, violations);
        ValidateAscii("discretionaryData", candidate.DiscretionaryData, violations);

        if (candidate.Addenda is not null)
        {
            for (int i = 0; i < candidate.Addenda.Count; i++)
            {
                ValidateAscii($"addenda[{i}].paymentRelatedInformation", candidate.Addenda[i].PaymentRelatedInformation, violations);
            }
        }

        int addendaCount = candidate.Addenda?.Count ?? 0;
        string sec = batchTemplate.StandardEntryClassCode ?? string.Empty;

        switch (sec)
        {
            case "PPD":
            case "CCD":
                if (addendaCount > 1)
                {
                    violations.Add(new BusinessRuleViolation(
                        "addenda",
                        "SEC_ADDENDA_LIMIT_EXCEEDED",
                        $"{sec} entries allow at most 1 addenda record."));
                }

                break;

            case "WEB":
                if (addendaCount > 1)
                {
                    violations.Add(new BusinessRuleViolation(
                        "addenda",
                        "SEC_ADDENDA_LIMIT_EXCEEDED",
                        "WEB entries allow at most 1 addenda record."));
                }

                if (!IsValidPaymentTypeCode(candidate.DiscretionaryData))
                {
                    violations.Add(new BusinessRuleViolation(
                        "discretionaryData",
                        "WEB_PAYMENT_TYPE_CODE_REQUIRED",
                        "WEB entries require a Payment Type Code of 'R' (recurring) or 'S' (single-entry) in discretionaryData."));
                }

                break;

            case "CTX":
                if (addendaCount > AchPaymentLimits.MaxAddendaCount)
                {
                    violations.Add(new BusinessRuleViolation(
                        "addenda",
                        "MAX_ADDENDA_EXCEEDED",
                        $"CTX entries allow at most {AchPaymentLimits.MaxAddendaCount} addenda records."));
                }

                if (candidate.IndividualName is not null && candidate.IndividualName.Length > 16)
                {
                    violations.Add(new BusinessRuleViolation(
                        "individualName",
                        "CTX_RECEIVING_COMPANY_NAME_TOO_LONG",
                        "CTX entries require individualName (receiving company name) to be 16 characters or fewer."));
                }

                break;

            case "TEL":
                RequireDebitOnly(sec, candidate.Direction, violations);
                RejectPrenote(sec, candidate.EntryType, violations);
                RejectAddenda(sec, addendaCount, violations);

                if (!IsValidPaymentTypeCode(candidate.DiscretionaryData))
                {
                    violations.Add(new BusinessRuleViolation(
                        "discretionaryData",
                        "TEL_PAYMENT_TYPE_CODE_REQUIRED",
                        "TEL entries require a Payment Type Code of 'R' (recurring) or 'S' (single-entry) in discretionaryData."));
                }

                break;

            case "ARC":
            case "BOC":
            case "POP":
                RequireDebitOnly(sec, candidate.Direction, violations);
                RejectPrenote(sec, candidate.EntryType, violations);
                RejectAddenda(sec, addendaCount, violations);

                if (string.IsNullOrWhiteSpace(candidate.IndividualIdentificationNumber))
                {
                    violations.Add(new BusinessRuleViolation(
                        "individualIdentificationNumber",
                        "SEC_CHECK_SERIAL_NUMBER_REQUIRED",
                        $"{sec} entries require a check serial number in individualIdentificationNumber."));
                }

                if (candidate.AmountCents > CheckConversionMaxAmountCents)
                {
                    violations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "SEC_AMOUNT_LIMIT_EXCEEDED",
                        $"{sec} entries cannot exceed $25,000.00."));
                }

                break;

            case "RCK":
                RequireDebitOnly(sec, candidate.Direction, violations);
                RejectPrenote(sec, candidate.EntryType, violations);
                RejectAddenda(sec, addendaCount, violations);

                if (string.IsNullOrWhiteSpace(candidate.IndividualIdentificationNumber))
                {
                    violations.Add(new BusinessRuleViolation(
                        "individualIdentificationNumber",
                        "SEC_CHECK_SERIAL_NUMBER_REQUIRED",
                        "RCK entries require a check serial number in individualIdentificationNumber."));
                }

                if (candidate.AmountCents > RckMaxAmountCents)
                {
                    violations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "SEC_AMOUNT_LIMIT_EXCEEDED",
                        "RCK entries cannot exceed $2,500.00."));
                }

                if (!string.Equals(batchTemplate.CompanyEntryDescription?.Trim(), RckRequiredEntryDescription, StringComparison.Ordinal))
                {
                    violations.Add(new BusinessRuleViolation(
                        "companyEntryDescription",
                        "RCK_COMPANY_ENTRY_DESCRIPTION_REQUIRED",
                        "RCK batch header template must use companyEntryDescription 'REDEPCHECK'."));
                }

                break;

            case "CIE":
                if (candidate.Direction != AchPaymentDirection.Credit)
                {
                    violations.Add(new BusinessRuleViolation(
                        "direction",
                        "SEC_DIRECTION_NOT_ALLOWED",
                        "CIE entries must be CREDIT entries."));
                }

                if (addendaCount > 1)
                {
                    violations.Add(new BusinessRuleViolation(
                        "addenda",
                        "SEC_ADDENDA_LIMIT_EXCEEDED",
                        "CIE entries allow at most 1 addenda record."));
                }

                if (string.IsNullOrWhiteSpace(candidate.IndividualIdentificationNumber))
                {
                    violations.Add(new BusinessRuleViolation(
                        "individualIdentificationNumber",
                        "CIE_INDIVIDUAL_ID_REQUIRED",
                        "CIE entries require individualIdentificationNumber."));
                }

                break;
        }

        return violations;
    }

    private static bool IsValidPaymentTypeCode(string? discretionaryData)
    {
        return discretionaryData is "R" or "S" or "R " or "S ";
    }

    private static void RequireDebitOnly(string sec, AchPaymentDirection direction, List<BusinessRuleViolation> violations)
    {
        if (direction != AchPaymentDirection.Debit)
        {
            violations.Add(new BusinessRuleViolation(
                "direction",
                "SEC_DIRECTION_NOT_ALLOWED",
                $"{sec} entries must be DEBIT entries."));
        }
    }

    private static void RejectPrenote(string sec, AchEntryType entryType, List<BusinessRuleViolation> violations)
    {
        if (entryType == AchEntryType.Prenote)
        {
            violations.Add(new BusinessRuleViolation(
                "entryType",
                "SEC_PRENOTE_NOT_ALLOWED",
                $"{sec} entries do not allow PRENOTE entry types."));
        }
    }

    private static void RejectAddenda(string sec, int addendaCount, List<BusinessRuleViolation> violations)
    {
        if (addendaCount > 0)
        {
            violations.Add(new BusinessRuleViolation(
                "addenda",
                "SEC_ADDENDA_NOT_ALLOWED",
                $"{sec} entries do not allow addenda records."));
        }
    }

    private static void ValidateAscii(string field, string? value, List<BusinessRuleViolation> violations)
    {
        if (value is not null && !NachaFieldValidator.IsPrintableAscii(value))
        {
            violations.Add(new BusinessRuleViolation(
                field,
                "NON_ASCII_CHARACTER",
                $"Field '{field}' must contain only printable US-ASCII characters (0x20-0x7E)."));
        }
    }
}
