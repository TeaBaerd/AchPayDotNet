using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchPaymentRepository : IAchPaymentRepository
{
    private const string CreateSavepointName = "sp_ach_payment_create";

    private readonly AchPayDbContext _dbContext;
    private readonly IKeysetCursorCodec _cursorCodec;
    private readonly IAdvisoryLockProvider _advisoryLockProvider;

    public SqlServerAchPaymentRepository(
        AchPayDbContext dbContext,
        IKeysetCursorCodec cursorCodec,
        IAdvisoryLockProvider advisoryLockProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
        _advisoryLockProvider = advisoryLockProvider ?? throw new ArgumentNullException(nameof(advisoryLockProvider));
    }

    public async Task<AchPaymentRecord?> FindByIdAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchPaymentEntity? entity = await _dbContext.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == paymentId && p.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        IReadOnlyList<AchPaymentAddendaRecord> addenda = await LoadAddendaAsync(entity, cancellationToken)
            .ConfigureAwait(false);

        return MapRecord(entity, addenda);
    }

    public async Task<AchPaymentRecord?> FindByIdempotencyKeyAsync(
        string clientId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        AchPaymentEntity? entity = await _dbContext.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CreatedBy == clientId && p.IdempotencyKey == idempotencyKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        IReadOnlyList<AchPaymentAddendaRecord> addenda = await LoadAddendaAsync(entity, cancellationToken)
            .ConfigureAwait(false);

        return MapRecord(entity, addenda);
    }

    public async Task<AchPaymentCreationResult> CreateAtomicWithOutboxAsync(
        NewAchPaymentCommand command,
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
                AchPaymentEntity? existing = await _dbContext.Payments
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        p => p.CreatedBy == command.Payment.CreatedBy
                            && p.IdempotencyKey == command.Payment.IdempotencyKey,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    IReadOnlyList<AchPaymentAddendaRecord> existingAddenda = await LoadAddendaAsync(existing, cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return ResolveIdempotentResult(existing, existingAddenda, command.Payment.RequestHash);
                }

                await transaction.CreateSavepointAsync(CreateSavepointName, cancellationToken)
                    .ConfigureAwait(false);

                AchPaymentEntity paymentEntity = AchPaymentEntity.Create(
                    command.Payment.Id,
                    command.Payment.IdempotencyKey,
                    command.Payment.RequestHash,
                    command.Payment.AchBatchHeaderTemplateId,
                    command.Payment.AccountTokenId,
                    AchPaymentDirectionValues.ToStorageValue(command.Payment.Direction),
                    AchEntryTypeValues.ToStorageValue(command.Payment.EntryType),
                    command.Payment.TransactionCode,
                    command.Payment.AmountCents,
                    command.Payment.SameDay,
                    command.Payment.EffectiveEntryDate,
                    command.Payment.IndividualIdentificationNumber,
                    command.Payment.IndividualName,
                    command.Payment.DiscretionaryData,
                    command.Payment.AddendaCount,
                    command.Payment.CreatedAtUtc,
                    command.Payment.CreatedBy,
                    command.Payment.DuplicateFlag,
                    command.Payment.DuplicateOfPaymentId);

                await _dbContext.Payments.AddAsync(paymentEntity, cancellationToken).ConfigureAwait(false);

                if (command.Payment.Addenda.Count > 0)
                {
                    List<AchPaymentAddendaEntity> addendaEntities = new(command.Payment.Addenda.Count);
                    foreach (AchPaymentAddendaRecord addenda in command.Payment.Addenda)
                    {
                        addendaEntities.Add(AchPaymentAddendaEntity.Create(
                            addenda.Id,
                            command.Payment.Id,
                            addenda.SequenceNumber,
                            addenda.AddendaTypeCode,
                            addenda.PaymentRelatedInformation,
                            command.Payment.CreatedAtUtc,
                            command.Payment.CreatedBy));
                    }

                    await _dbContext.PaymentAddenda.AddRangeAsync(addendaEntities, cancellationToken).ConfigureAwait(false);
                }

                AchPaymentStateHistoryEntity historyEntity = AchPaymentStateHistoryEntity.Create(
                    command.InitialHistory.Id,
                    command.InitialHistory.AchPaymentId,
                    command.InitialHistory.SequenceNumber,
                    command.InitialHistory.FromStatus.HasValue
                        ? AchPaymentStatusValues.ToStorageValue(command.InitialHistory.FromStatus.Value)
                        : null,
                    AchPaymentStatusValues.ToStorageValue(command.InitialHistory.ToStatus),
                    command.InitialHistory.Reason,
                    command.InitialHistory.OccurredAtUtc,
                    command.InitialHistory.Actor,
                    command.Payment.CreatedBy);

                await _dbContext.PaymentStateHistory.AddAsync(historyEntity, cancellationToken).ConfigureAwait(false);

                AchOutboxEventEntity outboxEntity = AchOutboxEventEntity.Create(
                    command.OutboxEvent.Id,
                    command.OutboxEvent.ClientId,
                    command.OutboxEvent.EventType,
                    command.OutboxEvent.AggregateType,
                    command.OutboxEvent.AggregateId,
                    command.OutboxEvent.IdempotencyKey,
                    command.OutboxEvent.PayloadJson,
                    command.OutboxEvent.CreatedAtUtc,
                    command.OutboxEvent.CreatedBy);

                await _dbContext.OutboxEvents.AddAsync(outboxEntity, cancellationToken).ConfigureAwait(false);

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment);
                }
                catch (DbUpdateException ex) when (IsPaymentIdempotencyUniqueViolation(ex))
                {
                    await transaction.RollbackToSavepointAsync(CreateSavepointName, cancellationToken)
                        .ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();

                    AchPaymentEntity? winner = await _dbContext.Payments
                        .AsNoTracking()
                        .SingleOrDefaultAsync(
                            p => p.CreatedBy == command.Payment.CreatedBy
                                && p.IdempotencyKey == command.Payment.IdempotencyKey,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (winner is null)
                    {
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        throw;
                    }

                    IReadOnlyList<AchPaymentAddendaRecord> winnerAddenda = await LoadAddendaAsync(winner, cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return ResolveIdempotentResult(winner, winnerAddenda, command.Payment.RequestHash);
                }
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchPaymentCreationResult> CreateAtomicWithVelocityCheckAsync(
        AchPaymentOriginationRequest request,
        Func<AchPaymentVelocitySnapshot, AchPaymentOriginationDecision> evaluator,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(evaluator);

        string lockResource = $"{AchVelocityLimitConstants.VelocityAdvisoryLockPrefix}{request.ClientId}";
        string directionStorage = AchPaymentDirectionValues.ToStorageValue(request.Direction);
        string entryTypeStorage = AchEntryTypeValues.ToStorageValue(request.EntryType);

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                // Serialize per-client velocity and duplicate detection checks across concurrent bursts.
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(lockResource, request.AdvisoryLockTimeout, cancellationToken)
                    .ConfigureAwait(false);

                AchPaymentEntity? existing = await _dbContext.Payments
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        p => p.CreatedBy == request.ClientId
                            && p.IdempotencyKey == request.IdempotencyKey,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    IReadOnlyList<AchPaymentAddendaRecord> existingAddenda = await LoadAddendaAsync(existing, cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return ResolveIdempotentResult(existing, existingAddenda, request.RequestHash);
                }

                AchVelocityLimitEntity? customLimitEntity = await _dbContext.VelocityLimits
                    .AsNoTracking()
                    .SingleOrDefaultAsync(v => v.ClientId == request.ClientId, cancellationToken)
                    .ConfigureAwait(false);

                AchVelocityLimitRecord? customLimit = customLimitEntity is null
                    ? null
                    : SqlServerAchVelocityLimitRepository.MapRecord(customLimitEntity);

                int effectiveDuplicateWindowHours = customLimit?.DuplicateWindowHours ?? request.DefaultDuplicateWindowHours;

                long batchPendingDirectionCents = (await _dbContext.Payments
                    .AsNoTracking()
                    .Where(p => p.CreatedBy == request.ClientId
                        && p.AchBatchHeaderTemplateId == request.AchBatchHeaderTemplateId
                        && p.EffectiveEntryDate == request.EffectiveEntryDate
                        && p.Direction == directionStorage
                        && p.Status == AchPaymentStatusValues.Pending)
                    .SumAsync(p => (long?)p.AmountCents, cancellationToken)
                    .ConfigureAwait(false)) ?? 0L;

                long dailyDirectionTotalCents = (await _dbContext.Payments
                    .AsNoTracking()
                    .Where(p => p.CreatedBy == request.ClientId
                        && p.Direction == directionStorage
                        && p.CreatedAt >= request.DailyWindowStartUtc
                        && p.CreatedAt < request.DailyWindowEndUtc
                        && p.Status != AchPaymentStatusValues.Canceled
                        && p.Status != AchPaymentStatusValues.Failed)
                    .SumAsync(p => (long?)p.AmountCents, cancellationToken)
                    .ConfigureAwait(false)) ?? 0L;

                int dailyPaymentCount = await _dbContext.Payments
                    .AsNoTracking()
                    .CountAsync(
                        p => p.CreatedBy == request.ClientId
                            && p.CreatedAt >= request.DailyWindowStartUtc
                            && p.CreatedAt < request.DailyWindowEndUtc
                            && p.Status != AchPaymentStatusValues.Canceled
                            && p.Status != AchPaymentStatusValues.Failed,
                        cancellationToken)
                    .ConfigureAwait(false);

                Guid? duplicateOfPaymentId = null;
                if (effectiveDuplicateWindowHours > 0)
                {
                    DateTimeOffset duplicateCutoffUtc = request.OccurredAtUtc.AddHours(-effectiveDuplicateWindowHours);
                    duplicateOfPaymentId = await _dbContext.Payments
                        .AsNoTracking()
                        .Where(p => p.CreatedBy == request.ClientId
                            && p.AchBatchHeaderTemplateId == request.AchBatchHeaderTemplateId
                            && p.AccountTokenId == request.AccountTokenId
                            && p.Direction == directionStorage
                            && p.EntryType == entryTypeStorage
                            && p.AmountCents == request.AmountCents
                            && p.EffectiveEntryDate == request.EffectiveEntryDate
                            && p.CreatedAt >= duplicateCutoffUtc
                            && p.Status != AchPaymentStatusValues.Canceled
                            && p.Status != AchPaymentStatusValues.Failed)
                        .OrderByDescending(p => p.CreatedAt)
                        .ThenByDescending(p => p.Id)
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                AchPaymentVelocitySnapshot snapshot = new(
                    customLimit,
                    batchPendingDirectionCents,
                    dailyDirectionTotalCents,
                    dailyPaymentCount,
                    duplicateOfPaymentId);

                AchPaymentOriginationDecision decision = evaluator(snapshot);

                if (decision.Kind == AchPaymentOriginationDecisionKind.RejectVelocity)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentCreationResult(
                        AchPaymentCreationOutcome.VelocityViolation,
                        null,
                        decision.Violations);
                }

                if (decision.Kind == AchPaymentOriginationDecisionKind.RejectDuplicate)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentCreationResult(
                        AchPaymentCreationOutcome.DuplicateRejected,
                        null,
                        null,
                        decision.DuplicateOfPaymentId);
                }

                NewAchPaymentCommand command = decision.Command
                    ?? throw new InvalidOperationException("Accepted origination decision must include a payment command.");

                await transaction.CreateSavepointAsync(CreateSavepointName, cancellationToken)
                    .ConfigureAwait(false);

                AchPaymentEntity paymentEntity = AchPaymentEntity.Create(
                    command.Payment.Id,
                    command.Payment.IdempotencyKey,
                    command.Payment.RequestHash,
                    command.Payment.AchBatchHeaderTemplateId,
                    command.Payment.AccountTokenId,
                    AchPaymentDirectionValues.ToStorageValue(command.Payment.Direction),
                    AchEntryTypeValues.ToStorageValue(command.Payment.EntryType),
                    command.Payment.TransactionCode,
                    command.Payment.AmountCents,
                    command.Payment.SameDay,
                    command.Payment.EffectiveEntryDate,
                    command.Payment.IndividualIdentificationNumber,
                    command.Payment.IndividualName,
                    command.Payment.DiscretionaryData,
                    command.Payment.AddendaCount,
                    command.Payment.CreatedAtUtc,
                    command.Payment.CreatedBy,
                    command.Payment.DuplicateFlag,
                    command.Payment.DuplicateOfPaymentId);

                await _dbContext.Payments.AddAsync(paymentEntity, cancellationToken).ConfigureAwait(false);

                if (command.Payment.Addenda.Count > 0)
                {
                    List<AchPaymentAddendaEntity> addendaEntities = new(command.Payment.Addenda.Count);
                    foreach (AchPaymentAddendaRecord addenda in command.Payment.Addenda)
                    {
                        addendaEntities.Add(AchPaymentAddendaEntity.Create(
                            addenda.Id,
                            command.Payment.Id,
                            addenda.SequenceNumber,
                            addenda.AddendaTypeCode,
                            addenda.PaymentRelatedInformation,
                            command.Payment.CreatedAtUtc,
                            command.Payment.CreatedBy));
                    }

                    await _dbContext.PaymentAddenda.AddRangeAsync(addendaEntities, cancellationToken).ConfigureAwait(false);
                }

                AchPaymentStateHistoryEntity historyEntity = AchPaymentStateHistoryEntity.Create(
                    command.InitialHistory.Id,
                    command.InitialHistory.AchPaymentId,
                    command.InitialHistory.SequenceNumber,
                    command.InitialHistory.FromStatus.HasValue
                        ? AchPaymentStatusValues.ToStorageValue(command.InitialHistory.FromStatus.Value)
                        : null,
                    AchPaymentStatusValues.ToStorageValue(command.InitialHistory.ToStatus),
                    command.InitialHistory.Reason,
                    command.InitialHistory.OccurredAtUtc,
                    command.InitialHistory.Actor,
                    command.Payment.CreatedBy);

                await _dbContext.PaymentStateHistory.AddAsync(historyEntity, cancellationToken).ConfigureAwait(false);

                AchOutboxEventEntity outboxEntity = AchOutboxEventEntity.Create(
                    command.OutboxEvent.Id,
                    command.OutboxEvent.ClientId,
                    command.OutboxEvent.EventType,
                    command.OutboxEvent.AggregateType,
                    command.OutboxEvent.AggregateId,
                    command.OutboxEvent.IdempotencyKey,
                    command.OutboxEvent.PayloadJson,
                    command.OutboxEvent.CreatedAtUtc,
                    command.OutboxEvent.CreatedBy);

                await _dbContext.OutboxEvents.AddAsync(outboxEntity, cancellationToken).ConfigureAwait(false);

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment);
                }
                catch (DbUpdateException ex) when (IsPaymentIdempotencyUniqueViolation(ex))
                {
                    await transaction.RollbackToSavepointAsync(CreateSavepointName, cancellationToken)
                        .ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();

                    AchPaymentEntity? winner = await _dbContext.Payments
                        .AsNoTracking()
                        .SingleOrDefaultAsync(
                            p => p.CreatedBy == command.Payment.CreatedBy
                                && p.IdempotencyKey == command.Payment.IdempotencyKey,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (winner is null)
                    {
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        throw;
                    }

                    IReadOnlyList<AchPaymentAddendaRecord> winnerAddenda = await LoadAddendaAsync(winner, cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return ResolveIdempotentResult(winner, winnerAddenda, command.Payment.RequestHash);
                }
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchPaymentVelocityUsage> GetVelocityUsageAsync(
        string clientId,
        Guid achBatchHeaderTemplateId,
        DateOnly effectiveEntryDate,
        AchPaymentDirection direction,
        DateTimeOffset dailyWindowStartUtc,
        DateTimeOffset dailyWindowEndUtc,
        Guid? excludePaymentId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        string directionStorage = AchPaymentDirectionValues.ToStorageValue(direction);

        IQueryable<AchPaymentEntity> batchQuery = _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId
                && p.AchBatchHeaderTemplateId == achBatchHeaderTemplateId
                && p.EffectiveEntryDate == effectiveEntryDate
                && p.Direction == directionStorage
                && p.Status == AchPaymentStatusValues.Pending);

        IQueryable<AchPaymentEntity> dailyQuery = _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId
                && p.CreatedAt >= dailyWindowStartUtc
                && p.CreatedAt < dailyWindowEndUtc
                && p.Status != AchPaymentStatusValues.Canceled
                && p.Status != AchPaymentStatusValues.Failed);

        if (excludePaymentId.HasValue)
        {
            Guid excluded = excludePaymentId.Value;
            batchQuery = batchQuery.Where(p => p.Id != excluded);
            dailyQuery = dailyQuery.Where(p => p.Id != excluded);
        }

        long batchPendingDirectionCents = (await batchQuery
            .SumAsync(p => (long?)p.AmountCents, cancellationToken)
            .ConfigureAwait(false)) ?? 0L;

        long dailyDirectionTotalCents = (await dailyQuery
            .Where(p => p.Direction == directionStorage)
            .SumAsync(p => (long?)p.AmountCents, cancellationToken)
            .ConfigureAwait(false)) ?? 0L;

        int dailyPaymentCount = await dailyQuery
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        return new AchPaymentVelocityUsage(
            batchPendingDirectionCents,
            dailyDirectionTotalCents,
            dailyPaymentCount);
    }

    public Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(
        string clientId,
        AchPaymentListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchPaymentEntity> query = _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId);

        if (filter.Status.HasValue)
        {
            string statusValue = AchPaymentStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(p => p.Status == statusValue);
        }

        if (filter.Direction.HasValue)
        {
            string directionValue = AchPaymentDirectionValues.ToStorageValue(filter.Direction.Value);
            query = query.Where(p => p.Direction == directionValue);
        }

        if (filter.EntryType.HasValue)
        {
            string entryTypeValue = AchEntryTypeValues.ToStorageValue(filter.EntryType.Value);
            query = query.Where(p => p.EntryType == entryTypeValue);
        }

        if (filter.AchBatchHeaderTemplateId.HasValue)
        {
            Guid templateId = filter.AchBatchHeaderTemplateId.Value;
            query = query.Where(p => p.AchBatchHeaderTemplateId == templateId);
        }

        if (filter.SameDay.HasValue)
        {
            bool sameDay = filter.SameDay.Value;
            query = query.Where(p => p.SameDay == sameDay);
        }

        if (filter.EffectiveEntryDateFrom.HasValue)
        {
            DateOnly fromDate = filter.EffectiveEntryDateFrom.Value;
            query = query.Where(p => p.EffectiveEntryDate >= fromDate);
        }

        if (filter.EffectiveEntryDateTo.HasValue)
        {
            DateOnly toDate = filter.EffectiveEntryDateTo.Value;
            query = query.Where(p => p.EffectiveEntryDate <= toDate);
        }

        if (filter.FlaggedDuplicate.HasValue)
        {
            query = filter.FlaggedDuplicate.Value
                ? query.Where(p => p.DuplicateFlag == AchVelocityLimitConstants.DuplicateFlagValue)
                : query.Where(p => p.DuplicateFlag == null);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            p => new AchPaymentSummaryRecord(
                p.Id,
                p.IdempotencyKey,
                p.AchBatchHeaderTemplateId,
                p.AccountTokenId,
                AchPaymentDirectionValues.FromStorageValue(p.Direction),
                AchEntryTypeValues.FromStorageValue(p.EntryType),
                p.TransactionCode,
                p.AmountCents,
                p.SameDay,
                p.EffectiveEntryDate,
                p.IndividualIdentificationNumber,
                p.IndividualName,
                p.DiscretionaryData,
                p.AddendaCount,
                AchPaymentStatusValues.FromStorageValue(p.Status),
                p.CanceledAt,
                p.CancellationReason,
                p.CreatedAt,
                p.CreatedBy,
                p.UpdatedAt,
                p.UpdatedBy,
                p.DuplicateFlag,
                p.DuplicateOfPaymentId,
                p.AchBatchId,
                p.AchGeneratedFileId,
                p.TraceNumber),
            static item => new KeysetCursor(item.CreatedAtUtc, item.Id),
            cancellationToken);
    }

    public async Task<IReadOnlyList<AchPaymentStateHistoryRecord>?> GetHistoryAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        bool exists = await _dbContext.Payments
            .AsNoTracking()
            .AnyAsync(p => p.Id == paymentId && p.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (!exists)
        {
            return null;
        }

        List<AchPaymentStateHistoryRecord> items = await _dbContext.PaymentStateHistory
            .AsNoTracking()
            .Where(h => h.AchPaymentId == paymentId)
            .OrderBy(h => h.SequenceNumber)
            .Select(h => new AchPaymentStateHistoryRecord(
                h.Id,
                h.AchPaymentId,
                h.SequenceNumber,
                h.FromStatus == null ? null : AchPaymentStatusValues.FromStorageValue(h.FromStatus),
                AchPaymentStatusValues.FromStorageValue(h.ToStatus),
                h.Reason,
                h.OccurredAt,
                h.Actor))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return items;
    }

    public async Task<AchPaymentTransitionResult> TryTransitionStatusAsync(
        AchPaymentTransitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                IQueryable<AchPaymentEntity> query = _dbContext.Payments
                    .AsTracking()
                    .Where(p => p.Id == request.PaymentId);

                if (request.RequiredClientId is not null)
                {
                    string requiredClientId = request.RequiredClientId;
                    query = query.Where(p => p.CreatedBy == requiredClientId);
                }

                AchPaymentEntity? entity = await query
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.NotFound, null, null);
                }

                AchPaymentStatus actualStatus = AchPaymentStatusValues.FromStorageValue(entity.Status);
                if (actualStatus != request.ExpectedFromStatus)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.StatusMismatch, null, actualStatus);
                }

                string expectedStorage = AchPaymentStatusValues.ToStorageValue(request.ExpectedFromStatus);
                string toStorage = AchPaymentStatusValues.ToStorageValue(request.ToStatus);

                entity.TransitionStatus(
                    expectedStorage,
                    toStorage,
                    request.OccurredAtUtc,
                    request.Actor,
                    request.Reason);

                AchPaymentStateHistoryEntity historyEntity = AchPaymentStateHistoryEntity.Create(
                    Guid.NewGuid(),
                    entity.Id,
                    entity.StateSequence,
                    expectedStorage,
                    toStorage,
                    request.Reason,
                    request.OccurredAtUtc,
                    request.Actor,
                    request.Actor);

                await _dbContext.PaymentStateHistory.AddAsync(historyEntity, cancellationToken).ConfigureAwait(false);

                if (request.OutboxEvent is not null)
                {
                    AchOutboxEventEntity outboxEntity = AchOutboxEventEntity.Create(
                        request.OutboxEvent.Id,
                        request.OutboxEvent.ClientId,
                        request.OutboxEvent.EventType,
                        request.OutboxEvent.AggregateType,
                        request.OutboxEvent.AggregateId,
                        request.OutboxEvent.IdempotencyKey,
                        request.OutboxEvent.PayloadJson,
                        request.OutboxEvent.CreatedAtUtc,
                        request.OutboxEvent.CreatedBy);

                    await _dbContext.OutboxEvents.AddAsync(outboxEntity, cancellationToken).ConfigureAwait(false);
                }

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateConcurrencyException)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.ConcurrencyConflict, null, null);
                }

                _dbContext.ChangeTracker.Clear();

                IReadOnlyList<AchPaymentAddendaRecord> addenda = await LoadAddendaAsync(entity, cancellationToken)
                    .ConfigureAwait(false);

                return new AchPaymentTransitionResult(
                    AchPaymentTransitionOutcome.Transitioned,
                    MapRecord(entity, addenda),
                    request.ToStatus);
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<AchPaymentAddendaRecord>> LoadAddendaAsync(
        AchPaymentEntity payment,
        CancellationToken cancellationToken)
    {
        if (payment.AddendaCount == 0)
        {
            return [];
        }

        return await _dbContext.PaymentAddenda
            .AsNoTracking()
            .Where(a => a.AchPaymentId == payment.Id)
            .OrderBy(a => a.SequenceNumber)
            .Select(a => new AchPaymentAddendaRecord(
                a.Id,
                a.SequenceNumber,
                a.AddendaTypeCode,
                a.PaymentRelatedInformation))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static AchPaymentCreationResult ResolveIdempotentResult(
        AchPaymentEntity existing,
        IReadOnlyList<AchPaymentAddendaRecord> existingAddenda,
        string requestedHash)
    {
        if (string.Equals(existing.RequestHash, requestedHash, StringComparison.Ordinal))
        {
            return new AchPaymentCreationResult(
                AchPaymentCreationOutcome.IdempotentReplay,
                MapRecord(existing, existingAddenda));
        }

        return new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotencyConflict, null);
    }

    private static AchPaymentRecord MapRecord(
        AchPaymentEntity entity,
        IReadOnlyList<AchPaymentAddendaRecord> addenda)
    {
        return new AchPaymentRecord(
            entity.Id,
            entity.IdempotencyKey,
            entity.RequestHash,
            entity.AchBatchHeaderTemplateId,
            entity.AccountTokenId,
            AchPaymentDirectionValues.FromStorageValue(entity.Direction),
            AchEntryTypeValues.FromStorageValue(entity.EntryType),
            entity.TransactionCode,
            entity.AmountCents,
            entity.SameDay,
            entity.EffectiveEntryDate,
            entity.IndividualIdentificationNumber,
            entity.IndividualName,
            entity.DiscretionaryData,
            entity.AddendaCount,
            AchPaymentStatusValues.FromStorageValue(entity.Status),
            entity.StateSequence,
            entity.CanceledAt,
            entity.CancellationReason,
            entity.CreatedAt,
            entity.CreatedBy,
            entity.UpdatedAt,
            entity.UpdatedBy,
            addenda,
            entity.DuplicateFlag,
            entity.DuplicateOfPaymentId,
            entity.AchBatchId,
            entity.AchGeneratedFileId,
            entity.TraceNumber);
    }

    private static bool IsPaymentIdempotencyUniqueViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx
                && sqlEx.Number is 2601 or 2627
                && sqlEx.Message.Contains(PersistenceConstants.PaymentIdempotencyUniqueIndexName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
