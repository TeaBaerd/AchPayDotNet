using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Payments;

public interface IAchPaymentService
{
    Task<CreateAchPaymentResult> CreateAsync(
        CreateAchPaymentInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchPaymentRecord> GetByIdAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(
        string clientId,
        AchPaymentListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AchPaymentStateHistoryRecord>> GetHistoryAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchPaymentRecord> CancelAsync(
        Guid paymentId,
        string? reason,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchPaymentRecord> TransitionStatusAsync(
        Guid paymentId,
        AchPaymentStatus expectedFromStatus,
        AchPaymentStatus toStatus,
        string actor,
        string? reason = null,
        AchOutboxEventDraft? outboxEvent = null,
        CancellationToken cancellationToken = default);
}
