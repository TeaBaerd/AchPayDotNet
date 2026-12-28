namespace AchPay.Api.Dtos;

public sealed record CreateAchPaymentRequest(
    string? IdempotencyKey,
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
    IReadOnlyList<CreateAchPaymentAddendaRequest>? Addenda);
