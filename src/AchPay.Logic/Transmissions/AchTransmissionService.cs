using System.Security.Cryptography;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Transmissions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Transmissions;

internal sealed partial class AchTransmissionService : IAchTransmissionService, IAchTransmissionSchedulerOrchestrator
{
    private readonly IAchTransmissionRepository _transmissionRepository;
    private readonly IAchFileContentStore _fileContentStore;
    private readonly IOdfiTransport _transport;
    private readonly IDistributedLockManager _lockManager;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly AchTransmissionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AchTransmissionService> _logger;

    public AchTransmissionService(
        IAchTransmissionRepository transmissionRepository,
        IAchFileContentStore fileContentStore,
        IOdfiTransport transport,
        IDistributedLockManager lockManager,
        IFederalReserveBankingCalendar bankingCalendar,
        IOptions<AchTransmissionOptions> options,
        TimeProvider timeProvider,
        ILogger<AchTransmissionService> logger)
    {
        _transmissionRepository = transmissionRepository ?? throw new ArgumentNullException(nameof(transmissionRepository));
        _fileContentStore = fileContentStore ?? throw new ArgumentNullException(nameof(fileContentStore));
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _lockManager = lockManager ?? throw new ArgumentNullException(nameof(lockManager));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<AchDispatchExecutionResult> DispatchAsync(
        DispatchAchTransmissionsInput input,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (input.AllClients && !isAdmin)
        {
            throw new UnauthorizedAccessException("Admin privilege is required to dispatch across all clients.");
        }

        if (input.AchFileHeaderTemplateId == Guid.Empty)
        {
            throw new BusinessRuleViolationException(
                "Invalid dispatch request.",
                [new BusinessRuleViolation("achFileHeaderTemplateId", "INVALID_FILE_HEADER_TEMPLATE_ID", "achFileHeaderTemplateId must be a non-empty GUID when provided.")]);
        }

        int maxFiles = input.MaxFiles ?? _options.MaxFilesPerDispatchBatch;
        if (maxFiles < 1 || maxFiles > 1000)
        {
            throw new BusinessRuleViolationException(
                "Invalid dispatch request.",
                [new BusinessRuleViolation("maxFiles", "INVALID_MAX_FILES", "maxFiles must be between 1 and 1000.")]);
        }

        string lockName = input.AllClients
            ? AchTransmissionConstants.CutoffDispatchLockName
            : $"{AchTransmissionConstants.ClientDispatchLockPrefix}{clientId}";

        string scope = input.AllClients ? AchTransmissionConstants.ScopeAllClients : AchTransmissionConstants.ScopeClient;
        string? targetClientId = input.AllClients ? null : clientId;

        TimeSpan leaseDuration = TimeSpan.FromSeconds(_options.LockLeaseSeconds);
        TimeSpan renewInterval = TimeSpan.FromSeconds(_options.LockRenewIntervalSeconds);

        await using IDistributedLockLease? lease = await _lockManager
            .TryAcquireWithHeartbeatAsync(lockName, leaseDuration, renewInterval, clientId, cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
            AchDispatchRunRecord skipped = await _transmissionRepository.CreateDispatchRunAsync(
                new AchDispatchRunRecord(
                    Guid.NewGuid(),
                    AchDispatchRunType.Manual,
                    scope,
                    targetClientId,
                    CutoffWindowKey: null,
                    AchDispatchRunStatus.SkippedLockUnavailable,
                    LockOwnerId: null,
                    nowUtc,
                    nowUtc,
                    0,
                    0,
                    0,
                    0,
                    0,
                    "Dispatch skipped because distributed lock is currently held by another worker.",
                    nowUtc,
                    clientId,
                    nowUtc,
                    clientId),
                cancellationToken).ConfigureAwait(false);

            return new AchDispatchExecutionResult(skipped, []);
        }

        IReadOnlyList<Guid> eligibleFileIds = await _transmissionRepository.ListEligibleGeneratedFileIdsAsync(
            targetClientId,
            input.AchFileHeaderTemplateId,
            maxEffectiveEntryDateInclusive: null,
            maxFiles,
            cancellationToken).ConfigureAwait(false);

        return await ExecuteDispatchBatchAsync(
            AchDispatchRunType.Manual,
            scope,
            targetClientId,
            cutoffWindowKey: null,
            eligibleFileIds,
            requireRetryScheduled: false,
            requiredClientIdForClaim: targetClientId,
            actor: clientId,
            lease,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<AchFileTransmissionRecord> TransmitFileAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return TransmitFileCoreAsync(
            fileId,
            dispatchRunId: null,
            requireRetryScheduled: false,
            requiredClientId: clientId,
            actor: clientId,
            cancellationToken);
    }

    public Task<AchFileTransmissionRecord> RetryFileAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return TransmitFileCoreAsync(
            fileId,
            dispatchRunId: null,
            requireRetryScheduled: true,
            requiredClientId: clientId,
            actor: clientId,
            cancellationToken);
    }

    public async Task<AchFileTransmissionRecord> AcknowledgeTransmissionAsync(
        Guid transmissionId,
        AcknowledgeAchTransmissionInput input,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        ValidateAcknowledgeInput(input);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        string? requiredClientId = isAdmin ? null : clientId;

        AchFileTransmissionRecord existing = await _transmissionRepository
            .FindTransmissionByIdAsync(transmissionId, requiredClientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");

        string? referenceId = NormalizeOptional(input.OdfiReferenceId) ?? existing.OdfiReferenceId;
        string? ackCode = NormalizeOptional(input.AcknowledgmentCode) ?? (input.Accepted ? "ACK" : "REJ");
        string reason = NormalizeOptional(input.Reason)
            ?? (input.Accepted ? "ODFI acknowledged ACH file." : "ODFI rejected ACH file.");

        AchAcknowledgmentDecisionCommand command = BuildAcknowledgmentCommand(
            existing,
            input.Accepted,
            referenceId,
            ackCode,
            input.Accepted ? null : "ODFI_REJECTED",
            input.Accepted ? null : reason,
            reason,
            clientId,
            nowUtc);

        return await _transmissionRepository
            .ApplyAcknowledgmentDecisionAsync(transmissionId, requiredClientId, command, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AchFileTransmissionRecord> PollAcknowledgmentAsync(
        Guid transmissionId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        string? requiredClientId = isAdmin ? null : clientId;

        AchFileTransmissionRecord existing = await _transmissionRepository
            .FindTransmissionByIdAsync(transmissionId, requiredClientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");

        if (existing.Status != AchTransmissionStatus.PendingAck)
        {
            throw new DomainConflictException("Only PENDING_ACK transmissions can be polled for acknowledgment.");
        }

        if (!_transport.SupportsAcknowledgmentPolling)
        {
            throw new DomainConflictException("The configured ODFI transport does not support asynchronous acknowledgment polling.");
        }

        return await PollSingleTransmissionAsync(existing, requiredClientId, clientId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AchFileTransmissionRecord> GetTransmissionByIdAsync(
        Guid transmissionId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _transmissionRepository
            .FindTransmissionByIdAsync(transmissionId, isAdmin ? null : clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");
    }

    public Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(
        string clientId,
        bool isAdmin,
        AchTransmissionListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return _transmissionRepository.ListTransmissionsAsync(isAdmin ? null : clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchTransmittedFileArchiveRecord> GetArchiveByIdAsync(
        Guid archiveId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _transmissionRepository
            .FindArchiveByIdAsync(archiveId, isAdmin ? null : clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested transmitted file archive was not found.");
    }

    public Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(
        string clientId,
        bool isAdmin,
        AchTransmittedFileArchiveListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return _transmissionRepository.ListArchivesAsync(isAdmin ? null : clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchDispatchRunRecord> GetDispatchRunByIdAsync(
        Guid dispatchRunId,
        string clientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _transmissionRepository
            .FindDispatchRunByIdAsync(dispatchRunId, isAdmin ? null : clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH dispatch run was not found.");
    }

    public Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(
        string clientId,
        bool allClients,
        bool isAdmin,
        AchDispatchRunListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (allClients && !isAdmin)
        {
            throw new UnauthorizedAccessException("Admin privilege is required to list dispatch runs across all clients.");
        }

        return _transmissionRepository.ListDispatchRunsAsync(allClients ? null : clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchDispatchExecutionResult?> RunScheduledCutoffDispatchAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        AchBankingSchedule schedule = _bankingCalendar.GetSchedule(nowUtc);
        EvaluatedCutoffWindow? window = AchCutoffWindowEvaluator.Evaluate(schedule, _options);
        if (window is null)
        {
            return null;
        }

        TimeSpan leaseDuration = TimeSpan.FromSeconds(_options.LockLeaseSeconds);
        TimeSpan renewInterval = TimeSpan.FromSeconds(_options.LockRenewIntervalSeconds);
        await using IDistributedLockLease? lease = await _lockManager
            .TryAcquireWithHeartbeatAsync(
                AchTransmissionConstants.CutoffDispatchLockName,
                leaseDuration,
                renewInterval,
                AchTransmissionConstants.SchedulerActor,
                cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            return null;
        }

        if (await _transmissionRepository.HasCutoffWindowExecutedAsync(window.CutoffWindowKey, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        IReadOnlyList<Guid> eligibleFileIds = await _transmissionRepository.ListEligibleGeneratedFileIdsAsync(
            clientIdFilter: null,
            fileHeaderTemplateIdFilter: null,
            window.MaxEffectiveEntryDateInclusive,
            _options.MaxFilesPerDispatchBatch,
            cancellationToken).ConfigureAwait(false);

        try
        {
            return await ExecuteDispatchBatchAsync(
                window.RunType,
                AchTransmissionConstants.ScopeAllClients,
                targetClientId: null,
                window.CutoffWindowKey,
                eligibleFileIds,
                requireRetryScheduled: false,
                requiredClientIdForClaim: null,
                actor: AchTransmissionConstants.SchedulerActor,
                lease,
                cancellationToken).ConfigureAwait(false);
        }
        catch (DomainConflictException)
        {
            // Another worker already recorded this cutoff window key.
            return null;
        }
    }

    public async Task<AchDispatchExecutionResult?> RunDueRetriesAsync(CancellationToken cancellationToken = default)
    {
        TimeSpan leaseDuration = TimeSpan.FromSeconds(_options.LockLeaseSeconds);
        TimeSpan renewInterval = TimeSpan.FromSeconds(_options.LockRenewIntervalSeconds);
        await using IDistributedLockLease? lease = await _lockManager
            .TryAcquireWithHeartbeatAsync(
                AchTransmissionConstants.RetrySweepLockName,
                leaseDuration,
                renewInterval,
                AchTransmissionConstants.SchedulerActor,
                cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            return null;
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        IReadOnlyList<Guid> dueFileIds = await _transmissionRepository
            .ListDueRetryFileIdsAsync(nowUtc, _options.MaxFilesPerDispatchBatch, cancellationToken)
            .ConfigureAwait(false);

        if (dueFileIds.Count == 0)
        {
            return null;
        }

        return await ExecuteDispatchBatchAsync(
            AchDispatchRunType.RetrySweep,
            AchTransmissionConstants.ScopeAllClients,
            targetClientId: null,
            cutoffWindowKey: null,
            dueFileIds,
            requireRetryScheduled: true,
            requiredClientIdForClaim: null,
            actor: AchTransmissionConstants.SchedulerActor,
            lease,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> RunPendingAcknowledgmentPollingAsync(CancellationToken cancellationToken = default)
    {
        if (!_transport.SupportsAcknowledgmentPolling)
        {
            return 0;
        }

        TimeSpan leaseDuration = TimeSpan.FromSeconds(_options.LockLeaseSeconds);
        TimeSpan renewInterval = TimeSpan.FromSeconds(_options.LockRenewIntervalSeconds);
        await using IDistributedLockLease? lease = await _lockManager
            .TryAcquireWithHeartbeatAsync(
                AchTransmissionConstants.AckPollSweepLockName,
                leaseDuration,
                renewInterval,
                AchTransmissionConstants.SchedulerActor,
                cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            return 0;
        }

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.LeaseLostToken);
        IReadOnlyList<AchFileTransmissionRecord> pending = await _transmissionRepository
            .ListPendingAcknowledgmentTransmissionsAsync(_options.MaxPendingAckPollsPerSweep, linkedCts.Token)
            .ConfigureAwait(false);

        int resolvedCount = 0;
        foreach (AchFileTransmissionRecord transmission in pending)
        {
            if (linkedCts.IsCancellationRequested)
            {
                break;
            }

            try
            {
                AchFileTransmissionRecord updated = await PollSingleTransmissionAsync(
                    transmission,
                    requiredClientId: null,
                    AchTransmissionConstants.SchedulerActor,
                    linkedCts.Token).ConfigureAwait(false);

                if (updated.Status is AchTransmissionStatus.Acknowledged or AchTransmissionStatus.Rejected)
                {
                    resolvedCount++;
                }
            }
            catch (DomainConflictException)
            {
                // Concurrently updated by manual acknowledge or another worker.
            }
            catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogAckPollItemError(_logger, transmission.Id, ex.GetType().Name);
            }
        }

        return resolvedCount;
    }

    public async Task<AchStaleRecoveryResult?> RunStaleRecoverySweepAsync(CancellationToken cancellationToken = default)
    {
        TimeSpan leaseDuration = TimeSpan.FromSeconds(_options.LockLeaseSeconds);
        TimeSpan renewInterval = TimeSpan.FromSeconds(_options.LockRenewIntervalSeconds);
        await using IDistributedLockLease? lease = await _lockManager
            .TryAcquireWithHeartbeatAsync(
                AchTransmissionConstants.StaleRecoveryLockName,
                leaseDuration,
                renewInterval,
                AchTransmissionConstants.RecoveryActor,
                cancellationToken)
            .ConfigureAwait(false);

        if (lease is null)
        {
            return null;
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        DateTimeOffset staleTransmissionBefore = nowUtc.AddSeconds(-_options.StaleTransmissionThresholdSeconds);
        DateTimeOffset staleDispatchRunBefore = nowUtc.AddSeconds(-_options.StaleDispatchRunThresholdSeconds);

        AchStaleRecoveryResult result = await _transmissionRepository
            .RecoverStaleWorkAsync(
                staleTransmissionBefore,
                staleDispatchRunBefore,
                nowUtc,
                AchTransmissionConstants.RecoveryActor,
                cancellationToken)
            .ConfigureAwait(false);

        if (result.RecoveredFilesCount > 0
            || result.RecoveredTransmissionsCount > 0
            || result.RecoveredDispatchRunsCount > 0
            || result.CascadedFailedFilesCount > 0)
        {
            LogStaleRecoveryCompleted(
                _logger,
                result.RecoveredFilesCount,
                result.RecoveredTransmissionsCount,
                result.RecoveredDispatchRunsCount,
                result.CascadedFailedFilesCount);
        }

        return result;
    }

    private async Task<AchDispatchExecutionResult> ExecuteDispatchBatchAsync(
        AchDispatchRunType runType,
        string scope,
        string? targetClientId,
        string? cutoffWindowKey,
        IReadOnlyList<Guid> candidateFileIds,
        bool requireRetryScheduled,
        string? requiredClientIdForClaim,
        string actor,
        IDistributedLockLease lease,
        CancellationToken callerCancellationToken)
    {
        DateTimeOffset startedAtUtc = _timeProvider.GetUtcNow();
        AchDispatchRunRecord run = await _transmissionRepository.CreateDispatchRunAsync(
            new AchDispatchRunRecord(
                Guid.NewGuid(),
                runType,
                scope,
                targetClientId,
                cutoffWindowKey,
                AchDispatchRunStatus.InProgress,
                lease.OwnerId,
                startedAtUtc,
                CompletedAtUtc: null,
                0,
                0,
                0,
                0,
                0,
                ErrorMessage: null,
                startedAtUtc,
                actor,
                startedAtUtc,
                actor),
            callerCancellationToken).ConfigureAwait(false);

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            callerCancellationToken,
            lease.LeaseLostToken);

        List<AchFileTransmissionRecord> results = [];
        int transmitted = 0;
        int acknowledged = 0;
        int retryScheduled = 0;
        int failed = 0;
        string? runErrorMessage = null;
        AchDispatchRunStatus finalRunStatus = AchDispatchRunStatus.Completed;

        try
        {
            foreach (Guid fileId in candidateFileIds)
            {
                if (lease.LeaseLostToken.IsCancellationRequested)
                {
                    finalRunStatus = AchDispatchRunStatus.Failed;
                    runErrorMessage = "Distributed lock lease lost during dispatch.";
                    break;
                }

                if (callerCancellationToken.IsCancellationRequested)
                {
                    finalRunStatus = AchDispatchRunStatus.Failed;
                    runErrorMessage = "Dispatch canceled before completing all queued files.";
                    break;
                }

                try
                {
                    AchFileTransmissionRecord attempt = await TransmitFileCoreAsync(
                        fileId,
                        run.Id,
                        requireRetryScheduled,
                        requiredClientIdForClaim,
                        actor,
                        linkedCts.Token).ConfigureAwait(false);

                    results.Add(attempt);
                    switch (attempt.Status)
                    {
                        case AchTransmissionStatus.PendingAck:
                            transmitted++;
                            break;
                        case AchTransmissionStatus.Acknowledged:
                            acknowledged++;
                            break;
                        case AchTransmissionStatus.RetryScheduled:
                            retryScheduled++;
                            break;
                        case AchTransmissionStatus.Rejected:
                        case AchTransmissionStatus.Failed:
                            failed++;
                            break;
                    }
                }
                catch (DomainConflictException)
                {
                    // File was already claimed or modified concurrently; skip cleanly.
                }
                catch (OperationCanceledException) when (lease.LeaseLostToken.IsCancellationRequested)
                {
                    finalRunStatus = AchDispatchRunStatus.Failed;
                    runErrorMessage = "Distributed lock lease lost during dispatch.";
                    break;
                }
                catch (OperationCanceledException) when (callerCancellationToken.IsCancellationRequested)
                {
                    finalRunStatus = AchDispatchRunStatus.Failed;
                    runErrorMessage = "Dispatch canceled before completing all queued files.";
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogDispatchItemError(_logger, run.Id, fileId, ex.GetType().Name);
                    failed++;
                }
            }

            if (finalRunStatus == AchDispatchRunStatus.Completed && (retryScheduled > 0 || failed > 0))
            {
                finalRunStatus = AchDispatchRunStatus.CompletedWithErrors;
            }
        }
        finally
        {
            run = await _transmissionRepository.CompleteDispatchRunAsync(
                run.Id,
                finalRunStatus,
                results.Count,
                transmitted,
                acknowledged,
                retryScheduled,
                failed,
                runErrorMessage,
                _timeProvider.GetUtcNow(),
                actor,
                CancellationToken.None).ConfigureAwait(false);
        }

        return new AchDispatchExecutionResult(run, results);
    }

    private async Task<AchFileTransmissionRecord> TransmitFileCoreAsync(
        Guid fileId,
        Guid? dispatchRunId,
        bool requireRetryScheduled,
        string? requiredClientId,
        string actor,
        CancellationToken cancellationToken)
    {
        DateTimeOffset claimTimeUtc = _timeProvider.GetUtcNow();
        AchTransmissionClaimResult claimed = await _transmissionRepository
            .ClaimFileForTransmissionAsync(
                fileId,
                dispatchRunId,
                _transport.TransportName,
                _options.MaxAttempts,
                requireRetryScheduled,
                requiredClientId,
                actor,
                claimTimeUtc,
                cancellationToken)
            .ConfigureAwait(false);

        AchFileTransmissionRecord transmission = claimed.Transmission;
        AchGeneratedFileRecord file = claimed.File;
        StoredAchFileContentMetadata? storedArchiveMeta = null;
        Guid archiveId = Guid.Empty;

        try
        {
            byte[] plaintextBytes = await _fileContentStore
                .RetrievePlaintextBytesAsync(
                    file.Id,
                    file.StorageReference,
                    file.EncryptionKeyVersion,
                    file.ContentSha256,
                    cancellationToken)
                .ConfigureAwait(false);

            OdfiTransmissionResponse transportResponse;
            try
            {
                OdfiTransmissionRequest request = new(
                    file.Id,
                    transmission.Id,
                    transmission.AttemptNumber,
                    file.FileName,
                    file.ContentSha256,
                    file.ImmediateDestination,
                    file.ImmediateOrigin,
                    file.FileCreationDate,
                    file.FileIdModifier,
                    file.BatchCount,
                    file.EntryAddendaCount,
                    file.TotalDebitCents,
                    file.TotalCreditCents,
                    plaintextBytes,
                    $"ach-tx:{transmission.Id:D}");

                transportResponse = await _transport.TransmitAsync(request, cancellationToken).ConfigureAwait(false);

                if (transportResponse.Outcome is OdfiTransmissionOutcome.Accepted or OdfiTransmissionOutcome.PendingAcknowledgment)
                {
                    archiveId = Guid.NewGuid();
                    storedArchiveMeta = await _fileContentStore
                        .StoreArchiveAsync(archiveId, plaintextBytes, actor, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
            }

            AchTransmissionCompletionCommand completion = BuildCompletionCommand(
                file,
                transmission,
                transportResponse,
                archiveId,
                storedArchiveMeta,
                actor,
                _timeProvider.GetUtcNow());

            return await _transmissionRepository
                .CompleteTransmissionAttemptAsync(completion, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (storedArchiveMeta is not null && archiveId != Guid.Empty)
            {
                await TryDeleteOrphanArchiveAsync(archiveId, storedArchiveMeta.StorageReference, actor).ConfigureAwait(false);
            }

            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            LogTransmitWorkflowError(_logger, file.Id, transmission.Id, ex.GetType().Name);

            bool canRetry = transmission.AttemptNumber < transmission.MaxAttempts;
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
            OdfiTransmissionResponse fallback = new(
                canRetry ? OdfiTransmissionOutcome.TransientFailure : OdfiTransmissionOutcome.PermanentFailure,
                null,
                null,
                $"Transmission processing error ({ex.GetType().Name}).",
                HttpStatusCode: null,
                IsRetryable: canRetry,
                nowUtc);

            AchTransmissionCompletionCommand failureCompletion = BuildCompletionCommand(
                file,
                transmission,
                fallback,
                Guid.Empty,
                storedArchive: null,
                actor,
                nowUtc);

            return await _transmissionRepository
                .CompleteTransmissionAttemptAsync(failureCompletion, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task<AchFileTransmissionRecord> PollSingleTransmissionAsync(
        AchFileTransmissionRecord existing,
        string? requiredClientId,
        string actor,
        CancellationToken cancellationToken)
    {
        string fileName = await _transmissionRepository
            .FindFileNameAsync(existing.AchGeneratedFileId, cancellationToken)
            .ConfigureAwait(false)
            ?? $"file-{existing.AchGeneratedFileId:N}.ach";

        OdfiAcknowledgmentResponse pollResponse = await _transport.PollAcknowledgmentAsync(
            new OdfiAcknowledgmentPollRequest(
                existing.AchGeneratedFileId,
                existing.Id,
                fileName,
                existing.OdfiReferenceId),
            cancellationToken).ConfigureAwait(false);

        DateTimeOffset nowUtc = pollResponse.CheckedAtUtc.ToUniversalTime();
        if (pollResponse.Status == OdfiAcknowledgmentStatus.Acknowledged)
        {
            AchAcknowledgmentDecisionCommand command = BuildAcknowledgmentCommand(
                existing,
                accepted: true,
                pollResponse.OdfiReferenceId ?? existing.OdfiReferenceId,
                pollResponse.AcknowledgmentCode ?? "ACK",
                errorCode: null,
                errorMessage: null,
                pollResponse.Message ?? "ODFI acknowledged file via poll.",
                actor,
                nowUtc);

            return await _transmissionRepository
                .ApplyAcknowledgmentDecisionAsync(existing.Id, requiredClientId, command, cancellationToken)
                .ConfigureAwait(false);
        }

        if (pollResponse.Status == OdfiAcknowledgmentStatus.Rejected)
        {
            string reason = pollResponse.Message ?? "ODFI rejected file via poll.";
            AchAcknowledgmentDecisionCommand command = BuildAcknowledgmentCommand(
                existing,
                accepted: false,
                pollResponse.OdfiReferenceId ?? existing.OdfiReferenceId,
                pollResponse.AcknowledgmentCode ?? "REJ",
                errorCode: "ODFI_REJECTED",
                errorMessage: reason,
                cascadeReason: reason,
                actor,
                nowUtc);

            return await _transmissionRepository
                .ApplyAcknowledgmentDecisionAsync(existing.Id, requiredClientId, command, cancellationToken)
                .ConfigureAwait(false);
        }

        await _transmissionRepository
            .TouchAcknowledgmentPolledAsync(existing.Id, nowUtc, actor, cancellationToken)
            .ConfigureAwait(false);

        return existing with { LastAckPolledAtUtc = nowUtc, UpdatedAtUtc = nowUtc, UpdatedBy = actor };
    }

    private AchTransmissionCompletionCommand BuildCompletionCommand(
        AchGeneratedFileRecord file,
        AchFileTransmissionRecord transmission,
        OdfiTransmissionResponse response,
        Guid archiveId,
        StoredAchFileContentMetadata? storedArchive,
        string actor,
        DateTimeOffset completedAtUtc)
    {
        DateTimeOffset effectiveCompleted = completedAtUtc < transmission.StartedAtUtc
            ? transmission.StartedAtUtc
            : completedAtUtc;

        AchTransmittedFileArchiveRecord? archiveRecord = storedArchive is null
            ? null
            : new AchTransmittedFileArchiveRecord(
                archiveId,
                file.Id,
                transmission.Id,
                file.FileName,
                transmission.TransportType,
                storedArchive.StorageProvider,
                storedArchive.StorageReference,
                storedArchive.EncryptionKeyVersion,
                storedArchive.ContentSha256,
                storedArchive.PlaintextByteLength,
                effectiveCompleted,
                effectiveCompleted,
                file.CreatedBy,
                effectiveCompleted,
                file.CreatedBy);

        switch (response.Outcome)
        {
            case OdfiTransmissionOutcome.Accepted:
            {
                AchOutboxEventDraft transmittedEvent = new(
                    Guid.NewGuid(),
                    file.CreatedBy,
                    AchOutboxEventTypes.AchFileTransmitted,
                    AchOutboxAggregateTypes.AchGeneratedFile,
                    file.Id,
                    $"file-transmitted:{transmission.Id:D}",
                    AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                        file.Id,
                        transmission.Id,
                        file.CreatedBy,
                        "TRANSMITTED",
                        transmission.TransportType,
                        transmission.AttemptNumber,
                        response.OdfiReferenceId,
                        response.AcknowledgmentCode,
                        errorCode: null,
                        effectiveCompleted),
                    effectiveCompleted,
                    actor);

                AchOutboxEventDraft acknowledgedEvent = new(
                    Guid.NewGuid(),
                    file.CreatedBy,
                    AchOutboxEventTypes.AchFileAcknowledged,
                    AchOutboxAggregateTypes.AchGeneratedFile,
                    file.Id,
                    $"file-ack:{transmission.Id:D}",
                    AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                        file.Id,
                        transmission.Id,
                        file.CreatedBy,
                        "ACKNOWLEDGED",
                        transmission.TransportType,
                        transmission.AttemptNumber,
                        response.OdfiReferenceId,
                        response.AcknowledgmentCode,
                        errorCode: null,
                        effectiveCompleted),
                    effectiveCompleted,
                    actor);

                return new AchTransmissionCompletionCommand(
                    transmission.Id,
                    file.Id,
                    AchTransmissionStatus.Acknowledged,
                    AchFileStatus.Acknowledged,
                    response.OdfiReferenceId,
                    response.AcknowledgmentCode ?? "ACK",
                    response.HttpStatusCode,
                    ErrorCode: null,
                    ErrorMessage: null,
                    AcknowledgedAtUtc: effectiveCompleted,
                    NextRetryAtUtc: null,
                    effectiveCompleted,
                    actor,
                    "Transmitted and acknowledged by ODFI.",
                    archiveRecord,
                    [transmittedEvent, acknowledgedEvent],
                    CreatePaymentEventFactory(transmission.Id, AchOutboxEventTypes.PaymentTransmitted, errorCode: null, actor));
            }

            case OdfiTransmissionOutcome.PendingAcknowledgment:
            {
                AchOutboxEventDraft fileEvent = new(
                    Guid.NewGuid(),
                    file.CreatedBy,
                    AchOutboxEventTypes.AchFileTransmitted,
                    AchOutboxAggregateTypes.AchGeneratedFile,
                    file.Id,
                    $"file-transmitted:{transmission.Id:D}",
                    AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                        file.Id,
                        transmission.Id,
                        file.CreatedBy,
                        "TRANSMITTED",
                        transmission.TransportType,
                        transmission.AttemptNumber,
                        response.OdfiReferenceId,
                        response.AcknowledgmentCode,
                        errorCode: null,
                        effectiveCompleted),
                    effectiveCompleted,
                    actor);

                return new AchTransmissionCompletionCommand(
                    transmission.Id,
                    file.Id,
                    AchTransmissionStatus.PendingAck,
                    AchFileStatus.Transmitted,
                    response.OdfiReferenceId,
                    response.AcknowledgmentCode ?? "PENDING",
                    response.HttpStatusCode,
                    ErrorCode: null,
                    ErrorMessage: null,
                    AcknowledgedAtUtc: null,
                    NextRetryAtUtc: null,
                    effectiveCompleted,
                    actor,
                    "Transmitted to ODFI pending acknowledgment.",
                    archiveRecord,
                    [fileEvent],
                    CreatePaymentEventFactory(transmission.Id, AchOutboxEventTypes.PaymentTransmitted, errorCode: null, actor));
            }

            case OdfiTransmissionOutcome.Rejected:
            {
                const string errorCode = "ODFI_REJECTED";
                AchOutboxEventDraft fileEvent = new(
                    Guid.NewGuid(),
                    file.CreatedBy,
                    AchOutboxEventTypes.AchFileTransmissionRejected,
                    AchOutboxAggregateTypes.AchGeneratedFile,
                    file.Id,
                    $"file-rejected:{transmission.Id:D}",
                    AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                        file.Id,
                        transmission.Id,
                        file.CreatedBy,
                        "REJECTED",
                        transmission.TransportType,
                        transmission.AttemptNumber,
                        response.OdfiReferenceId,
                        response.AcknowledgmentCode,
                        errorCode,
                        effectiveCompleted),
                    effectiveCompleted,
                    actor);

                return new AchTransmissionCompletionCommand(
                    transmission.Id,
                    file.Id,
                    AchTransmissionStatus.Rejected,
                    AchFileStatus.Failed,
                    response.OdfiReferenceId,
                    response.AcknowledgmentCode ?? "REJ",
                    response.HttpStatusCode,
                    errorCode,
                    response.Message ?? "ODFI rejected ACH file.",
                    AcknowledgedAtUtc: null,
                    NextRetryAtUtc: null,
                    effectiveCompleted,
                    actor,
                    "Rejected by ODFI.",
                    ArchiveRecord: null,
                    [fileEvent],
                    CreatePaymentEventFactory(transmission.Id, AchOutboxEventTypes.PaymentFailed, errorCode, actor));
            }

            case OdfiTransmissionOutcome.TransientFailure when transmission.AttemptNumber < transmission.MaxAttempts:
            {
                DateTimeOffset nextRetryAt = effectiveCompleted.Add(ComputeRetryBackoff(transmission.AttemptNumber));
                return new AchTransmissionCompletionCommand(
                    transmission.Id,
                    file.Id,
                    AchTransmissionStatus.RetryScheduled,
                    AchFileStatus.Generated,
                    OdfiReferenceId: null,
                    AcknowledgmentCode: null,
                    response.HttpStatusCode,
                    "TRANSIENT_FAILURE",
                    response.Message ?? "Transient ODFI transmission failure; retry scheduled.",
                    AcknowledgedAtUtc: null,
                    NextRetryAtUtc: nextRetryAt,
                    effectiveCompleted,
                    actor,
                    "Transient transmission failure; retry scheduled.",
                    ArchiveRecord: null,
                    FileOutboxEvents: [],
                    PaymentOutboxEventFactory: null);
            }

            default:
            {
                string errorCode = response.Outcome == OdfiTransmissionOutcome.TransientFailure
                    ? "RETRY_EXHAUSTED"
                    : "PERMANENT_FAILURE";

                AchOutboxEventDraft fileEvent = new(
                    Guid.NewGuid(),
                    file.CreatedBy,
                    AchOutboxEventTypes.AchFileTransmissionFailed,
                    AchOutboxAggregateTypes.AchGeneratedFile,
                    file.Id,
                    $"file-tx-failed:{transmission.Id:D}",
                    AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                        file.Id,
                        transmission.Id,
                        file.CreatedBy,
                        "FAILED",
                        transmission.TransportType,
                        transmission.AttemptNumber,
                        response.OdfiReferenceId,
                        response.AcknowledgmentCode,
                        errorCode,
                        effectiveCompleted),
                    effectiveCompleted,
                    actor);

                return new AchTransmissionCompletionCommand(
                    transmission.Id,
                    file.Id,
                    AchTransmissionStatus.Failed,
                    AchFileStatus.Failed,
                    OdfiReferenceId: null,
                    AcknowledgmentCode: null,
                    response.HttpStatusCode,
                    errorCode,
                    response.Message ?? "ODFI transmission failed permanently.",
                    AcknowledgedAtUtc: null,
                    NextRetryAtUtc: null,
                    effectiveCompleted,
                    actor,
                    errorCode == "RETRY_EXHAUSTED" ? "ODFI transmission retries exhausted." : "Permanent ODFI transmission failure.",
                    ArchiveRecord: null,
                    [fileEvent],
                    CreatePaymentEventFactory(transmission.Id, AchOutboxEventTypes.PaymentFailed, errorCode, actor));
            }
        }
    }

    private static AchAcknowledgmentDecisionCommand BuildAcknowledgmentCommand(
        AchFileTransmissionRecord existing,
        bool accepted,
        string? odfiReferenceId,
        string? acknowledgmentCode,
        string? errorCode,
        string? errorMessage,
        string cascadeReason,
        string actor,
        DateTimeOffset occurredAtUtc)
    {
        DateTimeOffset effectiveTime = occurredAtUtc < existing.StartedAtUtc ? existing.StartedAtUtc : occurredAtUtc;
        string eventType = accepted ? AchOutboxEventTypes.AchFileAcknowledged : AchOutboxEventTypes.AchFileTransmissionRejected;
        string status = accepted ? "ACKNOWLEDGED" : "REJECTED";
        string idempotencyPrefix = accepted ? "file-ack" : "file-rejected";

        AchOutboxEventDraft fileEvent = new(
            Guid.NewGuid(),
            existing.CreatedBy,
            eventType,
            AchOutboxAggregateTypes.AchGeneratedFile,
            existing.AchGeneratedFileId,
            $"{idempotencyPrefix}:{existing.Id:D}",
            AchTransmissionOutboxPayloadSerializer.SerializeFileTransmissionEvent(
                existing.AchGeneratedFileId,
                existing.Id,
                existing.CreatedBy,
                status,
                existing.TransportType,
                existing.AttemptNumber,
                odfiReferenceId,
                acknowledgmentCode,
                errorCode,
                effectiveTime),
            effectiveTime,
            actor);

        return new AchAcknowledgmentDecisionCommand(
            accepted,
            odfiReferenceId,
            acknowledgmentCode,
            errorCode,
            errorMessage,
            actor,
            cascadeReason,
            effectiveTime,
            [fileEvent],
            accepted ? null : CreatePaymentEventFactory(existing.Id, AchOutboxEventTypes.PaymentFailed, errorCode ?? "ODFI_REJECTED", actor));
    }

    private static Func<Guid, string, Guid, string, DateTimeOffset, AchOutboxEventDraft> CreatePaymentEventFactory(
        Guid transmissionId,
        string eventType,
        string? errorCode,
        string actor)
    {
        string keyPrefix = string.Equals(eventType, AchOutboxEventTypes.PaymentTransmitted, StringComparison.Ordinal)
            ? "payment-transmitted"
            : "payment-failed";

        return (paymentId, clientId, fileId, status, occurredAtUtc) => new AchOutboxEventDraft(
            Guid.NewGuid(),
            clientId,
            eventType,
            AchOutboxAggregateTypes.AchPayment,
            paymentId,
            $"{keyPrefix}:{paymentId:D}:{transmissionId:D}",
            AchTransmissionOutboxPayloadSerializer.SerializePaymentTransmissionEvent(
                paymentId,
                clientId,
                fileId,
                transmissionId,
                status,
                errorCode,
                occurredAtUtc),
            occurredAtUtc,
            actor);
    }

    private TimeSpan ComputeRetryBackoff(int attemptNumber)
    {
        double rawSeconds = _options.InitialRetryDelaySeconds * Math.Pow(_options.RetryBackoffMultiplier, Math.Max(0, attemptNumber - 1));
        double boundedSeconds = Math.Min(_options.MaxRetryDelaySeconds, Math.Max(_options.InitialRetryDelaySeconds, rawSeconds));
        return TimeSpan.FromSeconds(boundedSeconds);
    }

    private async Task TryDeleteOrphanArchiveAsync(Guid archiveId, string storageReference, string actor)
    {
        try
        {
            await _fileContentStore.DeleteArchiveAsync(archiveId, storageReference, actor, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogOrphanArchiveCleanupError(_logger, archiveId, ex.GetType().Name);
        }
    }

    private static void ValidateAcknowledgeInput(AcknowledgeAchTransmissionInput input)
    {
        List<BusinessRuleViolation> violations = [];
        if (input.OdfiReferenceId is not null && input.OdfiReferenceId.Trim().Length > AchTransmissionConstants.MaxOdfiReferenceIdLength)
        {
            violations.Add(new BusinessRuleViolation("odfiReferenceId", "ODFI_REFERENCE_TOO_LONG", $"odfiReferenceId must be {AchTransmissionConstants.MaxOdfiReferenceIdLength} characters or fewer."));
        }

        if (input.AcknowledgmentCode is not null && input.AcknowledgmentCode.Trim().Length > AchTransmissionConstants.MaxAcknowledgmentCodeLength)
        {
            violations.Add(new BusinessRuleViolation("acknowledgmentCode", "ACKNOWLEDGMENT_CODE_TOO_LONG", $"acknowledgmentCode must be {AchTransmissionConstants.MaxAcknowledgmentCodeLength} characters or fewer."));
        }

        if (input.Reason is not null && input.Reason.Trim().Length > AchTransmissionConstants.MaxErrorMessageLength)
        {
            violations.Add(new BusinessRuleViolation("reason", "REASON_TOO_LONG", $"reason must be {AchTransmissionConstants.MaxErrorMessageLength} characters or fewer."));
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid acknowledgment request.", violations);
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Error transmitting file during dispatch run (dispatchRunId={DispatchRunId}, fileId={FileId}, exceptionType={ExceptionType}).")]
    private static partial void LogDispatchItemError(ILogger logger, Guid dispatchRunId, Guid fileId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error in transmission workflow (fileId={FileId}, transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogTransmitWorkflowError(ILogger logger, Guid fileId, Guid transmissionId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error polling acknowledgment for transmission (transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogAckPollItemError(ILogger logger, Guid transmissionId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recovered stale transmission work (recoveredFiles={RecoveredFiles}, recoveredTransmissions={RecoveredTransmissions}, recoveredDispatchRuns={RecoveredDispatchRuns}, cascadedFailedFiles={CascadedFailedFiles}).")]
    private static partial void LogStaleRecoveryCompleted(ILogger logger, int recoveredFiles, int recoveredTransmissions, int recoveredDispatchRuns, int cascadedFailedFiles);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete orphan archive blob after completion error (archiveId={ArchiveId}, exceptionType={ExceptionType}).")]
    private static partial void LogOrphanArchiveCleanupError(ILogger logger, Guid archiveId, string exceptionType);
}
