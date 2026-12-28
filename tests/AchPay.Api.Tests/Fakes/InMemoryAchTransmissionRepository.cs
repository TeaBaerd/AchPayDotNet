using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Transmissions;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchTransmissionRepository : IAchTransmissionRepository
{
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, AchDispatchRunRecord> _runs = [];
    private readonly Dictionary<Guid, AchFileTransmissionRecord> _transmissions = [];
    private readonly Dictionary<Guid, AchTransmittedFileArchiveRecord> _archives = [];

    private readonly InMemoryAchFileRepository _fileRepository;
    private readonly InMemoryAchPaymentRepository _paymentRepository;
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchTransmissionRepository(
        InMemoryAchFileRepository fileRepository,
        InMemoryAchPaymentRepository paymentRepository,
        IKeysetCursorCodec cursorCodec)
    {
        _fileRepository = fileRepository;
        _paymentRepository = paymentRepository;
        _cursorCodec = cursorCodec;
    }

    public Task<AchDispatchRunRecord> CreateDispatchRunAsync(AchDispatchRunRecord run, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (run.CutoffWindowKey is not null
                && _runs.Values.Any(r => string.Equals(r.CutoffWindowKey, run.CutoffWindowKey, StringComparison.Ordinal)))
            {
                throw new DomainConflictException("A dispatch run for this cutoff window has already been recorded.");
            }

            _runs[run.Id] = run;
            return Task.FromResult(run);
        }
    }

    public Task<AchDispatchRunRecord> CompleteDispatchRunAsync(
        Guid dispatchRunId,
        AchDispatchRunStatus status,
        int filesAttempted,
        int filesTransmitted,
        int filesAcknowledged,
        int filesRetryScheduled,
        int filesFailed,
        string? errorMessage,
        DateTimeOffset completedAtUtc,
        string actor,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_runs.TryGetValue(dispatchRunId, out AchDispatchRunRecord? run))
            {
                throw new ResourceNotFoundException("The requested ACH dispatch run was not found.");
            }

            AchDispatchRunRecord updated = run with
            {
                Status = status,
                FilesAttempted = filesAttempted,
                FilesTransmitted = filesTransmitted,
                FilesAcknowledged = filesAcknowledged,
                FilesRetryScheduled = filesRetryScheduled,
                FilesFailed = filesFailed,
                ErrorMessage = errorMessage,
                CompletedAtUtc = completedAtUtc,
                UpdatedAtUtc = completedAtUtc,
                UpdatedBy = actor
            };
            _runs[dispatchRunId] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<bool> HasCutoffWindowExecutedAsync(string cutoffWindowKey, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_runs.Values.Any(r => string.Equals(r.CutoffWindowKey, cutoffWindowKey, StringComparison.Ordinal)));
        }
    }

    public Task<AchDispatchRunRecord?> FindDispatchRunByIdAsync(Guid dispatchRunId, string? requiredClientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_runs.TryGetValue(dispatchRunId, out AchDispatchRunRecord? run))
            {
                return Task.FromResult<AchDispatchRunRecord?>(null);
            }

            if (requiredClientId is not null
                && (!string.Equals(run.CreatedBy, requiredClientId, StringComparison.Ordinal)
                    || !string.Equals(run.TargetClientId, requiredClientId, StringComparison.Ordinal)))
            {
                return Task.FromResult<AchDispatchRunRecord?>(null);
            }

            return Task.FromResult<AchDispatchRunRecord?>(run);
        }
    }

    public Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(
        string? requiredClientId,
        AchDispatchRunListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchDispatchRunRecord> query = _runs.Values;
            if (requiredClientId is not null)
            {
                query = query.Where(r =>
                    string.Equals(r.CreatedBy, requiredClientId, StringComparison.Ordinal)
                    && string.Equals(r.TargetClientId, requiredClientId, StringComparison.Ordinal));
            }

            if (filter.RunType.HasValue)
            {
                query = query.Where(r => r.RunType == filter.RunType.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(r => r.Status == filter.Status.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static r => new KeysetCursor(r.CreatedAtUtc, r.Id)));
        }
    }

    public Task<IReadOnlyList<Guid>> ListEligibleGeneratedFileIdsAsync(
        string? clientIdFilter,
        Guid? fileHeaderTemplateIdFilter,
        DateOnly? maxEffectiveEntryDateInclusive,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Guid> generated = _fileRepository.ListGeneratedFileIds(clientIdFilter, fileHeaderTemplateIdFilter, maxEffectiveEntryDateInclusive);
        lock (_sync)
        {
            Guid[] eligible = generated
                .Where(id => !_transmissions.Values.Any(t => t.AchGeneratedFileId == id))
                .Take(Math.Max(1, maxCount))
                .ToArray();
            return Task.FromResult<IReadOnlyList<Guid>>(eligible);
        }
    }

    public Task<IReadOnlyList<Guid>> ListDueRetryFileIdsAsync(DateTimeOffset asOfUtc, int maxCount, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            Guid[] due = _transmissions.Values
                .GroupBy(t => t.AchGeneratedFileId)
                .Select(g => g.OrderByDescending(t => t.AttemptNumber).First())
                .Where(t => t.Status == AchTransmissionStatus.RetryScheduled && t.NextRetryAtUtc <= asOfUtc)
                .Where(t => _fileRepository.GetFileForTransmission(t.AchGeneratedFileId, requiredClientId: null)?.Status == AchFileStatus.Generated)
                .OrderBy(t => t.NextRetryAtUtc)
                .Select(t => t.AchGeneratedFileId)
                .Take(Math.Max(1, maxCount))
                .ToArray();
            return Task.FromResult<IReadOnlyList<Guid>>(due);
        }
    }

    public Task<IReadOnlyList<AchFileTransmissionRecord>> ListPendingAcknowledgmentTransmissionsAsync(int maxCount, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchFileTransmissionRecord[] pending = _transmissions.Values
                .Where(t => t.Status == AchTransmissionStatus.PendingAck)
                .OrderBy(t => t.LastAckPolledAtUtc ?? t.CompletedAtUtc ?? t.StartedAtUtc)
                .Take(Math.Max(1, maxCount))
                .ToArray();
            return Task.FromResult<IReadOnlyList<AchFileTransmissionRecord>>(pending);
        }
    }

    public Task<AchTransmissionClaimResult> ClaimFileForTransmissionAsync(
        Guid fileId,
        Guid? dispatchRunId,
        string transportType,
        int maxAttempts,
        bool requireRetryScheduled,
        string? requiredClientId,
        string actor,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchGeneratedFileRecord file = _fileRepository.GetFileForTransmission(fileId, requiredClientId)
                ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");

            if (file.Status != AchFileStatus.Generated)
            {
                throw new DomainConflictException("Only GENERATED ACH files can be claimed for transmission.");
            }

            AchFileTransmissionRecord[] prior = _transmissions.Values
                .Where(t => t.AchGeneratedFileId == fileId)
                .OrderByDescending(t => t.AttemptNumber)
                .ToArray();

            if (prior.Any(t => t.Status == AchTransmissionStatus.InProgress))
            {
                throw new DomainConflictException("A transmission attempt is already in progress for this file.");
            }

            if (requireRetryScheduled)
            {
                if (prior.Length == 0 || prior[0].Status != AchTransmissionStatus.RetryScheduled)
                {
                    throw new DomainConflictException("Only files with a RETRY_SCHEDULED latest attempt can be retried.");
                }
            }
            else if (prior.Length > 0)
            {
                throw new DomainConflictException("This file already has transmission history.");
            }

            int nextAttempt = prior.Length == 0 ? 1 : prior[0].AttemptNumber + 1;
            if (nextAttempt > maxAttempts)
            {
                throw new DomainConflictException("Maximum transmission attempts have already been reached.");
            }

            AchFileTransmissionRecord tx = new(
                Guid.NewGuid(),
                fileId,
                dispatchRunId,
                nextAttempt,
                maxAttempts,
                transportType,
                AchTransmissionStatus.InProgress,
                null,
                null,
                null,
                null,
                null,
                utcNow,
                null,
                null,
                null,
                null,
                utcNow,
                file.CreatedBy,
                utcNow,
                actor);

            _transmissions[tx.Id] = tx;
            _fileRepository.UpdateFileStatus(fileId, AchFileStatus.Transmitting, utcNow, actor);
            return Task.FromResult(new AchTransmissionClaimResult(tx, file with { Status = AchFileStatus.Transmitting, UpdatedAtUtc = utcNow, UpdatedBy = actor }));
        }
    }

    public Task<AchFileTransmissionRecord> CompleteTransmissionAttemptAsync(
        AchTransmissionCompletionCommand command,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_transmissions.TryGetValue(command.TransmissionId, out AchFileTransmissionRecord? tx))
            {
                throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");
            }

            if (tx.Status != AchTransmissionStatus.InProgress)
            {
                throw new DomainConflictException("The transmission attempt is no longer IN_PROGRESS.");
            }

            AchFileTransmissionRecord updated = tx with
            {
                Status = command.FinalTransmissionStatus,
                OdfiReferenceId = command.OdfiReferenceId ?? tx.OdfiReferenceId,
                AcknowledgmentCode = command.AcknowledgmentCode ?? tx.AcknowledgmentCode,
                HttpStatusCode = command.HttpStatusCode,
                ErrorCode = command.ErrorCode,
                ErrorMessage = command.ErrorMessage,
                AcknowledgedAtUtc = command.AcknowledgedAtUtc,
                NextRetryAtUtc = command.NextRetryAtUtc,
                CompletedAtUtc = command.CompletedAtUtc,
                UpdatedAtUtc = command.CompletedAtUtc,
                UpdatedBy = command.Actor
            };
            _transmissions[tx.Id] = updated;
            _fileRepository.UpdateFileStatus(command.FileId, command.FinalFileStatus, command.CompletedAtUtc, command.Actor);

            if (command.FinalTransmissionStatus is AchTransmissionStatus.PendingAck or AchTransmissionStatus.Acknowledged)
            {
                _fileRepository.CascadeBatchesStatus(command.FileId, AchBatchStatus.Transmitted, command.CompletedAtUtc, command.Actor);
                _paymentRepository.CascadeFilePaymentsStatus(command.FileId, AchPaymentStatus.Transmitted, command.CascadeReason, command.CompletedAtUtc, command.Actor, command.PaymentOutboxEventFactory);
            }
            else if (command.FinalTransmissionStatus is AchTransmissionStatus.Rejected or AchTransmissionStatus.Failed)
            {
                _fileRepository.CascadeBatchesStatus(command.FileId, AchBatchStatus.Failed, command.CompletedAtUtc, command.Actor);
                _paymentRepository.CascadeFilePaymentsStatus(command.FileId, AchPaymentStatus.Failed, command.CascadeReason, command.CompletedAtUtc, command.Actor, command.PaymentOutboxEventFactory);
            }

            if (command.ArchiveRecord is not null)
            {
                _archives[command.ArchiveRecord.Id] = command.ArchiveRecord;
            }

            _paymentRepository.AddOutboxEvents(command.FileOutboxEvents);
            return Task.FromResult(updated);
        }
    }

    public Task<AchFileTransmissionRecord> ApplyAcknowledgmentDecisionAsync(
        Guid transmissionId,
        string? requiredClientId,
        AchAcknowledgmentDecisionCommand command,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_transmissions.TryGetValue(transmissionId, out AchFileTransmissionRecord? tx)
                || (requiredClientId is not null && !string.Equals(tx.CreatedBy, requiredClientId, StringComparison.Ordinal)))
            {
                throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");
            }

            if (tx.Status != AchTransmissionStatus.PendingAck)
            {
                throw new DomainConflictException("Only PENDING_ACK transmissions can be acknowledged or rejected.");
            }

            AchFileTransmissionRecord updated = tx with
            {
                Status = command.Accepted ? AchTransmissionStatus.Acknowledged : AchTransmissionStatus.Rejected,
                OdfiReferenceId = command.OdfiReferenceId ?? tx.OdfiReferenceId,
                AcknowledgmentCode = command.AcknowledgmentCode ?? tx.AcknowledgmentCode,
                ErrorCode = command.ErrorCode,
                ErrorMessage = command.ErrorMessage,
                AcknowledgedAtUtc = command.Accepted ? command.OccurredAtUtc : null,
                UpdatedAtUtc = command.OccurredAtUtc,
                UpdatedBy = command.Actor
            };
            _transmissions[tx.Id] = updated;
            _fileRepository.UpdateFileStatus(tx.AchGeneratedFileId, command.Accepted ? AchFileStatus.Acknowledged : AchFileStatus.Failed, command.OccurredAtUtc, command.Actor);

            if (!command.Accepted)
            {
                _fileRepository.CascadeBatchesStatus(tx.AchGeneratedFileId, AchBatchStatus.Failed, command.OccurredAtUtc, command.Actor);
                _paymentRepository.CascadeFilePaymentsStatus(tx.AchGeneratedFileId, AchPaymentStatus.Failed, command.CascadeReason, command.OccurredAtUtc, command.Actor, command.PaymentOutboxEventFactory);
            }

            _paymentRepository.AddOutboxEvents(command.FileOutboxEvents);
            return Task.FromResult(updated);
        }
    }

    public Task TouchAcknowledgmentPolledAsync(Guid transmissionId, DateTimeOffset polledAtUtc, string actor, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_transmissions.TryGetValue(transmissionId, out AchFileTransmissionRecord? tx)
                && tx.Status == AchTransmissionStatus.PendingAck)
            {
                _transmissions[transmissionId] = tx with { LastAckPolledAtUtc = polledAtUtc, UpdatedAtUtc = polledAtUtc, UpdatedBy = actor };
            }
        }

        return Task.CompletedTask;
    }

    public Task<AchStaleRecoveryResult> RecoverStaleWorkAsync(
        DateTimeOffset staleTransmissionBeforeUtc,
        DateTimeOffset staleDispatchRunBeforeUtc,
        DateTimeOffset utcNow,
        string actor,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new AchStaleRecoveryResult(0, 0, 0, 0, utcNow));
    }

    public Task<AchFileTransmissionRecord?> FindTransmissionByIdAsync(Guid transmissionId, string? requiredClientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_transmissions.TryGetValue(transmissionId, out AchFileTransmissionRecord? tx)
                || (requiredClientId is not null && !string.Equals(tx.CreatedBy, requiredClientId, StringComparison.Ordinal)))
            {
                return Task.FromResult<AchFileTransmissionRecord?>(null);
            }

            return Task.FromResult<AchFileTransmissionRecord?>(tx);
        }
    }

    public Task<string?> FindFileNameAsync(Guid fileId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_fileRepository.GetFileForTransmission(fileId, requiredClientId: null)?.FileName);
    }

    public Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(
        string? requiredClientId,
        AchTransmissionListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchFileTransmissionRecord> query = _transmissions.Values;
            if (requiredClientId is not null)
            {
                query = query.Where(t => string.Equals(t.CreatedBy, requiredClientId, StringComparison.Ordinal));
            }

            if (filter.AchGeneratedFileId.HasValue)
            {
                query = query.Where(t => t.AchGeneratedFileId == filter.AchGeneratedFileId.Value);
            }

            if (filter.AchDispatchRunId.HasValue)
            {
                query = query.Where(t => t.AchDispatchRunId == filter.AchDispatchRunId.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(t => t.Status == filter.Status.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.TransportType))
            {
                query = query.Where(t => string.Equals(t.TransportType, filter.TransportType, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static t => new KeysetCursor(t.CreatedAtUtc, t.Id)));
        }
    }

    public Task<AchTransmittedFileArchiveRecord?> FindArchiveByIdAsync(Guid archiveId, string? requiredClientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_archives.TryGetValue(archiveId, out AchTransmittedFileArchiveRecord? archive)
                || (requiredClientId is not null && !string.Equals(archive.CreatedBy, requiredClientId, StringComparison.Ordinal)))
            {
                return Task.FromResult<AchTransmittedFileArchiveRecord?>(null);
            }

            return Task.FromResult<AchTransmittedFileArchiveRecord?>(archive);
        }
    }

    public Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(
        string? requiredClientId,
        AchTransmittedFileArchiveListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchTransmittedFileArchiveRecord> query = _archives.Values;
            if (requiredClientId is not null)
            {
                query = query.Where(a => string.Equals(a.CreatedBy, requiredClientId, StringComparison.Ordinal));
            }

            if (filter.AchGeneratedFileId.HasValue)
            {
                query = query.Where(a => a.AchGeneratedFileId == filter.AchGeneratedFileId.Value);
            }

            if (filter.AchFileTransmissionId.HasValue)
            {
                query = query.Where(a => a.AchFileTransmissionId == filter.AchFileTransmissionId.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static a => new KeysetCursor(a.CreatedAtUtc, a.Id)));
        }
    }
}
