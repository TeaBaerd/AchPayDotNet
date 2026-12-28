using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Payments;

public interface IAchPaymentRepository
{
    Task<AchPaymentRecord?> FindByIdAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchPaymentRecord?> FindByIdempotencyKeyAsync(
        string clientId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<AchPaymentCreationResult> CreateAtomicWithOutboxAsync(
        NewAchPaymentCommand command,
        CancellationToken cancellationToken = default);

    Task<AchPaymentCreationResult> CreateAtomicWithVelocityCheckAsync(
        AchPaymentOriginationRequest request,
        Func<AchPaymentVelocitySnapshot, AchPaymentOriginationDecision> evaluator,
        CancellationToken cancellationToken = default);

    Task<AchPaymentVelocityUsage> GetVelocityUsageAsync(
        string clientId,
        Guid achBatchHeaderTemplateId,
        DateOnly effectiveEntryDate,
        AchPaymentDirection direction,
        DateTimeOffset dailyWindowStartUtc,
        DateTimeOffset dailyWindowEndUtc,
        Guid? excludePaymentId = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(
        string clientId,
        AchPaymentListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AchPaymentStateHistoryRecord>?> GetHistoryAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchPaymentTransitionResult> TryTransitionStatusAsync(
        AchPaymentTransitionRequest request,
        CancellationToken cancellationToken = default);
}
