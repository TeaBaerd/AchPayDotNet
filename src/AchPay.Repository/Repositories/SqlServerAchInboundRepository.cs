using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchInboundRepository : IAchInboundRepository
{
    private static readonly HashSet<string> HoldTriggeringNocCodes = new(StringComparer.Ordinal)
    {
        "C01", "C02", "C03", "C04", "C05", "C06", "C07"
    };

    private static readonly string[] OriginatedDebitStatuses =
    [
        AchPaymentStatusValues.Transmitted,
        AchPaymentStatusValues.Settled,
        AchPaymentStatusValues.Returned
    ];

    private readonly AchPayDbContext _dbContext;
    private readonly IAdvisoryLockProvider _advisoryLockProvider;
    private readonly IKeysetCursorCodec _cursorCodec;

    public SqlServerAchInboundRepository(
        AchPayDbContext dbContext,
        IAdvisoryLockProvider advisoryLockProvider,
        IKeysetCursorCodec cursorCodec)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _advisoryLockProvider = advisoryLockProvider ?? throw new ArgumentNullException(nameof(advisoryLockProvider));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
    }

    public async Task<AchInboundFileRecord?> FindFileByContentSha256Async(
        string clientId,
        string contentSha256,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentSha256);

        string normalizedHash = contentSha256.Trim().ToLowerInvariant();
        AchInboundFileEntity? entity = await _dbContext.InboundFiles
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.CreatedBy == clientId && f.ContentSha256 == normalizedHash, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToRecord();
    }

    public async Task<AchInboundFileRecord> RecordFailedFileAsync(
        AchInboundFileRecord failedFile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(failedFile);

        AchInboundFileEntity entity = AchInboundFileEntity.Create(failedFile, 0, 0);
        try
        {
            await _dbContext.InboundFiles.AddAsync(entity, cancellationToken).ConfigureAwait(false);
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchInboundFileRecord saved = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return saved;
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, PersistenceConstants.InboundFileContentSha256UniqueIndexName))
        {
            _dbContext.ChangeTracker.Clear();
            AchInboundFileEntity? existing = await _dbContext.InboundFiles
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    f => f.CreatedBy == failedFile.CreatedBy && f.ContentSha256 == entity.ContentSha256,
                    cancellationToken)
                .ConfigureAwait(false);

            return existing?.ToRecord()
                ?? throw new DomainConflictException("An inbound file with the same SHA-256 hash has already been recorded.");
        }
    }

    public async Task<IngestAchInboundFileResult?> GetReplayResultByFileIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (inboundFileId == Guid.Empty)
        {
            return null;
        }

        AchInboundFileEntity? file = await _dbContext.InboundFiles
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == inboundFileId && f.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (file is null)
        {
            return null;
        }

        return await LoadReplayResultAsync(file, clientId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IngestAchInboundFileResult> IngestProcessedFileAtomicAsync(
        IngestAchInboundFilePackage package,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(package.File);
        ArgumentException.ThrowIfNullOrWhiteSpace(package.Actor);

        string clientId = package.File.CreatedBy;
        string normalizedHash = package.File.ContentSha256.Trim().ToLowerInvariant();
        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();

        return await executionStrategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(
                        $"{AchInboundConstants.AdvisoryLockPrefix}{clientId}",
                        package.AdvisoryLockTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);

                AchInboundFileEntity? existingFile = await _dbContext.InboundFiles
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        f => f.CreatedBy == clientId && f.ContentSha256 == normalizedHash,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingFile is not null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return await LoadReplayResultAsync(existingFile, clientId, cancellationToken).ConfigureAwait(false);
                }

                // Collect all referenced trace numbers once to eliminate N+1 queries.
                HashSet<string> traceNumbers = new(StringComparer.Ordinal);
                foreach (PreparedInboundReturnCommand ret in package.Returns)
                {
                    traceNumbers.Add(ret.OriginalTraceNumber);
                }

                foreach (PreparedInboundNocCommand noc in package.Nocs)
                {
                    traceNumbers.Add(noc.OriginalTraceNumber);
                }

                foreach (PreparedInboundSettlementCommand settlement in package.Settlements)
                {
                    traceNumbers.Add(settlement.TraceNumber);
                }

                Dictionary<string, AchFileTraceMappingEntity> mappingsByTrace = [];
                Dictionary<Guid, AchPaymentEntity> paymentsById = [];
                HashSet<(Guid AccountTokenId, string HoldType)> activeHoldKeys = [];

                if (traceNumbers.Count > 0)
                {
                    List<AchFileTraceMappingEntity> mappings = await _dbContext.FileTraceMappings
                        .AsNoTracking()
                        .Where(m => m.CreatedBy == clientId && traceNumbers.Contains(m.TraceNumber))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (AchFileTraceMappingEntity mapping in mappings)
                    {
                        mappingsByTrace[mapping.TraceNumber] = mapping;
                    }

                    Guid[] paymentIds = mappings.Select(static m => m.AchPaymentId).Distinct().ToArray();
                    if (paymentIds.Length > 0)
                    {
                        List<AchPaymentEntity> payments = await _dbContext.Payments
                            .AsTracking()
                            .Where(p => p.CreatedBy == clientId && paymentIds.Contains(p.Id))
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        foreach (AchPaymentEntity payment in payments)
                        {
                            paymentsById[payment.Id] = payment;
                        }

                        Guid[] tokenIds = payments.Select(static p => p.AccountTokenId).Distinct().ToArray();
                        if (tokenIds.Length > 0)
                        {
                            var existingHolds = await _dbContext.ComplianceHolds
                                .AsNoTracking()
                                .Where(h => h.CreatedBy == clientId
                                    && h.Status == AchComplianceHoldStatusValues.Active
                                    && tokenIds.Contains(h.AccountTokenId))
                                .Select(static h => new { h.AccountTokenId, h.HoldType })
                                .ToListAsync(cancellationToken)
                                .ConfigureAwait(false);

                            foreach (var hold in existingHolds)
                            {
                                activeHoldKeys.Add((hold.AccountTokenId, hold.HoldType));
                            }
                        }
                    }
                }

                int matchedCount = 0;
                int unmatchedCount = 0;
                int holdsCreatedCount = 0;
                HashSet<Guid> affectedBatchIds = [];

                List<AchReturnEntity> returnEntities = new(package.Returns.Count);
                List<AchNotificationOfChangeEntity> nocEntities = new(package.Nocs.Count);
                List<AchSettlementEntity> settlementEntities = new(package.Settlements.Count);
                List<AchComplianceHoldEntity> holdEntities = [];
                List<AchPaymentStateHistoryEntity> historyEntities = [];
                List<AchOutboxEventEntity> outboxEntities = [];

                // Process returns before settlements so a payment returned in the same file never transitions to SETTLED.
                foreach (PreparedInboundReturnCommand ret in package.Returns)
                {
                    AchInboundMatchStatus matchStatus;
                    Guid? matchedPaymentId = null;
                    Guid? matchedTokenId = null;
                    Guid? matchedBatchId = null;
                    Guid? matchedFileId = null;

                    if (mappingsByTrace.TryGetValue(ret.OriginalTraceNumber, out AchFileTraceMappingEntity? mapping)
                        && paymentsById.TryGetValue(mapping.AchPaymentId, out AchPaymentEntity? payment))
                    {
                        matchedPaymentId = payment.Id;
                        matchedTokenId = payment.AccountTokenId;
                        matchedBatchId = payment.AchBatchId;
                        matchedFileId = payment.AchGeneratedFileId;

                        if (string.Equals(payment.Status, AchPaymentStatusValues.Transmitted, StringComparison.Ordinal)
                            || string.Equals(payment.Status, AchPaymentStatusValues.Settled, StringComparison.Ordinal))
                        {
                            string previousStatus = payment.Status;
                            payment.TransitionStatus(
                                previousStatus,
                                AchPaymentStatusValues.Returned,
                                package.ProcessedAtUtc,
                                package.Actor,
                                cancellationReason: null);

                            historyEntities.Add(AchPaymentStateHistoryEntity.Create(
                                Guid.NewGuid(),
                                payment.Id,
                                payment.StateSequence,
                                previousStatus,
                                AchPaymentStatusValues.Returned,
                                $"Inbound return {ret.ReturnReasonCode} (trace {ret.OriginalTraceNumber}).",
                                package.ProcessedAtUtc,
                                package.Actor,
                                clientId));

                            matchStatus = AchInboundMatchStatus.Matched;
                            matchedCount++;

                            if (payment.AchBatchId.HasValue)
                            {
                                affectedBatchIds.Add(payment.AchBatchId.Value);
                            }

                            outboxEntities.Add(AchOutboxEventEntity.Create(
                                Guid.NewGuid(),
                                clientId,
                                AchOutboxEventTypes.PaymentReturned,
                                AchOutboxAggregateTypes.AchPayment,
                                payment.Id,
                                $"payment-returned:{ret.Id:D}",
                                SerializePaymentReturnedOutbox(
                                    payment.Id,
                                    ret.Id,
                                    clientId,
                                    ret.ReturnReasonCode,
                                    AchReturnCategoryValues.ToStorageValue(ret.ReturnCategory),
                                    ret.AmountCents,
                                    ret.OriginalTraceNumber,
                                    package.ProcessedAtUtc),
                                package.ProcessedAtUtc,
                                package.Actor));
                        }
                        else if (string.Equals(payment.Status, AchPaymentStatusValues.Returned, StringComparison.Ordinal))
                        {
                            matchStatus = AchInboundMatchStatus.AlreadyProcessed;
                            unmatchedCount++;
                        }
                        else
                        {
                            matchStatus = AchInboundMatchStatus.InvalidPaymentState;
                            unmatchedCount++;
                        }
                    }
                    else
                    {
                        matchStatus = AchInboundMatchStatus.Unmatched;
                        unmatchedCount++;
                    }

                    AchReturnEntity returnEntity = AchReturnEntity.Create(
                        ret.Id,
                        package.File.Id,
                        matchedPaymentId,
                        matchedTokenId,
                        matchedBatchId,
                        matchedFileId,
                        ret.OriginalTraceNumber,
                        ret.ReturnTraceNumber,
                        ret.ReturnReasonCode,
                        ret.ReturnCategory,
                        ret.TransactionCode,
                        ret.PaymentDirection,
                        ret.AmountCents,
                        ret.DateOfDeath,
                        ret.OriginalRdfiIdentification,
                        ret.AddendaInformation,
                        matchStatus,
                        package.ProcessedAtUtc,
                        clientId);
                    returnEntities.Add(returnEntity);

                    if (matchStatus == AchInboundMatchStatus.Matched
                        && matchedTokenId.HasValue
                        && ret.HoldType.HasValue)
                    {
                        string holdTypeStorage = AchComplianceHoldTypeValues.ToStorageValue(ret.HoldType.Value);
                        if (activeHoldKeys.Add((matchedTokenId.Value, holdTypeStorage)))
                        {
                            holdEntities.Add(AchComplianceHoldEntity.Create(
                                Guid.NewGuid(),
                                matchedTokenId.Value,
                                ret.HoldType.Value,
                                ret.ReturnReasonCode,
                                ret.HoldBlocksDebits,
                                ret.HoldBlocksCredits,
                                sourceReturnId: returnEntity.Id,
                                sourceNocId: null,
                                package.ProcessedAtUtc,
                                clientId));
                            holdsCreatedCount++;
                        }
                    }
                }

                foreach (PreparedInboundNocCommand noc in package.Nocs)
                {
                    AchInboundMatchStatus matchStatus;
                    Guid? matchedPaymentId = null;
                    Guid? matchedTokenId = null;

                    if (mappingsByTrace.TryGetValue(noc.OriginalTraceNumber, out AchFileTraceMappingEntity? mapping)
                        && paymentsById.TryGetValue(mapping.AchPaymentId, out AchPaymentEntity? payment))
                    {
                        matchedPaymentId = payment.Id;
                        matchedTokenId = payment.AccountTokenId;
                        matchStatus = AchInboundMatchStatus.Matched;
                        matchedCount++;

                        outboxEntities.Add(AchOutboxEventEntity.Create(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.AccountNocReceived,
                            AchOutboxAggregateTypes.AchNotificationOfChange,
                            noc.Id,
                            $"account-noc-received:{noc.Id:D}",
                            SerializeAccountNocReceivedOutbox(
                                noc.Id,
                                payment.Id,
                                clientId,
                                noc.ChangeCode,
                                noc.ComplianceDeadlineDate,
                                noc.OriginalTraceNumber,
                                package.ProcessedAtUtc),
                            package.ProcessedAtUtc,
                            package.Actor));
                    }
                    else
                    {
                        matchStatus = AchInboundMatchStatus.Unmatched;
                        unmatchedCount++;
                    }

                    AchNotificationOfChangeEntity nocEntity = AchNotificationOfChangeEntity.Create(
                        noc.Id,
                        package.File.Id,
                        matchedPaymentId,
                        matchedTokenId,
                        noc.OriginalTraceNumber,
                        noc.NocTraceNumber,
                        noc.ChangeCode,
                        noc.OriginalRdfiIdentification,
                        noc.CorrectedDataEncrypted,
                        noc.EncryptionKeyVersion,
                        noc.MaskedCorrectedAccountNumber,
                        noc.CorrectedRoutingNumber,
                        noc.CorrectedAccountType,
                        noc.CorrectedTransactionCode,
                        noc.MaskedCorrectedDataSummary,
                        noc.ComplianceDeadlineDate,
                        matchStatus,
                        package.ProcessedAtUtc,
                        clientId);
                    nocEntities.Add(nocEntity);

                    if (matchStatus == AchInboundMatchStatus.Matched
                        && matchedTokenId.HasValue
                        && noc.TriggersComplianceHold)
                    {
                        if (activeHoldKeys.Add((matchedTokenId.Value, AchComplianceHoldTypeValues.NocCorrectionRequired)))
                        {
                            holdEntities.Add(AchComplianceHoldEntity.Create(
                                Guid.NewGuid(),
                                matchedTokenId.Value,
                                AchComplianceHoldType.NocCorrectionRequired,
                                noc.ChangeCode,
                                blocksDebits: true,
                                blocksCredits: true,
                                sourceReturnId: null,
                                sourceNocId: nocEntity.Id,
                                package.ProcessedAtUtc,
                                clientId));
                            holdsCreatedCount++;
                        }
                    }
                }

                foreach (PreparedInboundSettlementCommand settlement in package.Settlements)
                {
                    AchInboundMatchStatus matchStatus;
                    Guid? matchedPaymentId = null;
                    Guid? matchedBatchId = null;
                    Guid? matchedFileId = null;

                    if (mappingsByTrace.TryGetValue(settlement.TraceNumber, out AchFileTraceMappingEntity? mapping)
                        && paymentsById.TryGetValue(mapping.AchPaymentId, out AchPaymentEntity? payment))
                    {
                        matchedPaymentId = payment.Id;
                        matchedBatchId = payment.AchBatchId;
                        matchedFileId = payment.AchGeneratedFileId;

                        if (string.Equals(payment.Status, AchPaymentStatusValues.Transmitted, StringComparison.Ordinal))
                        {
                            payment.TransitionStatus(
                                AchPaymentStatusValues.Transmitted,
                                AchPaymentStatusValues.Settled,
                                package.ProcessedAtUtc,
                                package.Actor,
                                cancellationReason: null);

                            historyEntities.Add(AchPaymentStateHistoryEntity.Create(
                                Guid.NewGuid(),
                                payment.Id,
                                payment.StateSequence,
                                AchPaymentStatusValues.Transmitted,
                                AchPaymentStatusValues.Settled,
                                $"Settled via inbound file (trace {settlement.TraceNumber}).",
                                package.ProcessedAtUtc,
                                package.Actor,
                                clientId));

                            matchStatus = AchInboundMatchStatus.Matched;
                            matchedCount++;

                            if (payment.AchBatchId.HasValue)
                            {
                                affectedBatchIds.Add(payment.AchBatchId.Value);
                            }

                            outboxEntities.Add(AchOutboxEventEntity.Create(
                                Guid.NewGuid(),
                                clientId,
                                AchOutboxEventTypes.PaymentSettled,
                                AchOutboxAggregateTypes.AchPayment,
                                payment.Id,
                                $"payment-settled:{payment.Id:D}",
                                SerializePaymentSettledOutbox(
                                    payment.Id,
                                    settlement.Id,
                                    clientId,
                                    settlement.AmountCents,
                                    settlement.SettlementDate,
                                    settlement.TraceNumber,
                                    AchSettlementSourceValues.InboundFile,
                                    package.ProcessedAtUtc),
                                package.ProcessedAtUtc,
                                package.Actor));
                        }
                        else if (string.Equals(payment.Status, AchPaymentStatusValues.Settled, StringComparison.Ordinal))
                        {
                            matchStatus = AchInboundMatchStatus.AlreadyProcessed;
                            unmatchedCount++;
                        }
                        else
                        {
                            matchStatus = AchInboundMatchStatus.InvalidPaymentState;
                            unmatchedCount++;
                        }
                    }
                    else
                    {
                        matchStatus = AchInboundMatchStatus.Unmatched;
                        unmatchedCount++;
                    }

                    settlementEntities.Add(AchSettlementEntity.Create(
                        settlement.Id,
                        package.File.Id,
                        matchedPaymentId,
                        matchedBatchId,
                        matchedFileId,
                        settlement.TraceNumber,
                        settlement.AmountCents,
                        settlement.SettlementDate,
                        AchSettlementSource.InboundFile,
                        odfiReferenceId: null,
                        matchStatus,
                        package.ProcessedAtUtc,
                        clientId));
                }

                // Finalize file counts before saving so counts match processed results atomically.
                AchInboundFileEntity fileEntity = AchInboundFileEntity.Create(package.File, matchedCount, unmatchedCount);

                await _dbContext.InboundFiles.AddAsync(fileEntity, cancellationToken).ConfigureAwait(false);
                if (returnEntities.Count > 0)
                {
                    await _dbContext.Returns.AddRangeAsync(returnEntities, cancellationToken).ConfigureAwait(false);
                }

                if (nocEntities.Count > 0)
                {
                    await _dbContext.NotificationsOfChange.AddRangeAsync(nocEntities, cancellationToken).ConfigureAwait(false);
                }

                if (settlementEntities.Count > 0)
                {
                    await _dbContext.Settlements.AddRangeAsync(settlementEntities, cancellationToken).ConfigureAwait(false);
                }

                if (holdEntities.Count > 0)
                {
                    await _dbContext.ComplianceHolds.AddRangeAsync(holdEntities, cancellationToken).ConfigureAwait(false);
                }

                if (historyEntities.Count > 0)
                {
                    await _dbContext.PaymentStateHistory.AddRangeAsync(historyEntities, cancellationToken).ConfigureAwait(false);
                }

                if (outboxEntities.Count > 0)
                {
                    await _dbContext.OutboxEvents.AddRangeAsync(outboxEntities, cancellationToken).ConfigureAwait(false);
                }

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                IReadOnlyList<Guid> settledBatchIds = await RollupSettledBatchesAsync(
                    clientId,
                    affectedBatchIds,
                    package.ProcessedAtUtc,
                    package.Actor,
                    cancellationToken).ConfigureAwait(false);

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                IngestAchInboundFileResult result = new(
                    fileEntity.ToRecord(),
                    IsReplay: false,
                    returnEntities.Select(static r => r.ToRecord()).ToArray(),
                    nocEntities.Select(static n => n.ToRecord()).ToArray(),
                    settlementEntities.Select(static s => s.ToRecord()).ToArray(),
                    holdsCreatedCount,
                    settledBatchIds);

                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, PersistenceConstants.InboundFileContentSha256UniqueIndexName))
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();

                AchInboundFileEntity? existingFile = await _dbContext.InboundFiles
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        f => f.CreatedBy == clientId && f.ContentSha256 == normalizedHash,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingFile is not null)
                {
                    return await LoadReplayResultAsync(existingFile, clientId, cancellationToken).ConfigureAwait(false);
                }

                throw new DomainConflictException("An inbound file with the same SHA-256 hash has already been processed.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("One or more payments or batches were modified concurrently.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<ConfirmAchSettlementsResult> ConfirmSettlementsAtomicAsync(
        string clientId,
        ConfirmAchSettlementsInput input,
        DateOnly settlementDate,
        TimeSpan advisoryLockTimeout,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(input);

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(
                        $"{AchInboundConstants.AdvisoryLockPrefix}{clientId}",
                        advisoryLockTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (input.AchGeneratedFileId.HasValue)
                {
                    bool fileExists = await _dbContext.GeneratedFiles
                        .AsNoTracking()
                        .AnyAsync(f => f.Id == input.AchGeneratedFileId.Value && f.CreatedBy == clientId, cancellationToken)
                        .ConfigureAwait(false);

                    if (!fileExists)
                    {
                        throw new ResourceNotFoundException("The requested ACH generated file was not found.");
                    }
                }

                if (input.AchBatchId.HasValue)
                {
                    AchBatchEntity? batch = await _dbContext.Batches
                        .AsNoTracking()
                        .SingleOrDefaultAsync(b => b.Id == input.AchBatchId.Value && b.CreatedBy == clientId, cancellationToken)
                        .ConfigureAwait(false);

                    if (batch is null)
                    {
                        throw new ResourceNotFoundException("The requested ACH batch was not found.");
                    }

                    if (input.AchGeneratedFileId.HasValue && batch.AchGeneratedFileId != input.AchGeneratedFileId.Value)
                    {
                        throw new BusinessRuleViolationException(
                            "Invalid settlement confirmation target.",
                            [
                                new BusinessRuleViolation(
                                    "achBatchId",
                                    "BATCH_FILE_MISMATCH",
                                    "The specified batch does not belong to the specified generated file.")
                            ]);
                    }
                }

                HashSet<Guid> targetPaymentIds = [];

                if (input.PaymentIds is { Count: > 0 })
                {
                    Guid[] distinctPaymentIds = input.PaymentIds.Distinct().ToArray();
                    List<Guid> foundIds = await _dbContext.Payments
                        .AsNoTracking()
                        .Where(p => p.CreatedBy == clientId && distinctPaymentIds.Contains(p.Id))
                        .Select(static p => p.Id)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (foundIds.Count != distinctPaymentIds.Length)
                    {
                        throw new ResourceNotFoundException("One or more specified ACH payments were not found.");
                    }

                    foreach (Guid id in foundIds)
                    {
                        targetPaymentIds.Add(id);
                    }
                }

                if (input.TraceNumbers is { Count: > 0 })
                {
                    string[] distinctTraces = input.TraceNumbers.Distinct(StringComparer.Ordinal).ToArray();
                    List<AchFileTraceMappingEntity> foundMappings = await _dbContext.FileTraceMappings
                        .AsNoTracking()
                        .Where(m => m.CreatedBy == clientId && distinctTraces.Contains(m.TraceNumber))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (foundMappings.Count != distinctTraces.Length)
                    {
                        throw new ResourceNotFoundException("One or more specified trace numbers were not found.");
                    }

                    foreach (AchFileTraceMappingEntity mapping in foundMappings)
                    {
                        targetPaymentIds.Add(mapping.AchPaymentId);
                    }
                }

                if (input.AchBatchId.HasValue)
                {
                    List<Guid> batchPaymentIds = await _dbContext.Payments
                        .AsNoTracking()
                        .Where(p => p.CreatedBy == clientId && p.AchBatchId == input.AchBatchId.Value)
                        .Select(static p => p.Id)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (Guid id in batchPaymentIds)
                    {
                        targetPaymentIds.Add(id);
                    }
                }
                else if (input.AchGeneratedFileId.HasValue)
                {
                    List<Guid> filePaymentIds = await _dbContext.Payments
                        .AsNoTracking()
                        .Where(p => p.CreatedBy == clientId && p.AchGeneratedFileId == input.AchGeneratedFileId.Value)
                        .Select(static p => p.Id)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (Guid id in filePaymentIds)
                    {
                        targetPaymentIds.Add(id);
                    }
                }

                if (targetPaymentIds.Count == 0)
                {
                    throw new DomainConflictException("No transmitted payments are eligible for settlement confirmation.");
                }

                Guid[] resolvedIds = targetPaymentIds.ToArray();
                List<AchPaymentEntity> targetPayments = await _dbContext.Payments
                    .AsTracking()
                    .Where(p => p.CreatedBy == clientId && resolvedIds.Contains(p.Id))
                    .OrderBy(static p => p.CreatedAt)
                    .ThenBy(static p => p.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                int settledCount = 0;
                int alreadySettledCount = 0;
                int skippedCount = 0;
                HashSet<Guid> affectedBatchIds = [];
                List<AchSettlementEntity> newSettlements = [];
                List<AchPaymentStateHistoryEntity> historyEntities = [];
                List<AchOutboxEventEntity> outboxEntities = [];

                foreach (AchPaymentEntity payment in targetPayments)
                {
                    if (string.Equals(payment.Status, AchPaymentStatusValues.Transmitted, StringComparison.Ordinal))
                    {
                        payment.TransitionStatus(
                            AchPaymentStatusValues.Transmitted,
                            AchPaymentStatusValues.Settled,
                            utcNow,
                            clientId,
                            cancellationReason: null);

                        historyEntities.Add(AchPaymentStateHistoryEntity.Create(
                            Guid.NewGuid(),
                            payment.Id,
                            payment.StateSequence,
                            AchPaymentStatusValues.Transmitted,
                            AchPaymentStatusValues.Settled,
                            "Settled via manual ODFI settlement confirmation.",
                            utcNow,
                            clientId,
                            clientId));

                        AchSettlementEntity settlement = AchSettlementEntity.Create(
                            Guid.NewGuid(),
                            achInboundFileId: null,
                            payment.Id,
                            payment.AchBatchId,
                            payment.AchGeneratedFileId,
                            payment.TraceNumber!,
                            payment.AmountCents,
                            settlementDate,
                            AchSettlementSource.ManualConfirmation,
                            input.OdfiReferenceId,
                            AchInboundMatchStatus.Matched,
                            utcNow,
                            clientId);
                        newSettlements.Add(settlement);

                        outboxEntities.Add(AchOutboxEventEntity.Create(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.PaymentSettled,
                            AchOutboxAggregateTypes.AchPayment,
                            payment.Id,
                            $"payment-settled:{payment.Id:D}",
                            SerializePaymentSettledOutbox(
                                payment.Id,
                                settlement.Id,
                                clientId,
                                payment.AmountCents,
                                settlementDate,
                                payment.TraceNumber!,
                                AchSettlementSourceValues.ManualConfirmation,
                                utcNow),
                            utcNow,
                            clientId));

                        if (payment.AchBatchId.HasValue)
                        {
                            affectedBatchIds.Add(payment.AchBatchId.Value);
                        }

                        settledCount++;
                    }
                    else if (string.Equals(payment.Status, AchPaymentStatusValues.Settled, StringComparison.Ordinal))
                    {
                        alreadySettledCount++;
                        if (payment.AchBatchId.HasValue)
                        {
                            affectedBatchIds.Add(payment.AchBatchId.Value);
                        }
                    }
                    else
                    {
                        skippedCount++;
                    }
                }

                if (settledCount == 0 && alreadySettledCount == 0)
                {
                    throw new DomainConflictException("No transmitted payments are eligible for settlement confirmation.");
                }

                if (newSettlements.Count > 0)
                {
                    await _dbContext.Settlements.AddRangeAsync(newSettlements, cancellationToken).ConfigureAwait(false);
                }

                if (historyEntities.Count > 0)
                {
                    await _dbContext.PaymentStateHistory.AddRangeAsync(historyEntities, cancellationToken).ConfigureAwait(false);
                }

                if (outboxEntities.Count > 0)
                {
                    await _dbContext.OutboxEvents.AddRangeAsync(outboxEntities, cancellationToken).ConfigureAwait(false);
                }

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                IReadOnlyList<Guid> settledBatchIds = await RollupSettledBatchesAsync(
                    clientId,
                    affectedBatchIds,
                    utcNow,
                    clientId,
                    cancellationToken).ConfigureAwait(false);

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                ConfirmAchSettlementsResult result = new(
                    settledCount,
                    alreadySettledCount,
                    skippedCount,
                    settledBatchIds,
                    newSettlements.Select(static s => s.ToRecord()).ToArray());

                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, PersistenceConstants.SettlementMatchedPaymentUniqueIndexName))
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("One or more payments have already been settled concurrently.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("One or more payments or batches were modified concurrently.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchInboundFileRecord?> FindFileByIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (inboundFileId == Guid.Empty)
        {
            return null;
        }

        AchInboundFileEntity? entity = await _dbContext.InboundFiles
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == inboundFileId && f.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToRecord();
    }

    public Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(
        string clientId,
        AchInboundFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchInboundFileEntity> query = _dbContext.InboundFiles
            .AsNoTracking()
            .Where(f => f.CreatedBy == clientId);

        if (filter.Status.HasValue)
        {
            string status = AchInboundFileStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(f => f.Status == status);
        }

        if (filter.FileType.HasValue)
        {
            string fileType = AchInboundFileTypeValues.ToStorageValue(filter.FileType.Value);
            query = query.Where(f => f.FileType == fileType);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            f => new AchInboundFileRecord(
                f.Id,
                f.FileName,
                f.ContentSha256,
                AchInboundFileTypeValues.FromStorageValue(f.FileType),
                AchInboundFileStatusValues.FromStorageValue(f.Status),
                f.ImmediateDestination,
                f.ImmediateOrigin,
                f.FileCreationDate,
                f.FileCreationTime,
                f.FileIdModifier,
                f.BatchCount,
                f.BlockCount,
                f.EntryAddendaCount,
                f.EntryHash,
                f.TotalDebitCents,
                f.TotalCreditCents,
                f.ReturnCount,
                f.NocCount,
                f.SettlementCount,
                f.MatchedEntryCount,
                f.UnmatchedEntryCount,
                f.ErrorCode,
                f.ErrorMessage,
                f.ProcessedAt,
                f.CreatedAt,
                f.CreatedBy,
                f.UpdatedAt,
                f.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<AchSettlementRecord?> FindSettlementByIdAsync(
        Guid settlementId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (settlementId == Guid.Empty)
        {
            return null;
        }

        AchSettlementEntity? entity = await _dbContext.Settlements
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == settlementId && s.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToRecord();
    }

    public Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(
        string clientId,
        AchSettlementListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchSettlementEntity> query = _dbContext.Settlements
            .AsNoTracking()
            .Where(s => s.CreatedBy == clientId);

        if (filter.AchInboundFileId.HasValue)
        {
            query = query.Where(s => s.AchInboundFileId == filter.AchInboundFileId.Value);
        }

        if (filter.AchGeneratedFileId.HasValue)
        {
            query = query.Where(s => s.AchGeneratedFileId == filter.AchGeneratedFileId.Value);
        }

        if (filter.AchBatchId.HasValue)
        {
            query = query.Where(s => s.AchBatchId == filter.AchBatchId.Value);
        }

        if (filter.AchPaymentId.HasValue)
        {
            query = query.Where(s => s.AchPaymentId == filter.AchPaymentId.Value);
        }

        if (filter.MatchStatus.HasValue)
        {
            string matchStatus = AchInboundMatchStatusValues.ToStorageValue(filter.MatchStatus.Value);
            query = query.Where(s => s.MatchStatus == matchStatus);
        }

        if (filter.SettlementDateFrom.HasValue)
        {
            query = query.Where(s => s.SettlementDate >= filter.SettlementDateFrom.Value);
        }

        if (filter.SettlementDateTo.HasValue)
        {
            query = query.Where(s => s.SettlementDate <= filter.SettlementDateTo.Value);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            s => new AchSettlementRecord(
                s.Id,
                s.AchInboundFileId,
                s.AchPaymentId,
                s.AchBatchId,
                s.AchGeneratedFileId,
                s.TraceNumber,
                s.AmountCents,
                s.SettlementDate,
                AchSettlementSourceValues.FromStorageValue(s.Source),
                s.OdfiReferenceId,
                AchInboundMatchStatusValues.FromStorageValue(s.MatchStatus),
                s.CreatedAt,
                s.CreatedBy,
                s.UpdatedAt,
                s.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<AchReturnRecord?> FindReturnByIdAsync(
        Guid returnId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (returnId == Guid.Empty)
        {
            return null;
        }

        AchReturnEntity? entity = await _dbContext.Returns
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == returnId && r.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToRecord();
    }

    public Task<PagedResult<AchReturnRecord>> ListReturnsAsync(
        string clientId,
        AchReturnListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchReturnEntity> query = _dbContext.Returns
            .AsNoTracking()
            .Where(r => r.CreatedBy == clientId);

        if (filter.AchInboundFileId.HasValue)
        {
            query = query.Where(r => r.AchInboundFileId == filter.AchInboundFileId.Value);
        }

        if (filter.AchPaymentId.HasValue)
        {
            query = query.Where(r => r.AchPaymentId == filter.AchPaymentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ReturnReasonCode))
        {
            string code = filter.ReturnReasonCode.Trim().ToUpperInvariant();
            query = query.Where(r => r.ReturnReasonCode == code);
        }

        if (filter.ReturnCategory.HasValue)
        {
            string category = AchReturnCategoryValues.ToStorageValue(filter.ReturnCategory.Value);
            query = query.Where(r => r.ReturnCategory == category);
        }

        if (filter.Status.HasValue)
        {
            string status = AchReturnStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(r => r.Status == status);
        }

        if (filter.MatchStatus.HasValue)
        {
            string matchStatus = AchInboundMatchStatusValues.ToStorageValue(filter.MatchStatus.Value);
            query = query.Where(r => r.MatchStatus == matchStatus);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            r => new AchReturnRecord(
                r.Id,
                r.AchInboundFileId,
                r.AchPaymentId,
                r.AccountTokenId,
                r.AchBatchId,
                r.AchGeneratedFileId,
                r.OriginalTraceNumber,
                r.ReturnTraceNumber,
                r.ReturnReasonCode,
                AchReturnCategoryValues.FromStorageValue(r.ReturnCategory),
                r.TransactionCode,
                AchPaymentDirectionValues.FromStorageValue(r.PaymentDirection),
                r.AmountCents,
                r.DateOfDeath,
                r.OriginalRdfiIdentification,
                r.AddendaInformation,
                AchInboundMatchStatusValues.FromStorageValue(r.MatchStatus),
                AchReturnStatusValues.FromStorageValue(r.Status),
                r.ResolvedAt,
                r.ResolvedBy,
                r.ResolutionNotes,
                r.CreatedAt,
                r.CreatedBy,
                r.UpdatedAt,
                r.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<AchReturnRecord> ResolveReturnAsync(
        Guid returnId,
        string? resolutionNotes,
        string clientId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchReturnEntity entity = await _dbContext.Returns
            .AsTracking()
            .SingleOrDefaultAsync(r => r.Id == returnId && r.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH return was not found.");

        if (!string.Equals(entity.Status, AchReturnStatusValues.Open, StringComparison.Ordinal))
        {
            throw new DomainConflictException("Only OPEN returns can be resolved.");
        }

        entity.Resolve(resolutionNotes, resolvedAtUtc, clientId);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchReturnRecord record = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return record;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            throw new DomainConflictException("The ACH return was modified concurrently.");
        }
    }

    public async Task<AchNotificationOfChangeRecord?> FindNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (nocId == Guid.Empty)
        {
            return null;
        }

        // Explicitly project only masked fields so encrypted payload columns are never selected on reads.
        return await _dbContext.NotificationsOfChange
            .AsNoTracking()
            .Where(n => n.Id == nocId && n.CreatedBy == clientId)
            .Select(n => new AchNotificationOfChangeRecord(
                n.Id,
                n.AchInboundFileId,
                n.AchPaymentId,
                n.AccountTokenId,
                n.OriginalTraceNumber,
                n.NocTraceNumber,
                n.ChangeCode,
                n.OriginalRdfiIdentification,
                n.MaskedCorrectedAccountNumber,
                n.CorrectedRoutingNumber,
                AccountTypeValues.FromOptionalStorageValue(n.CorrectedAccountType),
                n.CorrectedTransactionCode,
                n.MaskedCorrectedDataSummary,
                n.ComplianceDeadlineDate,
                AchInboundMatchStatusValues.FromStorageValue(n.MatchStatus),
                AchNocStatusValues.FromStorageValue(n.Status),
                n.AppliedAt,
                n.AppliedBy,
                n.DismissedAt,
                n.DismissedBy,
                n.ResolutionNotes,
                n.CreatedAt,
                n.CreatedBy,
                n.UpdatedAt,
                n.UpdatedBy))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AchNotificationOfChangeEncryptedRecord?> FindEncryptedNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (nocId == Guid.Empty)
        {
            return null;
        }

        AchNotificationOfChangeEntity? entity = await _dbContext.NotificationsOfChange
            .AsNoTracking()
            .SingleOrDefaultAsync(n => n.Id == nocId && n.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToEncryptedRecord();
    }

    public Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(
        string clientId,
        AchNocListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchNotificationOfChangeEntity> query = _dbContext.NotificationsOfChange
            .AsNoTracking()
            .Where(n => n.CreatedBy == clientId);

        if (filter.AchInboundFileId.HasValue)
        {
            query = query.Where(n => n.AchInboundFileId == filter.AchInboundFileId.Value);
        }

        if (filter.AchPaymentId.HasValue)
        {
            query = query.Where(n => n.AchPaymentId == filter.AchPaymentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ChangeCode))
        {
            string code = filter.ChangeCode.Trim().ToUpperInvariant();
            query = query.Where(n => n.ChangeCode == code);
        }

        if (filter.Status.HasValue)
        {
            string status = AchNocStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(n => n.Status == status);
        }

        if (filter.MatchStatus.HasValue)
        {
            string matchStatus = AchInboundMatchStatusValues.ToStorageValue(filter.MatchStatus.Value);
            query = query.Where(n => n.MatchStatus == matchStatus);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            n => new AchNotificationOfChangeRecord(
                n.Id,
                n.AchInboundFileId,
                n.AchPaymentId,
                n.AccountTokenId,
                n.OriginalTraceNumber,
                n.NocTraceNumber,
                n.ChangeCode,
                n.OriginalRdfiIdentification,
                n.MaskedCorrectedAccountNumber,
                n.CorrectedRoutingNumber,
                AccountTypeValues.FromOptionalStorageValue(n.CorrectedAccountType),
                n.CorrectedTransactionCode,
                n.MaskedCorrectedDataSummary,
                n.ComplianceDeadlineDate,
                AchInboundMatchStatusValues.FromStorageValue(n.MatchStatus),
                AchNocStatusValues.FromStorageValue(n.Status),
                n.AppliedAt,
                n.AppliedBy,
                n.DismissedAt,
                n.DismissedBy,
                n.ResolutionNotes,
                n.CreatedAt,
                n.CreatedBy,
                n.UpdatedAt,
                n.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<ApplyAchNocResult> ApplyNocAtomicAsync(
        Guid nocId,
        string clientId,
        AchNocTokenMutationCommand? tokenMutation,
        string? resolutionNotes,
        DateTimeOffset appliedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                AchNotificationOfChangeEntity noc = await _dbContext.NotificationsOfChange
                    .AsTracking()
                    .SingleOrDefaultAsync(n => n.Id == nocId && n.CreatedBy == clientId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException("The requested notification of change was not found.");

                if (!string.Equals(noc.Status, AchNocStatusValues.Pending, StringComparison.Ordinal))
                {
                    throw new DomainConflictException("Only PENDING notifications of change can be applied.");
                }

                bool tokenUpdated = false;
                if (tokenMutation is not null)
                {
                    AchAccountTokenEntity token = await _dbContext.AccountTokens
                        .AsTracking()
                        .SingleOrDefaultAsync(
                            t => t.Id == tokenMutation.AccountTokenId && t.CreatedBy == clientId,
                            cancellationToken)
                        .ConfigureAwait(false)
                        ?? throw new DomainConflictException("The associated account token is no longer active.");

                    token.ApplyNocCorrection(
                        tokenMutation.NewAccountNumberEncrypted,
                        tokenMutation.NewEncryptionKeyVersion,
                        tokenMutation.NewAccountNumberLastFour,
                        tokenMutation.NewRoutingNumber,
                        tokenMutation.NewAccountType.HasValue
                            ? AccountTypeValues.ToStorageValue(tokenMutation.NewAccountType.Value)
                            : null,
                        tokenMutation.NewAccountHolderName,
                        appliedAtUtc,
                        clientId);
                    tokenUpdated = true;
                }

                noc.MarkApplied(resolutionNotes, appliedAtUtc, clientId);

                List<Guid> releasedHoldIds = [];
                if (noc.AccountTokenId.HasValue && HoldTriggeringNocCodes.Contains(noc.ChangeCode))
                {
                    bool otherPendingHoldNocsExist = await _dbContext.NotificationsOfChange
                        .AsNoTracking()
                        .AnyAsync(
                            n => n.CreatedBy == clientId
                                && n.AccountTokenId == noc.AccountTokenId.Value
                                && n.Id != noc.Id
                                && n.Status == AchNocStatusValues.Pending
                                && HoldTriggeringNocCodes.Contains(n.ChangeCode),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (!otherPendingHoldNocsExist)
                    {
                        List<AchComplianceHoldEntity> nocHolds = await _dbContext.ComplianceHolds
                            .AsTracking()
                            .Where(h => h.CreatedBy == clientId
                                && h.AccountTokenId == noc.AccountTokenId.Value
                                && h.HoldType == AchComplianceHoldTypeValues.NocCorrectionRequired
                                && h.Status == AchComplianceHoldStatusValues.Active)
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        foreach (AchComplianceHoldEntity hold in nocHolds)
                        {
                            hold.Release("Automatically released upon applying NOC correction.", appliedAtUtc, clientId);
                            releasedHoldIds.Add(hold.Id);
                        }
                    }
                }

                await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                ApplyAchNocResult result = new(noc.ToRecord(), tokenUpdated, releasedHoldIds);
                _dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw new DomainConflictException("The notification of change or account token was modified concurrently.");
            }
            catch
            {
                await TryRollbackAsync(transaction).ConfigureAwait(false);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchNotificationOfChangeRecord> DismissNocAsync(
        Guid nocId,
        string reason,
        string clientId,
        DateTimeOffset dismissedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        AchNotificationOfChangeEntity entity = await _dbContext.NotificationsOfChange
            .AsTracking()
            .SingleOrDefaultAsync(n => n.Id == nocId && n.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested notification of change was not found.");

        if (!string.Equals(entity.Status, AchNocStatusValues.Pending, StringComparison.Ordinal))
        {
            throw new DomainConflictException("Only PENDING notifications of change can be dismissed.");
        }

        entity.MarkDismissed(reason, dismissedAtUtc, clientId);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchNotificationOfChangeRecord record = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return record;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            throw new DomainConflictException("The notification of change was modified concurrently.");
        }
    }

    public async Task<AchComplianceHoldRecord?> FindHoldByIdAsync(
        Guid holdId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (holdId == Guid.Empty)
        {
            return null;
        }

        AchComplianceHoldEntity? entity = await _dbContext.ComplianceHolds
            .AsNoTracking()
            .SingleOrDefaultAsync(h => h.Id == holdId && h.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToRecord();
    }

    public Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(
        string clientId,
        AchComplianceHoldListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchComplianceHoldEntity> query = _dbContext.ComplianceHolds
            .AsNoTracking()
            .Where(h => h.CreatedBy == clientId);

        if (filter.HoldType.HasValue)
        {
            string holdType = AchComplianceHoldTypeValues.ToStorageValue(filter.HoldType.Value);
            query = query.Where(h => h.HoldType == holdType);
        }

        if (filter.Status.HasValue)
        {
            string status = AchComplianceHoldStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(h => h.Status == status);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            h => new AchComplianceHoldRecord(
                h.Id,
                h.AccountTokenId,
                AchComplianceHoldTypeValues.FromStorageValue(h.HoldType),
                h.ReasonCode,
                h.BlocksDebits,
                h.BlocksCredits,
                AchComplianceHoldStatusValues.FromStorageValue(h.Status),
                h.SourceReturnId,
                h.SourceNocId,
                h.ReleasedAt,
                h.ReleasedBy,
                h.ReleaseReason,
                h.CreatedAt,
                h.CreatedBy,
                h.UpdatedAt,
                h.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsByAccountTokenAsync(
        string clientId,
        SearchAchComplianceHoldsInput input,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchComplianceHoldEntity> query = _dbContext.ComplianceHolds
            .AsNoTracking()
            .Where(h => h.CreatedBy == clientId && h.AccountTokenId == input.AccountTokenId);

        if (input.HoldType.HasValue)
        {
            string holdType = AchComplianceHoldTypeValues.ToStorageValue(input.HoldType.Value);
            query = query.Where(h => h.HoldType == holdType);
        }

        if (input.Status.HasValue)
        {
            string status = AchComplianceHoldStatusValues.ToStorageValue(input.Status.Value);
            query = query.Where(h => h.Status == status);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            h => new AchComplianceHoldRecord(
                h.Id,
                h.AccountTokenId,
                AchComplianceHoldTypeValues.FromStorageValue(h.HoldType),
                h.ReasonCode,
                h.BlocksDebits,
                h.BlocksCredits,
                AchComplianceHoldStatusValues.FromStorageValue(h.Status),
                h.SourceReturnId,
                h.SourceNocId,
                h.ReleasedAt,
                h.ReleasedBy,
                h.ReleaseReason,
                h.CreatedAt,
                h.CreatedBy,
                h.UpdatedAt,
                h.UpdatedBy),
            static rec => new KeysetCursor(rec.CreatedAtUtc, rec.Id),
            cancellationToken);
    }

    public async Task<AchComplianceHoldRecord> ReleaseHoldAsync(
        Guid holdId,
        string releaseReason,
        string clientId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseReason);

        AchComplianceHoldEntity entity = await _dbContext.ComplianceHolds
            .AsTracking()
            .SingleOrDefaultAsync(h => h.Id == holdId && h.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested compliance hold was not found.");

        if (!string.Equals(entity.Status, AchComplianceHoldStatusValues.Active, StringComparison.Ordinal))
        {
            throw new DomainConflictException("Only ACTIVE compliance holds can be released.");
        }

        entity.Release(releaseReason, releasedAtUtc, clientId);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            AchComplianceHoldRecord record = entity.ToRecord();
            _dbContext.ChangeTracker.Clear();
            return record;
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            throw new DomainConflictException("The compliance hold was modified concurrently.");
        }
    }

    public async Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (accountTokenId == Guid.Empty)
        {
            return [];
        }

        List<AchComplianceHoldEntity> entities = await _dbContext.ComplianceHolds
            .AsNoTracking()
            .Where(h => h.CreatedBy == clientId
                && h.AccountTokenId == accountTokenId
                && h.Status == AchComplianceHoldStatusValues.Active)
            .OrderBy(static h => h.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(static h => h.ToHoldInfo()).ToArray();
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accountTokenIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        Guid[] distinctIds = accountTokenIds.Where(static id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>();
        }

        List<AchComplianceHoldEntity> entities = await _dbContext.ComplianceHolds
            .AsNoTracking()
            .Where(h => h.CreatedBy == clientId
                && h.Status == AchComplianceHoldStatusValues.Active
                && distinctIds.Contains(h.AccountTokenId))
            .OrderBy(static h => h.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, List<AccountComplianceHoldInfo>> grouped = [];
        foreach (AchComplianceHoldEntity entity in entities)
        {
            if (!grouped.TryGetValue(entity.AccountTokenId, out List<AccountComplianceHoldInfo>? list))
            {
                list = [];
                grouped[entity.AccountTokenId] = list;
            }

            list.Add(entity.ToHoldInfo());
        }

        return grouped.ToDictionary(
            static pair => pair.Key,
            static pair => (IReadOnlyList<AccountComplianceHoldInfo>)pair.Value.ToArray());
    }

    public async Task<AchReturnRateSnapshot> GetDebitReturnRateSnapshotAsync(
        string clientId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        var debitAggregate = await _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId
                && p.Direction == AchPaymentDirectionValues.Debit
                && OriginatedDebitStatuses.Contains(p.Status)
                && p.CreatedAt >= windowStartUtc
                && p.CreatedAt <= windowEndUtc)
            .GroupBy(static _ => 1)
            .Select(static g => new
            {
                Count = g.Count(),
                AmountCents = g.Sum(static p => p.AmountCents)
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var returnGroups = await _dbContext.Returns
            .AsNoTracking()
            .Where(r => r.CreatedBy == clientId
                && r.PaymentDirection == AchPaymentDirectionValues.Debit
                && r.MatchStatus == AchInboundMatchStatusValues.Matched
                && r.CreatedAt >= windowStartUtc
                && r.CreatedAt <= windowEndUtc)
            .GroupBy(static r => r.ReturnCategory)
            .Select(static g => new
            {
                Category = g.Key,
                Count = g.Count(),
                AmountCents = g.Sum(static r => r.AmountCents)
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int unauthorizedCount = 0;
        long unauthorizedAmount = 0L;
        int administrativeCount = 0;
        long administrativeAmount = 0L;
        int overallCount = 0;
        long overallAmount = 0L;

        foreach (var group in returnGroups)
        {
            overallCount += group.Count;
            overallAmount += group.AmountCents;

            if (string.Equals(group.Category, AchReturnCategoryValues.Unauthorized, StringComparison.Ordinal))
            {
                unauthorizedCount += group.Count;
                unauthorizedAmount += group.AmountCents;
            }
            else if (string.Equals(group.Category, AchReturnCategoryValues.Administrative, StringComparison.Ordinal))
            {
                administrativeCount += group.Count;
                administrativeAmount += group.AmountCents;
            }
        }

        return new AchReturnRateSnapshot(
            debitAggregate?.Count ?? 0,
            debitAggregate?.AmountCents ?? 0L,
            unauthorizedCount,
            unauthorizedAmount,
            administrativeCount,
            administrativeAmount,
            overallCount,
            overallAmount);
    }

    private async Task<IReadOnlyList<Guid>> RollupSettledBatchesAsync(
        string clientId,
        HashSet<Guid> affectedBatchIds,
        DateTimeOffset utcNow,
        string actor,
        CancellationToken cancellationToken)
    {
        if (affectedBatchIds.Count == 0)
        {
            return [];
        }

        Guid[] batchIdArray = affectedBatchIds.ToArray();
        List<AchBatchEntity> batches = await _dbContext.Batches
            .AsTracking()
            .Where(b => b.CreatedBy == clientId
                && batchIdArray.Contains(b.Id)
                && b.Status == AchBatchStatusValues.Transmitted)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (batches.Count == 0)
        {
            return [];
        }

        Guid[] candidateBatchIds = batches.Select(static b => b.Id).ToArray();
        var batchPaymentCounts = await _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId
                && p.AchBatchId.HasValue
                && candidateBatchIds.Contains(p.AchBatchId.Value))
            .GroupBy(static p => p.AchBatchId!.Value)
            .Select(static g => new
            {
                BatchId = g.Key,
                SettledCount = g.Count(p => p.Status == AchPaymentStatusValues.Settled),
                UnresolvedCount = g.Count(p => p.Status != AchPaymentStatusValues.Settled && p.Status != AchPaymentStatusValues.Returned)
            })
            .ToDictionaryAsync(static x => x.BatchId, cancellationToken)
            .ConfigureAwait(false);

        List<Guid> settledBatchIds = [];
        foreach (AchBatchEntity batch in batches)
        {
            if (batchPaymentCounts.TryGetValue(batch.Id, out var counts)
                && counts.SettledCount >= 1
                && counts.UnresolvedCount == 0)
            {
                batch.MarkSettled(utcNow, actor);
                settledBatchIds.Add(batch.Id);
            }
        }

        if (settledBatchIds.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return settledBatchIds;
    }

    private async Task<IngestAchInboundFileResult> LoadReplayResultAsync(
        AchInboundFileEntity file,
        string clientId,
        CancellationToken cancellationToken)
    {
        List<AchReturnEntity> returns = await _dbContext.Returns
            .AsNoTracking()
            .Where(r => r.CreatedBy == clientId && r.AchInboundFileId == file.Id)
            .OrderBy(static r => r.CreatedAt)
            .ThenBy(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AchNotificationOfChangeRecord> nocs = await _dbContext.NotificationsOfChange
            .AsNoTracking()
            .Where(n => n.CreatedBy == clientId && n.AchInboundFileId == file.Id)
            .OrderBy(static n => n.CreatedAt)
            .ThenBy(static n => n.Id)
            .Select(n => new AchNotificationOfChangeRecord(
                n.Id,
                n.AchInboundFileId,
                n.AchPaymentId,
                n.AccountTokenId,
                n.OriginalTraceNumber,
                n.NocTraceNumber,
                n.ChangeCode,
                n.OriginalRdfiIdentification,
                n.MaskedCorrectedAccountNumber,
                n.CorrectedRoutingNumber,
                AccountTypeValues.FromOptionalStorageValue(n.CorrectedAccountType),
                n.CorrectedTransactionCode,
                n.MaskedCorrectedDataSummary,
                n.ComplianceDeadlineDate,
                AchInboundMatchStatusValues.FromStorageValue(n.MatchStatus),
                AchNocStatusValues.FromStorageValue(n.Status),
                n.AppliedAt,
                n.AppliedBy,
                n.DismissedAt,
                n.DismissedBy,
                n.ResolutionNotes,
                n.CreatedAt,
                n.CreatedBy,
                n.UpdatedAt,
                n.UpdatedBy))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AchSettlementEntity> settlements = await _dbContext.Settlements
            .AsNoTracking()
            .Where(s => s.CreatedBy == clientId && s.AchInboundFileId == file.Id)
            .OrderBy(static s => s.CreatedAt)
            .ThenBy(static s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new IngestAchInboundFileResult(
            file.ToRecord(),
            IsReplay: true,
            returns.Select(static r => r.ToRecord()).ToArray(),
            nocs,
            settlements.Select(static s => s.ToRecord()).ToArray(),
            HoldsCreatedCount: 0,
            SettledBatchIds: []);
    }

    private static string SerializePaymentSettledOutbox(
        Guid paymentId,
        Guid settlementId,
        string clientId,
        long amountCents,
        DateOnly settlementDate,
        string traceNumber,
        string source,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            settlementId = settlementId.ToString("D"),
            clientId,
            status = AchPaymentStatusValues.Settled,
            amountCents,
            settlementDate = settlementDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            traceNumber,
            source,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    private static string SerializePaymentReturnedOutbox(
        Guid paymentId,
        Guid returnId,
        string clientId,
        string returnReasonCode,
        string returnCategory,
        long amountCents,
        string originalTraceNumber,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            returnId = returnId.ToString("D"),
            clientId,
            status = AchPaymentStatusValues.Returned,
            returnReasonCode,
            returnCategory,
            amountCents,
            originalTraceNumber,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    private static string SerializeAccountNocReceivedOutbox(
        Guid nocId,
        Guid paymentId,
        string clientId,
        string changeCode,
        DateOnly complianceDeadlineDate,
        string originalTraceNumber,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            nocId = nocId.ToString("D"),
            paymentId = paymentId.ToString("D"),
            clientId,
            changeCode,
            complianceDeadlineDate = complianceDeadlineDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            originalTraceNumber,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception, string indexName)
    {
        return exception.InnerException is SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627)
            && sqlEx.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);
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
