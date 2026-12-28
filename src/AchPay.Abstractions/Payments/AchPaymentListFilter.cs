namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentListFilter(
    AchPaymentStatus? Status,
    AchPaymentDirection? Direction,
    AchEntryType? EntryType,
    Guid? AchBatchHeaderTemplateId,
    bool? SameDay,
    DateOnly? EffectiveEntryDateFrom,
    DateOnly? EffectiveEntryDateTo,
    bool? FlaggedDuplicate = null);
