using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;

namespace AchPay.Abstractions.Validation;

public sealed record PreBatchValidationRequest(
    string ClientId,
    AchFileHeaderTemplateRecord? FileHeaderTemplate,
    AchBatchHeaderTemplateRecord? BatchHeaderTemplate,
    DateOnly EffectiveEntryDate,
    IReadOnlyList<AchPaymentRecord> CandidatePayments);
