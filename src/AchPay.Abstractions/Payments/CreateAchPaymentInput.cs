namespace AchPay.Abstractions.Payments;

public sealed record CreateAchPaymentInput(
    string IdempotencyKey,
    Guid AchBatchHeaderTemplateId,
    Guid AccountTokenId,
    string Direction,
    string EntryType,
    long AmountCents,
    bool SameDay,
    DateOnly EffectiveEntryDate,
    string? IndividualIdentificationNumber,
    string IndividualName,
    string? DiscretionaryData,
    IReadOnlyList<CreateAchPaymentAddendaInput>? Addenda);
