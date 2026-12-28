using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;

namespace AchPay.Abstractions.Files;

public sealed record AchFileGenerationSnapshot(
    IReadOnlyList<AchPaymentRecord> PendingPayments,
    IReadOnlyDictionary<Guid, AchBatchHeaderTemplateRecord> ActiveBatchTemplates,
    IReadOnlyDictionary<Guid, AchFileHeaderTemplateRecord> ActiveFileTemplates,
    IReadOnlyDictionary<Guid, IReadOnlySet<char>> UsedFileIdModifiersByTemplate);
