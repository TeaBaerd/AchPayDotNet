using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Inbound;

public interface IAchInboundService
{
    Task<IngestAchInboundFileResult> IngestFileAsync(
        IngestAchInboundFileInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(
        string clientId,
        AchInboundFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchInboundFileRecord> GetFileByIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<ConfirmAchSettlementsResult> ConfirmSettlementsAsync(
        ConfirmAchSettlementsInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(
        string clientId,
        AchSettlementListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchSettlementRecord> GetSettlementByIdAsync(
        Guid settlementId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchReturnRecord>> ListReturnsAsync(
        string clientId,
        AchReturnListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchReturnRecord> GetReturnByIdAsync(
        Guid returnId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchReturnRecord> ResolveReturnAsync(
        Guid returnId,
        string? resolutionNotes,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(
        string clientId,
        AchNocListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchNotificationOfChangeRecord> GetNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<ApplyAchNocResult> ApplyNocAsync(
        Guid nocId,
        string? resolutionNotes,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchNotificationOfChangeRecord> DismissNocAsync(
        Guid nocId,
        string reason,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(
        string clientId,
        AchComplianceHoldListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchComplianceHoldRecord> GetHoldByIdAsync(
        Guid holdId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsAsync(
        SearchAchComplianceHoldsInput input,
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchComplianceHoldRecord> ReleaseHoldAsync(
        Guid holdId,
        string releaseReason,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchReturnRatesRecord> GetReturnRatesAsync(
        string clientId,
        int? windowDays,
        CancellationToken cancellationToken = default);
}
