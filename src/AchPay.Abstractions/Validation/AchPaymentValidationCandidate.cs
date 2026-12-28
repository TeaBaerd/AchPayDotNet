using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Validation;

public sealed record AchPaymentValidationCandidate(
    AchPaymentDirection Direction,
    AchEntryType EntryType,
    long AmountCents,
    bool SameDay,
    DateOnly EffectiveEntryDate,
    string? IndividualIdentificationNumber,
    string IndividualName,
    string? DiscretionaryData,
    IReadOnlyList<AchPaymentAddendaRecord> Addenda);
