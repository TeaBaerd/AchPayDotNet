using System.Collections.Concurrent;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Api.Tests.Fakes;

public sealed class InMemoryAchPaymentRepository : IAchPaymentRepository
{
    private readonly Lock _sync = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clientLocks = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, AchPaymentRecord> _payments = [];
    private readonly Dictionary<Guid, List<AchPaymentStateHistoryRecord>> _history = [];
    private readonly List<AchOutboxEventDraft> _outbox = [];
    private readonly IKeysetCursorCodec _cursorCodec;
    private readonly IAchVelocityLimitRepository _velocityLimitRepository;

    public InMemoryAchPaymentRepository(
        IKeysetCursorCodec cursorCodec,
        IAchVelocityLimitRepository velocityLimitRepository)
    {
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
        _velocityLimitRepository = velocityLimitRepository ?? throw new ArgumentNullException(nameof(velocityLimitRepository));
    }

    public IReadOnlyList<AchOutboxEventDraft> GetOutboxEvents()
    {
        lock (_sync)
        {
            return _outbox.ToArray();
        }
    }

    public Task<AchPaymentRecord?> FindByIdAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_payments.TryGetValue(paymentId, out AchPaymentRecord? record)
                && string.Equals(record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchPaymentRecord?>(record);
            }

            return Task.FromResult<AchPaymentRecord?>(null);
        }
    }

    public Task<AchPaymentRecord?> FindByIdempotencyKeyAsync(
        string clientId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(p.IdempotencyKey, idempotencyKey, StringComparison.Ordinal));
            return Task.FromResult(existing);
        }
    }

    public Task<AchPaymentCreationResult> CreateAtomicWithOutboxAsync(
        NewAchPaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, command.Payment.CreatedBy, StringComparison.Ordinal)
                && string.Equals(p.IdempotencyKey, command.Payment.IdempotencyKey, StringComparison.Ordinal));

            if (existing is not null)
            {
                return Task.FromResult(string.Equals(existing.RequestHash, command.Payment.RequestHash, StringComparison.Ordinal)
                    ? new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotentReplay, existing)
                    : new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotencyConflict, null));
            }

            _payments[command.Payment.Id] = command.Payment;
            _history[command.Payment.Id] = [command.InitialHistory];
            _outbox.Add(command.OutboxEvent);
            return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment));
        }
    }

    public async Task<AchPaymentCreationResult> CreateAtomicWithVelocityCheckAsync(
        AchPaymentOriginationRequest request,
        Func<AchPaymentVelocitySnapshot, AchPaymentOriginationDecision> evaluator,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim gate = _clientLocks.GetOrAdd(request.ClientId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AchVelocityLimitRecord? customLimit = await _velocityLimitRepository
                .FindByClientIdAsync(request.ClientId, cancellationToken)
                .ConfigureAwait(false);

            lock (_sync)
            {
                AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                    string.Equals(p.CreatedBy, request.ClientId, StringComparison.Ordinal)
                    && string.Equals(p.IdempotencyKey, request.IdempotencyKey, StringComparison.Ordinal));

                if (existing is not null)
                {
                    return string.Equals(existing.RequestHash, request.RequestHash, StringComparison.Ordinal)
                        ? new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotentReplay, existing)
                        : new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotencyConflict, null);
                }

                int effectiveWindowHours = customLimit?.DuplicateWindowHours ?? request.DefaultDuplicateWindowHours;
                AchPaymentVelocityUsage usage = ComputeUsageLocked(
                    request.ClientId,
                    request.AchBatchHeaderTemplateId,
                    request.EffectiveEntryDate,
                    request.Direction,
                    request.DailyWindowStartUtc,
                    request.DailyWindowEndUtc,
                    excludePaymentId: null);

                Guid? duplicateOfPaymentId = null;
                if (effectiveWindowHours > 0)
                {
                    DateTimeOffset cutoffUtc = request.OccurredAtUtc.AddHours(-effectiveWindowHours);
                    duplicateOfPaymentId = _payments.Values
                        .Where(p => string.Equals(p.CreatedBy, request.ClientId, StringComparison.Ordinal)
                            && p.AchBatchHeaderTemplateId == request.AchBatchHeaderTemplateId
                            && p.AccountTokenId == request.AccountTokenId
                            && p.Direction == request.Direction
                            && p.EntryType == request.EntryType
                            && p.AmountCents == request.AmountCents
                            && p.EffectiveEntryDate == request.EffectiveEntryDate
                            && p.CreatedAtUtc >= cutoffUtc
                            && p.Status != AchPaymentStatus.Canceled
                            && p.Status != AchPaymentStatus.Failed)
                        .OrderByDescending(p => p.CreatedAtUtc)
                        .ThenByDescending(p => p.Id)
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefault();
                }

                AchPaymentVelocitySnapshot snapshot = new(
                    customLimit,
                    usage.BatchPendingDirectionCents,
                    usage.DailyDirectionTotalCents,
                    usage.DailyPaymentCount,
                    duplicateOfPaymentId);

                AchPaymentOriginationDecision decision = evaluator(snapshot);
                if (decision.Kind == AchPaymentOriginationDecisionKind.RejectVelocity)
                {
                    return new AchPaymentCreationResult(AchPaymentCreationOutcome.VelocityViolation, null, decision.Violations);
                }

                if (decision.Kind == AchPaymentOriginationDecisionKind.RejectDuplicate)
                {
                    return new AchPaymentCreationResult(AchPaymentCreationOutcome.DuplicateRejected, null, null, decision.DuplicateOfPaymentId);
                }

                NewAchPaymentCommand command = decision.Command
                    ?? throw new InvalidOperationException("Accepted origination decision must include a payment command.");

                _payments[command.Payment.Id] = command.Payment;
                _history[command.Payment.Id] = [command.InitialHistory];
                _outbox.Add(command.OutboxEvent);
                return new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<AchPaymentVelocityUsage> GetVelocityUsageAsync(
        string clientId,
        Guid achBatchHeaderTemplateId,
        DateOnly effectiveEntryDate,
        AchPaymentDirection direction,
        DateTimeOffset dailyWindowStartUtc,
        DateTimeOffset dailyWindowEndUtc,
        Guid? excludePaymentId = null,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(ComputeUsageLocked(
                clientId,
                achBatchHeaderTemplateId,
                effectiveEntryDate,
                direction,
                dailyWindowStartUtc,
                dailyWindowEndUtc,
                excludePaymentId));
        }
    }

    private AchPaymentVelocityUsage ComputeUsageLocked(
        string clientId,
        Guid achBatchHeaderTemplateId,
        DateOnly effectiveEntryDate,
        AchPaymentDirection direction,
        DateTimeOffset dailyWindowStartUtc,
        DateTimeOffset dailyWindowEndUtc,
        Guid? excludePaymentId)
    {
        long batchPending = _payments.Values
            .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                && (!excludePaymentId.HasValue || p.Id != excludePaymentId.Value)
                && p.AchBatchHeaderTemplateId == achBatchHeaderTemplateId
                && p.EffectiveEntryDate == effectiveEntryDate
                && p.Direction == direction
                && p.Status == AchPaymentStatus.Pending)
            .Sum(p => p.AmountCents);

        AchPaymentRecord[] dailyRows = _payments.Values
            .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                && (!excludePaymentId.HasValue || p.Id != excludePaymentId.Value)
                && p.CreatedAtUtc >= dailyWindowStartUtc
                && p.CreatedAtUtc < dailyWindowEndUtc
                && p.Status != AchPaymentStatus.Canceled
                && p.Status != AchPaymentStatus.Failed)
            .ToArray();

        long dailyDirectionTotal = dailyRows
            .Where(p => p.Direction == direction)
            .Sum(p => p.AmountCents);

        return new AchPaymentVelocityUsage(batchPending, dailyDirectionTotal, dailyRows.Length);
    }

    public Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(
        string clientId,
        AchPaymentListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        if (pageRequest.PageSize < PaginationDefaults.MinPageSize || pageRequest.PageSize > PaginationDefaults.MaxPageSize)
        {
            throw new BusinessRuleViolationException(
                "Invalid pagination request.",
                [
                    new BusinessRuleViolation(
                        "pageSize",
                        "INVALID_PAGE_SIZE",
                        $"Page size must be between {PaginationDefaults.MinPageSize} and {PaginationDefaults.MaxPageSize}.")
                ]);
        }

        KeysetCursor? cursor = null;
        if (!string.IsNullOrEmpty(pageRequest.Cursor)
            && (!_cursorCodec.TryDecode(pageRequest.Cursor, out cursor) || cursor is null))
        {
            throw new BusinessRuleViolationException(
                "Invalid pagination request.",
                [
                    new BusinessRuleViolation(
                        "cursor",
                        "INVALID_CURSOR",
                        "The pagination cursor is malformed or unsupported.")
                ]);
        }

        lock (_sync)
        {
            IEnumerable<AchPaymentRecord> query = _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal));

            if (filter.Status.HasValue)
            {
                query = query.Where(p => p.Status == filter.Status.Value);
            }

            if (filter.Direction.HasValue)
            {
                query = query.Where(p => p.Direction == filter.Direction.Value);
            }

            if (filter.EntryType.HasValue)
            {
                query = query.Where(p => p.EntryType == filter.EntryType.Value);
            }

            if (filter.AchBatchHeaderTemplateId.HasValue)
            {
                query = query.Where(p => p.AchBatchHeaderTemplateId == filter.AchBatchHeaderTemplateId.Value);
            }

            if (filter.SameDay.HasValue)
            {
                query = query.Where(p => p.SameDay == filter.SameDay.Value);
            }

            if (filter.EffectiveEntryDateFrom.HasValue)
            {
                query = query.Where(p => p.EffectiveEntryDate >= filter.EffectiveEntryDateFrom.Value);
            }

            if (filter.EffectiveEntryDateTo.HasValue)
            {
                query = query.Where(p => p.EffectiveEntryDate <= filter.EffectiveEntryDateTo.Value);
            }

            if (filter.FlaggedDuplicate.HasValue)
            {
                query = filter.FlaggedDuplicate.Value
                    ? query.Where(p => string.Equals(p.DuplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal))
                    : query.Where(p => p.DuplicateFlag is null);
            }

            if (cursor is not null)
            {
                DateTimeOffset cursorCreatedAt = cursor.CreatedAtUtc;
                Guid cursorId = cursor.Id;
                query = pageRequest.Direction == SortDirection.Descending
                    ? query.Where(p => p.CreatedAtUtc < cursorCreatedAt || (p.CreatedAtUtc == cursorCreatedAt && p.Id.CompareTo(cursorId) < 0))
                    : query.Where(p => p.CreatedAtUtc > cursorCreatedAt || (p.CreatedAtUtc == cursorCreatedAt && p.Id.CompareTo(cursorId) > 0));
            }

            IEnumerable<AchPaymentRecord> ordered = pageRequest.Direction == SortDirection.Descending
                ? query.OrderByDescending(p => p.CreatedAtUtc).ThenByDescending(p => p.Id)
                : query.OrderBy(p => p.CreatedAtUtc).ThenBy(p => p.Id);

            List<AchPaymentSummaryRecord> rows = ordered
                .Take(pageRequest.PageSize + 1)
                .Select(static p => new AchPaymentSummaryRecord(
                    p.Id,
                    p.IdempotencyKey,
                    p.AchBatchHeaderTemplateId,
                    p.AccountTokenId,
                    p.Direction,
                    p.EntryType,
                    p.TransactionCode,
                    p.AmountCents,
                    p.SameDay,
                    p.EffectiveEntryDate,
                    p.IndividualIdentificationNumber,
                    p.IndividualName,
                    p.DiscretionaryData,
                    p.AddendaCount,
                    p.Status,
                    p.CanceledAtUtc,
                    p.CancellationReason,
                    p.CreatedAtUtc,
                    p.CreatedBy,
                    p.UpdatedAtUtc,
                    p.UpdatedBy,
                    p.DuplicateFlag,
                    p.DuplicateOfPaymentId,
                    p.AchBatchId,
                    p.AchGeneratedFileId,
                    p.TraceNumber))
                .ToList();

            bool hasMore = rows.Count > pageRequest.PageSize;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            string? nextCursor = hasMore && rows.Count > 0
                ? _cursorCodec.Encode(new KeysetCursor(rows[^1].CreatedAtUtc, rows[^1].Id))
                : null;

            return Task.FromResult(new PagedResult<AchPaymentSummaryRecord>(rows, nextCursor, hasMore, pageRequest.PageSize));
        }
    }

    public Task<IReadOnlyList<AchPaymentStateHistoryRecord>?> GetHistoryAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_payments.TryGetValue(paymentId, out AchPaymentRecord? record)
                || !string.Equals(record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<IReadOnlyList<AchPaymentStateHistoryRecord>?>(null);
            }

            return Task.FromResult<IReadOnlyList<AchPaymentStateHistoryRecord>?>(
                _history[paymentId].OrderBy(h => h.SequenceNumber).ToArray());
        }
    }

    public Task<AchPaymentTransitionResult> TryTransitionStatusAsync(
        AchPaymentTransitionRequest request,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_payments.TryGetValue(request.PaymentId, out AchPaymentRecord? existing)
                || (request.RequiredClientId is not null && !string.Equals(existing.CreatedBy, request.RequiredClientId, StringComparison.Ordinal)))
            {
                return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.NotFound, null, null));
            }

            if (existing.Status != request.ExpectedFromStatus)
            {
                return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.StatusMismatch, null, existing.Status));
            }

            int nextSeq = existing.StateSequence + 1;
            AchPaymentRecord updated = existing with
            {
                Status = request.ToStatus,
                StateSequence = nextSeq,
                CanceledAtUtc = request.ToStatus == AchPaymentStatus.Canceled ? request.OccurredAtUtc : existing.CanceledAtUtc,
                CancellationReason = request.ToStatus == AchPaymentStatus.Canceled ? request.Reason : existing.CancellationReason,
                UpdatedAtUtc = request.OccurredAtUtc,
                UpdatedBy = request.Actor
            };

            _payments[request.PaymentId] = updated;
            _history[request.PaymentId].Add(new AchPaymentStateHistoryRecord(
                Guid.NewGuid(),
                request.PaymentId,
                nextSeq,
                request.ExpectedFromStatus,
                request.ToStatus,
                request.Reason,
                request.OccurredAtUtc,
                request.Actor));

            if (request.OutboxEvent is not null)
            {
                _outbox.Add(request.OutboxEvent);
            }

            return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.Transitioned, updated, request.ToStatus));
        }
    }

    internal IReadOnlyList<AchPaymentRecord> GetPendingUnbatchedPayments(
        string clientId,
        DateOnly? effectiveEntryDateFilter,
        bool? sameDayFilter,
        IReadOnlySet<Guid>? allowedBatchTemplateIds)
    {
        lock (_sync)
        {
            return _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                    && p.Status == AchPaymentStatus.Pending
                    && p.AchBatchId is null
                    && (!effectiveEntryDateFilter.HasValue || p.EffectiveEntryDate == effectiveEntryDateFilter.Value)
                    && (!sameDayFilter.HasValue || p.SameDay == sameDayFilter.Value)
                    && (allowedBatchTemplateIds is null || allowedBatchTemplateIds.Contains(p.AchBatchHeaderTemplateId)))
                .OrderBy(p => p.CreatedAtUtc)
                .ThenBy(p => p.Id)
                .ToArray();
        }
    }

    internal void ApplyFileGeneration(
        string clientId,
        IReadOnlyList<AchPay.Abstractions.Files.AchFileTraceMappingRecord> mappings,
        IReadOnlyList<AchOutboxEventDraft> outboxEvents,
        DateTimeOffset occurredAtUtc)
    {
        lock (_sync)
        {
            foreach (AchPay.Abstractions.Files.AchFileTraceMappingRecord mapping in mappings)
            {
                if (!_payments.TryGetValue(mapping.AchPaymentId, out AchPaymentRecord? existing)
                    || !string.Equals(existing.CreatedBy, clientId, StringComparison.Ordinal)
                    || existing.Status != AchPaymentStatus.Pending
                    || existing.AchBatchId is not null)
                {
                    throw new DomainConflictException("One or more payments changed state concurrently during ACH file generation.");
                }
            }

            foreach (AchPay.Abstractions.Files.AchFileTraceMappingRecord mapping in mappings)
            {
                AchPaymentRecord existing = _payments[mapping.AchPaymentId];
                int batchedSeq = existing.StateSequence + 1;
                int fileGenSeq = batchedSeq + 1;

                _payments[mapping.AchPaymentId] = existing with
                {
                    AchBatchId = mapping.AchBatchId,
                    AchGeneratedFileId = mapping.AchGeneratedFileId,
                    TraceNumber = mapping.TraceNumber,
                    Status = AchPaymentStatus.FileGenerated,
                    StateSequence = fileGenSeq,
                    UpdatedAtUtc = occurredAtUtc,
                    UpdatedBy = clientId
                };

                _history[mapping.AchPaymentId].Add(new AchPaymentStateHistoryRecord(
                    Guid.NewGuid(),
                    mapping.AchPaymentId,
                    batchedSeq,
                    AchPaymentStatus.Pending,
                    AchPaymentStatus.Batched,
                    "Included in ACH batch.",
                    occurredAtUtc,
                    clientId));

                _history[mapping.AchPaymentId].Add(new AchPaymentStateHistoryRecord(
                    Guid.NewGuid(),
                    mapping.AchPaymentId,
                    fileGenSeq,
                    AchPaymentStatus.Batched,
                    AchPaymentStatus.FileGenerated,
                    "Generated NACHA file.",
                    occurredAtUtc,
                    clientId));
            }

            _outbox.AddRange(outboxEvents);
        }
    }

    internal void CascadeFilePaymentsStatus(
        Guid fileId,
        AchPaymentStatus targetStatus,
        string reason,
        DateTimeOffset occurredAtUtc,
        string actor,
        Func<Guid, string, Guid, string, DateTimeOffset, AchOutboxEventDraft>? outboxFactory)
    {
        lock (_sync)
        {
            foreach (Guid paymentId in _payments.Keys.ToArray())
            {
                AchPaymentRecord existing = _payments[paymentId];
                if (existing.AchGeneratedFileId != fileId)
                {
                    continue;
                }

                bool transition = targetStatus == AchPaymentStatus.Transmitted
                    ? existing.Status == AchPaymentStatus.FileGenerated
                    : existing.Status is AchPaymentStatus.FileGenerated or AchPaymentStatus.Transmitted;
                if (!transition)
                {
                    continue;
                }

                int nextSeq = existing.StateSequence + 1;
                AchPaymentStatus previous = existing.Status;
                _payments[paymentId] = existing with
                {
                    Status = targetStatus,
                    StateSequence = nextSeq,
                    UpdatedAtUtc = occurredAtUtc,
                    UpdatedBy = actor
                };

                _history[paymentId].Add(new AchPaymentStateHistoryRecord(
                    Guid.NewGuid(),
                    paymentId,
                    nextSeq,
                    previous,
                    targetStatus,
                    reason,
                    occurredAtUtc,
                    actor));

                if (outboxFactory is not null)
                {
                    string statusText = targetStatus == AchPaymentStatus.Transmitted ? "TRANSMITTED" : "FAILED";
                    _outbox.Add(outboxFactory(paymentId, existing.CreatedBy, fileId, statusText, occurredAtUtc));
                }
            }
        }
    }

    internal void AddOutboxEvents(IEnumerable<AchOutboxEventDraft> events)
    {
        lock (_sync)
        {
            _outbox.AddRange(events);
        }
    }

    internal IReadOnlyList<AchPaymentRecord> GetClientPaymentsByIds(string clientId, IReadOnlyCollection<Guid> paymentIds)
    {
        lock (_sync)
        {
            return _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal) && paymentIds.Contains(p.Id))
                .OrderBy(static p => p.CreatedAtUtc)
                .ThenBy(static p => p.Id)
                .ToArray();
        }
    }

    internal IReadOnlyList<AchPaymentRecord> GetClientPaymentsByBatchId(string clientId, Guid batchId)
    {
        lock (_sync)
        {
            return _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal) && p.AchBatchId == batchId)
                .ToArray();
        }
    }

    internal IReadOnlyList<AchPaymentRecord> GetClientPaymentsByFileId(string clientId, Guid fileId)
    {
        lock (_sync)
        {
            return _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal) && p.AchGeneratedFileId == fileId)
                .ToArray();
        }
    }

    internal AchPaymentRecord? GetClientPaymentByTraceNumber(string clientId, string traceNumber)
    {
        lock (_sync)
        {
            return _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(p.TraceNumber, traceNumber, StringComparison.Ordinal));
        }
    }

    internal void TransitionPaymentInbound(
        Guid paymentId,
        AchPaymentStatus expectedFromStatus,
        AchPaymentStatus toStatus,
        string reason,
        DateTimeOffset occurredAtUtc,
        string actor)
    {
        lock (_sync)
        {
            AchPaymentRecord existing = _payments[paymentId];
            if (existing.Status != expectedFromStatus)
            {
                throw new DomainConflictException("Payment status changed concurrently.");
            }

            int nextSeq = existing.StateSequence + 1;
            _payments[paymentId] = existing with
            {
                Status = toStatus,
                StateSequence = nextSeq,
                UpdatedAtUtc = occurredAtUtc,
                UpdatedBy = actor
            };

            _history[paymentId].Add(new AchPaymentStateHistoryRecord(
                Guid.NewGuid(),
                paymentId,
                nextSeq,
                expectedFromStatus,
                toStatus,
                reason,
                occurredAtUtc,
                actor));
        }
    }

    internal (int Count, long AmountCents) GetOriginatedDebitTotals(string clientId, DateTimeOffset startUtc, DateTimeOffset endUtc)
    {
        lock (_sync)
        {
            AchPaymentRecord[] rows = _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                    && p.Direction == AchPaymentDirection.Debit
                    && p.Status is AchPaymentStatus.Transmitted or AchPaymentStatus.Settled or AchPaymentStatus.Returned
                    && p.CreatedAtUtc >= startUtc
                    && p.CreatedAtUtc <= endUtc)
                .ToArray();
            return (rows.Length, rows.Sum(static p => p.AmountCents));
        }
    }
}
