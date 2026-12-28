using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Logic.Validation;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class NachaBusinessRulesValidatorTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ValidateTemplateAsciiAndSec_RejectsIatByDefault_AndRejectsNonAsciiWithoutEchoingValue()
    {
        NachaBusinessRulesValidator validator = new(Options.Create(new AchBusinessRulesOptions()));

        AchBatchHeaderTemplateRecord iatTemplate = BuildBatchTemplate("200", "IAT", "PAYROLL");
        IReadOnlyList<BusinessRuleViolation> iatViolations = validator.ValidateTemplateAsciiAndSec(iatTemplate);
        Assert.Contains(iatViolations, v => v.Code == "UNSUPPORTED_SEC");

        const string badName = "CAF\u00C9 SECRET";
        AchBatchHeaderTemplateRecord nonAsciiTemplate = BuildBatchTemplate("200", "PPD", "PAYROLL") with
        {
            CompanyName = badName
        };
        IReadOnlyList<BusinessRuleViolation> asciiViolations = validator.ValidateTemplateAsciiAndSec(nonAsciiTemplate);
        Assert.Contains(asciiViolations, v => v.Code == "NON_ASCII_CHARACTER");
        Assert.All(asciiViolations, v => Assert.DoesNotContain(badName, v.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PPD", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", null, 1, null)]
    [InlineData("PPD", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", null, 2, "SEC_ADDENDA_LIMIT_EXCEEDED")]
    [InlineData("CCD", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "Acme", null, 1, null)]
    [InlineData("CCD", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "Acme", null, 2, "SEC_ADDENDA_LIMIT_EXCEEDED")]
    [InlineData("WEB", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", "R", 1, null)]
    [InlineData("WEB", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", "S ", 0, null)]
    [InlineData("WEB", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", null, 0, "WEB_PAYMENT_TYPE_CODE_REQUIRED")]
    [InlineData("CTX", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "ACME CORP 123456", null, 5, null)]
    [InlineData("CTX", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "ACME CORP 1234567", null, 0, "CTX_RECEIVING_COMPANY_NAME_TOO_LONG")]
    [InlineData("TEL", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", "S", 0, null)]
    [InlineData("TEL", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "Alice", "S", 0, "SEC_DIRECTION_NOT_ALLOWED")]
    [InlineData("TEL", AchPaymentDirection.Debit, AchEntryType.Prenote, 0L, null, "Alice", "S", 0, "SEC_PRENOTE_NOT_ALLOWED")]
    [InlineData("TEL", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", "S", 1, "SEC_ADDENDA_NOT_ALLOWED")]
    [InlineData("TEL", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", "X", 0, "TEL_PAYMENT_TYPE_CODE_REQUIRED")]
    [InlineData("ARC", AchPaymentDirection.Debit, AchEntryType.Live, 2_500_000L, "CHK-1", "Alice", null, 0, null)]
    [InlineData("ARC", AchPaymentDirection.Debit, AchEntryType.Live, 2_500_001L, "CHK-1", "Alice", null, 0, "SEC_AMOUNT_LIMIT_EXCEEDED")]
    [InlineData("BOC", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, null, "Alice", null, 0, "SEC_CHECK_SERIAL_NUMBER_REQUIRED")]
    [InlineData("POP", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, "CHK-2", "Alice", null, 1, "SEC_ADDENDA_NOT_ALLOWED")]
    [InlineData("RCK", AchPaymentDirection.Debit, AchEntryType.Live, 250_000L, "CHK-9", "Alice", null, 0, null)]
    [InlineData("RCK", AchPaymentDirection.Debit, AchEntryType.Live, 250_001L, "CHK-9", "Alice", null, 0, "SEC_AMOUNT_LIMIT_EXCEEDED")]
    [InlineData("CIE", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, "ACCT-1", "Utility", null, 1, null)]
    [InlineData("CIE", AchPaymentDirection.Debit, AchEntryType.Live, 1000L, "ACCT-1", "Utility", null, 0, "SEC_DIRECTION_NOT_ALLOWED")]
    [InlineData("CIE", AchPaymentDirection.Credit, AchEntryType.Live, 1000L, null, "Utility", null, 0, "CIE_INDIVIDUAL_ID_REQUIRED")]
    public void ValidatePaymentRules_EnforcesAllSecCodeRules(
        string sec,
        AchPaymentDirection direction,
        AchEntryType entryType,
        long amountCents,
        string? individualId,
        string individualName,
        string? discretionaryData,
        int addendaCount,
        string? expectedViolationCode)
    {
        NachaBusinessRulesValidator validator = new(Options.Create(new AchBusinessRulesOptions()));
        string description = string.Equals(sec, "RCK", StringComparison.Ordinal) ? "REDEPCHECK" : "PAYROLL";
        AchBatchHeaderTemplateRecord template = BuildBatchTemplate("200", sec, description);

        AchPaymentAddendaRecord[] addenda = Enumerable.Range(1, addendaCount)
            .Select(i => new AchPaymentAddendaRecord(Guid.NewGuid(), i, "05", $"Line {i}"))
            .ToArray();

        AchPaymentValidationCandidate candidate = new(
            direction,
            entryType,
            amountCents,
            SameDay: false,
            new DateOnly(2026, 12, 30),
            individualId,
            individualName,
            discretionaryData,
            addenda);

        IReadOnlyList<BusinessRuleViolation> violations = validator.ValidatePaymentRules(candidate, template);

        if (expectedViolationCode is null)
        {
            Assert.Empty(violations);
        }
        else
        {
            Assert.Contains(violations, v => v.Code == expectedViolationCode);
        }
    }

    [Fact]
    public void ValidatePaymentRules_RckRequiresRedepcheckEntryDescription()
    {
        NachaBusinessRulesValidator validator = new(Options.Create(new AchBusinessRulesOptions()));
        AchBatchHeaderTemplateRecord badRckTemplate = BuildBatchTemplate("200", "RCK", "PAYROLL");

        AchPaymentValidationCandidate candidate = new(
            AchPaymentDirection.Debit,
            AchEntryType.Live,
            1000L,
            SameDay: false,
            new DateOnly(2026, 12, 30),
            "CHK-100",
            "Alice",
            null,
            []);

        IReadOnlyList<BusinessRuleViolation> violations = validator.ValidatePaymentRules(candidate, badRckTemplate);
        Assert.Contains(violations, v => v.Code == "RCK_COMPANY_ENTRY_DESCRIPTION_REQUIRED");
    }

    private static AchBatchHeaderTemplateRecord BuildBatchTemplate(string serviceClassCode, string sec, string description)
    {
        return new AchBatchHeaderTemplateRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            serviceClassCode,
            "ACME CORP",
            null,
            "1234567890",
            sec,
            description,
            null,
            "02100002",
            FixedNow,
            "client-a");
    }
}
