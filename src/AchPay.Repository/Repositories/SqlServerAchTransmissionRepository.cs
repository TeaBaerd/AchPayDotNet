using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Transmissions;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchTransmissionRepository : IAchTransmissionRepository
{
    private readonly AchPayDbContext _dbContext;
    private readonly IKeysetCursorCodec _cursorCodec;

    public SqlServerAchTransmissionRepository(
        AchPayDbContext dbContext,
        IKeysetCursorCodec cursorCodec)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
    }

    public async Task<AchDispatchRunRecord> CreateDispatchRunAsync(
        AchDispatchRunRecord run,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);

        AchDispatchRunEntity entity = AchDispatchRunEntity.Create(run);
        try
        {
            await _dbContext.DispatchRuns.AddAsync(entity, cancellationToken).ConfigureAwait(false);
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchDispatchRunRecord saved = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return saved;
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            _dbContext.ChangeTracker.Clear();
            throw new DomainConflictException("A dispatch run for this cutoff window has already been recorded.");
        }
    }

    public async Task<AchDispatchRunRecord> CompleteDispatchRunAsync(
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
        AchDispatchRunEntity entity = await _dbContext.DispatchRuns
            .AsTracking()
            .SingleOrDefaultAsync(r => r.Id == dispatchRunId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH dispatch run was not found.");

        try
        {
            if (status == AchDispatchRunStatus.SkippedLockUnavailable)
            {
                entity.MarkSkippedLockUnavailable(errorMessage, completedAtUtc, actor);
            }
            else
            {
                entity.MarkCompleted(
                    status,
                    filesAttempted,
                    filesTransmitted,
                    filesAcknowledged,
                    filesRetryScheduled,
                    filesFailed,
                    errorMessage,
                    completedAtUtc,
                    actor);
            }

            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchDispatchRunRecord saved = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            throw new DomainConflictException("The dispatch run was modified concurrently.");
        }
    }

    public Task<bool> HasCutoffWindowExecutedAsync(
        string cutoffWindowKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cutoffWindowKey);
        string normalized = cutoffWindowKey.Trim();
        return _dbContext.DispatchRuns
            .AsNoTracking()
            .AnyAsync(r => r.CutoffWindowKey == normalized, cancellationToken);
    }

    public async Task<AchDispatchRunRecord?> FindDispatchRunByIdAsync(
        Guid dispatchRunId,
        string? requiredClientId,
        CancellationToken cancellationToken = default)
    {
        if (dispatchRunId == Guid.Empty)
        {
            return null;
        }

        IQueryable<AchDispatchRunEntity> query = _dbContext.DispatchRuns
            .AsNoTracking()
            .Where(r => r.Id == dispatchRunId);

        if (requiredClientId is not null)
        {
            query = query.Where(r => r.CreatedBy == requiredClientId && r.TargetClientId == requiredClientId);
        }

        AchDispatchRunEntity? entity = await query.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return entity?.ToRecord();
    }

    public Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(
        string? requiredClientId,
        AchDispatchRunListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchDispatchRunEntity> query = _dbContext.DispatchRuns.AsNoTracking();
        if (requiredClientId is not null)
        {
            query = query.Where(r => r.CreatedBy == requiredClientId && r.TargetClientId == requiredClientId);
        }

        if (filter.RunType.HasValue)
        {
            string runType = AchDispatchRunTypeValues.ToStorageValue(filter.RunType.Value);
            query = query.Where(r => r.RunType == runType);
        }

        if (filter.Status.HasValue)
        {
            string status = AchDispatchRunStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(r => r.Status == status);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            r => new AchDispatchRunRecord(
                r.Id,
                AchDispatchRunTypeValues.FromStorageValue(r.RunType),
                r.Scope,
                r.TargetClientId,
                r.CutoffWindowKey,
                AchDispatchRunStatusValues.FromStorageValue(r.Status),
                r.LockOwnerId,
                r.StartedAt,
                r.CompletedAt,
                r.FilesAttempted,
                r.FilesTransmitted,
                r.FilesAcknowledged,
                r.FilesRetryScheduled,
                r.FilesFailed,
                r.ErrorMessage,
                r.CreatedAt,
                r.CreatedBy,
                r.UpdatedAt,
                r.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListEligibleGeneratedFileIdsAsync(
        string? clientIdFilter,
        Guid? fileHeaderTemplateIdFilter,
        DateOnly? maxEffectiveEntryDateInclusive,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        int take = Math.Max(1, maxCount);
        IQueryable<AchGeneratedFileEntity> query = _dbContext.GeneratedFiles
            .AsNoTracking()
            .Where(f => f.Status == AchFileStatusValues.Generated)
            .Where(f => !_dbContext.FileTransmissions.Any(t =>
                t.AchGeneratedFileId == f.Id
                && (t.Status == AchTransmissionStatusValues.InProgress
                    || t.Status == AchTransmissionStatusValues.RetryScheduled
                    || t.Status == AchTransmissionStatusValues.PendingAck
                    || t.Status == AchTransmissionStatusValues.Acknowledged
                    || t.Status == AchTransmissionStatusValues.Rejected
                    || t.Status == AchTransmissionStatusValues.Failed)));

        if (!string.IsNullOrWhiteSpace(clientIdFilter))
        {
            string clientId = clientIdFilter.Trim();
            query = query.Where(f => f.CreatedBy == clientId);
        }

        if (fileHeaderTemplateIdFilter.HasValue)
        {
            Guid templateId = fileHeaderTemplateIdFilter.Value;
            query = query.Where(f => f.AchFileHeaderTemplateId == templateId);
        }

        if (maxEffectiveEntryDateInclusive.HasValue)
        {
            DateOnly maxDate = maxEffectiveEntryDateInclusive.Value;
            query = query.Where(f => _dbContext.Batches.Any(b =>
                b.AchGeneratedFileId == f.Id && b.EffectiveEntryDate <= maxDate));
        }

        return await query
            .OrderBy(f => f.CreatedAt)
            .ThenBy(f => f.Id)
            .Take(take)
            .Select(f => f.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Guid>> ListDueRetryFileIdsAsync(
        DateTimeOffset asOfUtc,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset normalizedAsOf = asOfUtc.ToUniversalTime();
        int take = Math.Max(1, maxCount);

        var candidates = await _dbContext.FileTransmissions
            .AsNoTracking()
            .Where(t => t.Status == AchTransmissionStatusValues.RetryScheduled && t.NextRetryAt <= normalizedAsOf)
            .Join(
                _dbContext.GeneratedFiles.AsNoTracking().Where(f => f.Status == AchFileStatusValues.Generated),
                t => t.AchGeneratedFileId,
                f => f.Id,
                (t, f) => new { t.AchGeneratedFileId, t.AttemptNumber, t.NextRetryAt })
            .Where(x => !_dbContext.FileTransmissions.Any(newer =>
                newer.AchGeneratedFileId == x.AchGeneratedFileId && newer.AttemptNumber > x.AttemptNumber))
            .OrderBy(x => x.NextRetryAt)
            .ThenBy(x => x.AchGeneratedFileId)
            .Take(take)
            .Select(x => x.AchGeneratedFileId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return candidates.Distinct().ToArray();
    }

    public async Task<IReadOnlyList<AchFileTransmissionRecord>> ListPendingAcknowledgmentTransmissionsAsync(
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        int take = Math.Max(1, maxCount);
        List<AchFileTransmissionEntity> entities = await _dbContext.FileTransmissions
            .AsNoTracking()
            .Where(t => t.Status == AchTransmissionStatusValues.PendingAck)
            .OrderBy(t => t.LastAckPolledAt ?? t.CompletedAt ?? t.StartedAt)
            .ThenBy(t => t.Id)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(static e => e.ToRecord()).ToArray();
    }

    public async Task<AchTransmissionClaimResult> ClaimFileForTransmissionAsync(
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
        if (fileId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH generated file was not found.");
        }

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                IQueryable<AchGeneratedFileEntity> fileQuery = _dbContext.GeneratedFiles
                    .AsTracking()
                    .Where(f => f.Id == fileId);

                if (requiredClientId is not null)
                {
                    fileQuery = fileQuery.Where(f => f.CreatedBy == requiredClientId);
                }

                AchGeneratedFileEntity file = await fileQuery
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");

                if (!string.Equals(file.Status, AchFileStatusValues.Generated, StringComparison.Ordinal))
                {
                    throw new DomainConflictException("Only GENERATED ACH files can be claimed for transmission.");
                }

                List<AchFileTransmissionEntity> priorAttempts = await _dbContext.FileTransmissions
                    .AsNoTracking()
                    .Where(t => t.AchGeneratedFileId == fileId)
                    .OrderByDescending(t => t.AttemptNumber)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (priorAttempts.Any(static t => string.Equals(t.Status, AchTransmissionStatusValues.InProgress, StringComparison.Ordinal)))
                {
                    throw new DomainConflictException("A transmission attempt is already in progress for this file.");
                }

                int nextAttemptNumber = priorAttempts.Count == 0 ? 1 : priorAttempts[0].AttemptNumber + 1;
                if (requireRetryScheduled)
                {
                    if (priorAttempts.Count == 0
                        || !string.Equals(priorAttempts[0].Status, AchTransmissionStatusValues.RetryScheduled, StringComparison.Ordinal))
                    {
                        throw new DomainConflictException("Only files with a RETRY_SCHEDULED latest attempt can be retried.");
                    }
                }
                else if (priorAttempts.Count > 0)
                {
                    throw new DomainConflictException("This file already has transmission history. Use the retry endpoint for RETRY_SCHEDULED files.");
                }

                if (nextAttemptNumber > maxAttempts)
                {
                    throw new DomainConflictException("Maximum transmission attempts have already been reached for this file.");
                }

                file.MarkTransmitting(utcNow, actor);
                AchFileTransmissionEntity transmission = AchFileTransmissionEntity.CreateInProgress(
                    Guid.NewGuid(),
                    file.Id,
                    dispatchRunId,
                    nextAttemptNumber,
                    maxAttempts,
                    transportType,
                    utcNow,
                    file.CreatedBy,
                    actor);

                await _dbContext.FileTransmissions.AddAsync(transmission, cancellationToken).ConfigureAwait(false);
                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                AchTransmissionClaimResult result = new(transmission.ToRecord(), ToFileRecord(file));
                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("The ACH file changed state concurrently during transmission claim.");
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("A concurrent transmission attempt is already active for this file.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchFileTransmissionRecord> CompleteTransmissionAttemptAsync(
        AchTransmissionCompletionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                AchFileTransmissionEntity transmission = await _dbContext.FileTransmissions
                    .AsTracking()
                    .SingleOrDefaultAsync(t => t.Id == command.TransmissionId && t.AchGeneratedFileId == command.FileId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");

                if (!string.Equals(transmission.Status, AchTransmissionStatusValues.InProgress, StringComparison.Ordinal))
                {
                    throw new DomainConflictException("The transmission attempt is no longer IN_PROGRESS.");
                }

                AchGeneratedFileEntity file = await _dbContext.GeneratedFiles
                    .AsTracking()
                    .SingleOrDefaultAsync(f => f.Id == command.FileId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");

                switch (command.FinalTransmissionStatus)
                {
                    case AchTransmissionStatus.PendingAck:
                        transmission.MarkPendingAck(
                            command.OdfiReferenceId,
                            command.AcknowledgmentCode,
                            command.HttpStatusCode,
                            command.CompletedAtUtc,
                            command.Actor);
                        file.MarkTransmitted(command.CompletedAtUtc, command.Actor);
                        await CascadeBatchesAndPaymentsAsync(
                            file.Id,
                            AchBatchStatusValues.Transmitted,
                            AchPaymentStatusValues.Transmitted,
                            command.CascadeReason,
                            command.CompletedAtUtc,
                            command.Actor,
                            command.PaymentOutboxEventFactory,
                            cancellationToken).ConfigureAwait(false);
                        break;

                    case AchTransmissionStatus.Acknowledged:
                        transmission.MarkAcknowledged(
                            command.OdfiReferenceId,
                            command.AcknowledgmentCode,
                            command.HttpStatusCode,
                            command.AcknowledgedAtUtc ?? command.CompletedAtUtc,
                            command.Actor);
                        file.MarkAcknowledged(command.CompletedAtUtc, command.Actor);
                        await CascadeBatchesAndPaymentsAsync(
                            file.Id,
                            AchBatchStatusValues.Transmitted,
                            AchPaymentStatusValues.Transmitted,
                            command.CascadeReason,
                            command.CompletedAtUtc,
                            command.Actor,
                            command.PaymentOutboxEventFactory,
                            cancellationToken).ConfigureAwait(false);
                        break;

                    case AchTransmissionStatus.RetryScheduled:
                        if (!command.NextRetryAtUtc.HasValue)
                        {
                            throw new ArgumentException("NextRetryAtUtc is required for RETRY_SCHEDULED completions.", nameof(command));
                        }

                        transmission.MarkRetryScheduled(
                            command.ErrorCode,
                            command.ErrorMessage,
                            command.HttpStatusCode,
                            command.NextRetryAtUtc.Value,
                            command.CompletedAtUtc,
                            command.Actor);
                        file.ReturnToGenerated(command.CompletedAtUtc, command.Actor);
                        break;

                    case AchTransmissionStatus.Rejected:
                        transmission.MarkRejected(
                            command.OdfiReferenceId,
                            command.AcknowledgmentCode,
                            command.ErrorCode,
                            command.ErrorMessage,
                            command.HttpStatusCode,
                            command.CompletedAtUtc,
                            command.Actor);
                        file.MarkFailed(command.CompletedAtUtc, command.Actor);
                        await CascadeBatchesAndPaymentsAsync(
                            file.Id,
                            AchBatchStatusValues.Failed,
                            AchPaymentStatusValues.Failed,
                            command.CascadeReason,
                            command.CompletedAtUtc,
                            command.Actor,
                            command.PaymentOutboxEventFactory,
                            cancellationToken).ConfigureAwait(false);
                        break;

                    case AchTransmissionStatus.Failed:
                        transmission.MarkFailed(
                            command.ErrorCode,
                            command.ErrorMessage,
                            command.HttpStatusCode,
                            command.CompletedAtUtc,
                            command.Actor);
                        file.MarkFailed(command.CompletedAtUtc, command.Actor);
                        await CascadeBatchesAndPaymentsAsync(
                            file.Id,
                            AchBatchStatusValues.Failed,
                            AchPaymentStatusValues.Failed,
                            command.CascadeReason,
                            command.CompletedAtUtc,
                            command.Actor,
                            command.PaymentOutboxEventFactory,
                            cancellationToken).ConfigureAwait(false);
                        break;

                    default:
                        throw new ArgumentOutOfRangeException(nameof(command), command.FinalTransmissionStatus, "Unsupported final transmission status.");
                }

                if (command.ArchiveRecord is not null)
                {
                    await _dbContext.TransmittedFileArchives
                        .AddAsync(AchTransmittedFileArchiveEntity.Create(command.ArchiveRecord), cancellationToken)
                        .ConfigureAwait(false);
                }

                await AddOutboxEventsAsync(command.FileOutboxEvents, cancellationToken).ConfigureAwait(false);

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                AchFileTransmissionRecord result = transmission.ToRecord();
                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("The transmission attempt or file changed state concurrently.");
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("A unique constraint conflict occurred while completing transmission.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchFileTransmissionRecord> ApplyAcknowledgmentDecisionAsync(
        Guid transmissionId,
        string? requiredClientId,
        AchAcknowledgmentDecisionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (transmissionId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");
        }

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                IQueryable<AchFileTransmissionEntity> txQuery = _dbContext.FileTransmissions
                    .AsTracking()
                    .Where(t => t.Id == transmissionId);

                if (requiredClientId is not null)
                {
                    txQuery = txQuery.Where(t => t.CreatedBy == requiredClientId);
                }

                AchFileTransmissionEntity transmission = await txQuery
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested ACH transmission attempt was not found.");

                if (!string.Equals(transmission.Status, AchTransmissionStatusValues.PendingAck, StringComparison.Ordinal))
                {
                    throw new DomainConflictException("Only PENDING_ACK transmissions can be acknowledged or rejected.");
                }

                AchGeneratedFileEntity file = await _dbContext.GeneratedFiles
                    .AsTracking()
                    .SingleOrDefaultAsync(f => f.Id == transmission.AchGeneratedFileId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");

                if (command.Accepted)
                {
                    transmission.MarkAcknowledged(
                        command.OdfiReferenceId,
                        command.AcknowledgmentCode,
                        httpStatusCode: null,
                        command.OccurredAtUtc,
                        command.Actor);
                    file.MarkAcknowledged(command.OccurredAtUtc, command.Actor);
                }
                else
                {
                    transmission.MarkRejected(
                        command.OdfiReferenceId,
                        command.AcknowledgmentCode,
                        command.ErrorCode,
                        command.ErrorMessage,
                        httpStatusCode: null,
                        command.OccurredAtUtc,
                        command.Actor);
                    file.MarkFailed(command.OccurredAtUtc, command.Actor);
                    await CascadeBatchesAndPaymentsAsync(
                        file.Id,
                        AchBatchStatusValues.Failed,
                        AchPaymentStatusValues.Failed,
                        command.CascadeReason,
                        command.OccurredAtUtc,
                        command.Actor,
                        command.PaymentOutboxEventFactory,
                        cancellationToken).ConfigureAwait(false);
                }

                await AddOutboxEventsAsync(command.FileOutboxEvents, cancellationToken).ConfigureAwait(false);

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                AchFileTransmissionRecord result = transmission.ToRecord();
                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("The transmission acknowledgment conflicted with a concurrent update.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task TouchAcknowledgmentPolledAsync(
        Guid transmissionId,
        DateTimeOffset polledAtUtc,
        string actor,
        CancellationToken cancellationToken = default)
    {
        AchFileTransmissionEntity? entity = await _dbContext.FileTransmissions
            .AsTracking()
            .SingleOrDefaultAsync(t => t.Id == transmissionId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null || !string.Equals(entity.Status, AchTransmissionStatusValues.PendingAck, StringComparison.Ordinal))
        {
            _dbContext.ChangeTracker.Clear();
            return;
        }

        try
        {
            entity.TouchAckPolled(polledAtUtc, actor);
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Ignore benign concurrent ack update during poll timestamp touch.
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }

    public async Task<AchStaleRecoveryResult> RecoverStaleWorkAsync(
        DateTimeOffset staleTransmissionBeforeUtc,
        DateTimeOffset staleDispatchRunBeforeUtc,
        DateTimeOffset utcNow,
        string actor,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset txCutoff = staleTransmissionBeforeUtc.ToUniversalTime();
        DateTimeOffset runCutoff = staleDispatchRunBeforeUtc.ToUniversalTime();
        DateTimeOffset nowUtc = utcNow.ToUniversalTime();

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                int recoveredFiles = 0;
                int recoveredTransmissions = 0;
                int recoveredRuns = 0;
                int cascadedFailedFiles = 0;

                List<AchFileTransmissionEntity> staleTransmissions = await _dbContext.FileTransmissions
                    .AsTracking()
                    .Where(t => t.Status == AchTransmissionStatusValues.InProgress && t.StartedAt < txCutoff)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                HashSet<Guid> handledFileIds = [];
                foreach (AchFileTransmissionEntity transmission in staleTransmissions)
                {
                    handledFileIds.Add(transmission.AchGeneratedFileId);
                    AchGeneratedFileEntity? file = await _dbContext.GeneratedFiles
                        .AsTracking()
                        .SingleOrDefaultAsync(f => f.Id == transmission.AchGeneratedFileId, cancellationToken)
                        .ConfigureAwait(false);

                    if (transmission.AttemptNumber < transmission.MaxAttempts)
                    {
                        transmission.MarkRetryScheduled(
                            "WORKER_CRASH_RECOVERED",
                            "Transmission attempt recovered after worker interruption.",
                            httpStatusCode: null,
                            nowUtc,
                            nowUtc,
                            actor);
                        recoveredTransmissions++;

                        if (file is not null && string.Equals(file.Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal))
                        {
                            file.ReturnToGenerated(nowUtc, actor);
                            recoveredFiles++;
                        }
                    }
                    else
                    {
                        transmission.MarkFailed(
                            "WORKER_CRASH_EXHAUSTED",
                            "Transmission attempt exhausted after worker interruption.",
                            httpStatusCode: null,
                            nowUtc,
                            actor);
                        recoveredTransmissions++;

                        if (file is not null
                            && (string.Equals(file.Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal)
                                || string.Equals(file.Status, AchFileStatusValues.Transmitted, StringComparison.Ordinal)))
                        {
                            file.MarkFailed(nowUtc, actor);
                            cascadedFailedFiles++;

                            await CascadeBatchesAndPaymentsAsync(
                                file.Id,
                                AchBatchStatusValues.Failed,
                                AchPaymentStatusValues.Failed,
                                "Transmission exhausted after worker interruption.",
                                nowUtc,
                                actor,
                                (paymentId, clientId, fileId, status, occurredAt) => new AchOutboxEventDraft(
                                    Guid.NewGuid(),
                                    clientId,
                                    AchOutboxEventTypes.PaymentFailed,
                                    AchOutboxAggregateTypes.AchPayment,
                                    paymentId,
                                    $"payment-failed:{paymentId:D}:{transmission.Id:D}",
                                    SerializePaymentRecoveryFailedOutbox(paymentId, clientId, fileId, transmission.Id, occurredAt),
                                    occurredAt,
                                    actor),
                                cancellationToken).ConfigureAwait(false);

                            await _dbContext.OutboxEvents.AddAsync(
                                AchOutboxEventEntity.Create(
                                    Guid.NewGuid(),
                                    file.CreatedBy,
                                    AchOutboxEventTypes.AchFileTransmissionFailed,
                                    AchOutboxAggregateTypes.AchGeneratedFile,
                                    file.Id,
                                    $"file-tx-failed:{transmission.Id:D}",
                                    SerializeFileRecoveryFailedOutbox(file.Id, transmission.Id, file.CreatedBy, nowUtc),
                                    nowUtc,
                                    actor),
                                cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                // Recover orphan TRANSMITTING files that have no remaining active IN_PROGRESS transmission.
                List<AchGeneratedFileEntity> orphanFiles = await _dbContext.GeneratedFiles
                    .AsTracking()
                    .Where(f => f.Status == AchFileStatusValues.Transmitting && f.UpdatedAt < txCutoff)
                    .Where(f => !_dbContext.FileTransmissions.Any(t =>
                        t.AchGeneratedFileId == f.Id && t.Status == AchTransmissionStatusValues.InProgress))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (AchGeneratedFileEntity orphan in orphanFiles)
                {
                    if (!handledFileIds.Contains(orphan.Id))
                    {
                        orphan.ReturnToGenerated(nowUtc, actor);
                        recoveredFiles++;
                    }
                }

                List<AchDispatchRunEntity> staleRuns = await _dbContext.DispatchRuns
                    .AsTracking()
                    .Where(r => r.Status == AchDispatchRunStatusValues.InProgress && r.StartedAt < runCutoff)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (AchDispatchRunEntity run in staleRuns)
                {
                    run.MarkFailed("Dispatch run recovered after worker interruption.", nowUtc, actor);
                    recoveredRuns++;
                }

                if (recoveredFiles > 0 || recoveredTransmissions > 0 || recoveredRuns > 0 || cascadedFailedFiles > 0)
                {
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();

                return new AchStaleRecoveryResult(
                    recoveredFiles,
                    recoveredTransmissions,
                    recoveredRuns,
                    cascadedFailedFiles,
                    nowUtc);
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchFileTransmissionRecord?> FindTransmissionByIdAsync(
        Guid transmissionId,
        string? requiredClientId,
        CancellationToken cancellationToken = default)
    {
        if (transmissionId == Guid.Empty)
        {
            return null;
        }

        IQueryable<AchFileTransmissionEntity> query = _dbContext.FileTransmissions
            .AsNoTracking()
            .Where(t => t.Id == transmissionId);

        if (requiredClientId is not null)
        {
            query = query.Where(t => t.CreatedBy == requiredClientId);
        }

        AchFileTransmissionEntity? entity = await query.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return entity?.ToRecord();
    }

    public Task<string?> FindFileNameAsync(
        Guid fileId,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            return Task.FromResult<string?>(null);
        }

        return _dbContext.GeneratedFiles
            .AsNoTracking()
            .Where(f => f.Id == fileId)
            .Select(f => (string?)f.FileName)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(
        string? requiredClientId,
        AchTransmissionListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchFileTransmissionEntity> query = _dbContext.FileTransmissions.AsNoTracking();
        if (requiredClientId is not null)
        {
            query = query.Where(t => t.CreatedBy == requiredClientId);
        }

        if (filter.AchGeneratedFileId.HasValue)
        {
            Guid fileId = filter.AchGeneratedFileId.Value;
            query = query.Where(t => t.AchGeneratedFileId == fileId);
        }

        if (filter.AchDispatchRunId.HasValue)
        {
            Guid runId = filter.AchDispatchRunId.Value;
            query = query.Where(t => t.AchDispatchRunId == runId);
        }

        if (filter.Status.HasValue)
        {
            string status = AchTransmissionStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(t => t.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.TransportType))
        {
            string transportType = OdfiTransportTypeValues.Normalize(filter.TransportType);
            query = query.Where(t => t.TransportType == transportType);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            t => new AchFileTransmissionRecord(
                t.Id,
                t.AchGeneratedFileId,
                t.AchDispatchRunId,
                t.AttemptNumber,
                t.MaxAttempts,
                t.TransportType,
                AchTransmissionStatusValues.FromStorageValue(t.Status),
                t.OdfiReferenceId,
                t.AcknowledgmentCode,
                t.HttpStatusCode,
                t.ErrorCode,
                t.ErrorMessage,
                t.StartedAt,
                t.CompletedAt,
                t.AcknowledgedAt,
                t.NextRetryAt,
                t.LastAckPolledAt,
                t.CreatedAt,
                t.CreatedBy,
                t.UpdatedAt,
                t.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<AchTransmittedFileArchiveRecord?> FindArchiveByIdAsync(
        Guid archiveId,
        string? requiredClientId,
        CancellationToken cancellationToken = default)
    {
        if (archiveId == Guid.Empty)
        {
            return null;
        }

        IQueryable<AchTransmittedFileArchiveEntity> query = _dbContext.TransmittedFileArchives
            .AsNoTracking()
            .Where(a => a.Id == archiveId);

        if (requiredClientId is not null)
        {
            query = query.Where(a => a.CreatedBy == requiredClientId);
        }

        AchTransmittedFileArchiveEntity? entity = await query.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return entity?.ToRecord();
    }

    public Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(
        string? requiredClientId,
        AchTransmittedFileArchiveListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchTransmittedFileArchiveEntity> query = _dbContext.TransmittedFileArchives.AsNoTracking();
        if (requiredClientId is not null)
        {
            query = query.Where(a => a.CreatedBy == requiredClientId);
        }

        if (filter.AchGeneratedFileId.HasValue)
        {
            Guid fileId = filter.AchGeneratedFileId.Value;
            query = query.Where(a => a.AchGeneratedFileId == fileId);
        }

        if (filter.AchFileTransmissionId.HasValue)
        {
            Guid txId = filter.AchFileTransmissionId.Value;
            query = query.Where(a => a.AchFileTransmissionId == txId);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            a => new AchTransmittedFileArchiveRecord(
                a.Id,
                a.AchGeneratedFileId,
                a.AchFileTransmissionId,
                a.FileName,
                a.TransportType,
                a.StorageProvider,
                a.StorageReference,
                a.EncryptionKeyVersion,
                a.ContentSha256,
                a.ContentByteLength,
                a.ArchivedAt,
                a.CreatedAt,
                a.CreatedBy,
                a.UpdatedAt,
                a.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    private async Task CascadeBatchesAndPaymentsAsync(
        Guid fileId,
        string targetBatchStatus,
        string targetPaymentStatus,
        string reason,
        DateTimeOffset occurredAtUtc,
        string actor,
        Func<Guid, string, Guid, string, DateTimeOffset, AchOutboxEventDraft>? paymentOutboxFactory,
        CancellationToken cancellationToken)
    {
        List<AchBatchEntity> batches = await _dbContext.Batches
            .AsTracking()
            .Where(b => b.AchGeneratedFileId == fileId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (AchBatchEntity batch in batches)
        {
            if (string.Equals(targetBatchStatus, AchBatchStatusValues.Transmitted, StringComparison.Ordinal)
                && string.Equals(batch.Status, AchBatchStatusValues.FileGenerated, StringComparison.Ordinal))
            {
                batch.MarkTransmitted(occurredAtUtc, actor);
            }
            else if (string.Equals(targetBatchStatus, AchBatchStatusValues.Failed, StringComparison.Ordinal)
                && (string.Equals(batch.Status, AchBatchStatusValues.FileGenerated, StringComparison.Ordinal)
                    || string.Equals(batch.Status, AchBatchStatusValues.Transmitted, StringComparison.Ordinal)))
            {
                batch.MarkFailed(occurredAtUtc, actor);
            }
        }

        List<AchPaymentEntity> payments = await _dbContext.Payments
            .AsTracking()
            .Where(p => p.AchGeneratedFileId == fileId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (AchPaymentEntity payment in payments)
        {
            string previousStatus = payment.Status;
            bool shouldTransition = string.Equals(targetPaymentStatus, AchPaymentStatusValues.Transmitted, StringComparison.Ordinal)
                ? string.Equals(previousStatus, AchPaymentStatusValues.FileGenerated, StringComparison.Ordinal)
                : string.Equals(previousStatus, AchPaymentStatusValues.FileGenerated, StringComparison.Ordinal)
                  || string.Equals(previousStatus, AchPaymentStatusValues.Transmitted, StringComparison.Ordinal);

            if (!shouldTransition)
            {
                continue;
            }

            payment.TransitionStatus(previousStatus, targetPaymentStatus, occurredAtUtc, actor, cancellationReason: null);
            await _dbContext.PaymentStateHistory.AddAsync(
                AchPaymentStateHistoryEntity.Create(
                    Guid.NewGuid(),
                    payment.Id,
                    payment.StateSequence,
                    previousStatus,
                    targetPaymentStatus,
                    TruncateReason(reason),
                    occurredAtUtc,
                    actor,
                    actor),
                cancellationToken).ConfigureAwait(false);

            if (paymentOutboxFactory is not null)
            {
                AchOutboxEventDraft draft = paymentOutboxFactory(payment.Id, payment.CreatedBy, fileId, targetPaymentStatus, occurredAtUtc);
                await _dbContext.OutboxEvents.AddAsync(
                    AchOutboxEventEntity.Create(
                        draft.Id,
                        draft.ClientId,
                        draft.EventType,
                        draft.AggregateType,
                        draft.AggregateId,
                        draft.IdempotencyKey,
                        draft.PayloadJson,
                        draft.CreatedAtUtc,
                        draft.CreatedBy),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task AddOutboxEventsAsync(
        IReadOnlyList<AchOutboxEventDraft> events,
        CancellationToken cancellationToken)
    {
        foreach (AchOutboxEventDraft draft in events)
        {
            await _dbContext.OutboxEvents.AddAsync(
                AchOutboxEventEntity.Create(
                    draft.Id,
                    draft.ClientId,
                    draft.EventType,
                    draft.AggregateType,
                    draft.AggregateId,
                    draft.IdempotencyKey,
                    draft.PayloadJson,
                    draft.CreatedAtUtc,
                    draft.CreatedBy),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static AchGeneratedFileRecord ToFileRecord(AchGeneratedFileEntity entity)
    {
        return new AchGeneratedFileRecord(
            entity.Id,
            entity.AchFileHeaderTemplateId,
            entity.FileName,
            entity.ImmediateDestination,
            entity.ImmediateOrigin,
            entity.ImmediateDestinationName,
            entity.ImmediateOriginName,
            entity.ReferenceCode,
            entity.FileCreationDate,
            entity.FileCreationTime,
            entity.FileIdModifier,
            entity.BatchCount,
            entity.BlockCount,
            entity.EntryAddendaCount,
            entity.EntryHash,
            entity.TotalDebitCents,
            entity.TotalCreditCents,
            entity.TotalLineCount,
            AchFileStatusValues.FromStorageValue(entity.Status),
            entity.StorageProvider,
            entity.StorageReference,
            entity.EncryptionKeyVersion,
            entity.ContentSha256,
            entity.ContentByteLength,
            entity.GeneratedAt,
            entity.CreatedAt,
            entity.CreatedBy,
            entity.UpdatedAt,
            entity.UpdatedBy);
    }

    private static string SerializeFileRecoveryFailedOutbox(Guid fileId, Guid transmissionId, string clientId, DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            fileId = fileId.ToString("D"),
            transmissionId = transmissionId.ToString("D"),
            clientId,
            status = "FAILED",
            errorCode = "WORKER_CRASH_EXHAUSTED",
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    private static string SerializePaymentRecoveryFailedOutbox(
        Guid paymentId,
        string clientId,
        Guid fileId,
        Guid transmissionId,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            clientId,
            achGeneratedFileId = fileId.ToString("D"),
            achFileTransmissionId = transmissionId.ToString("D"),
            status = "FAILED",
            errorCode = "WORKER_CRASH_EXHAUSTED",
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    private static string TruncateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return "Transmission lifecycle transition.";
        }

        string trimmed = reason.Trim();
        return trimmed.Length <= PersistenceConstants.MaxCancellationReasonLength
            ? trimmed
            : trimmed[..PersistenceConstants.MaxCancellationReasonLength];
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.InnerException is SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }

    private static async Task TryRollbackAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
        }
        catch (SqlException)
        {
        }
    }
}
