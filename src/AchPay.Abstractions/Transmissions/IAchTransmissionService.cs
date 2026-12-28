using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Transmissions;

public interface IAchTransmissionService
{
    Task<AchDispatchExecutionResult> DispatchAsync(
        DispatchAchTransmissionsInput input,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> TransmitFileAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> RetryFileAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> AcknowledgeTransmissionAsync(
        Guid transmissionId,
        AcknowledgeAchTransmissionInput input,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> PollAcknowledgmentAsync(
        Guid transmissionId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> GetTransmissionByIdAsync(
        Guid transmissionId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(
        string clientId,
        bool isAdmin,
        AchTransmissionListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchTransmittedFileArchiveRecord> GetArchiveByIdAsync(
        Guid archiveId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(
        string clientId,
        bool isAdmin,
        AchTransmittedFileArchiveListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchDispatchRunRecord> GetDispatchRunByIdAsync(
        Guid dispatchRunId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(
        string clientId,
        bool allClients,
        bool isAdmin,
        AchDispatchRunListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);
}
