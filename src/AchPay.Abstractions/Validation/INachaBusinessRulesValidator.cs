using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Templates;

namespace AchPay.Abstractions.Validation;

public interface INachaBusinessRulesValidator
{
    IReadOnlyList<BusinessRuleViolation> ValidatePaymentRules(
        AchPaymentValidationCandidate candidate,
        AchBatchHeaderTemplateRecord batchTemplate);

    IReadOnlyList<BusinessRuleViolation> ValidateTemplateAsciiAndSec(
        AchBatchHeaderTemplateRecord batchTemplate,
        AchFileHeaderTemplateRecord? fileTemplate = null);
}
