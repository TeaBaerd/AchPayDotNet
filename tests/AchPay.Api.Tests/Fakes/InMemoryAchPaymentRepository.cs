using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;

namespace AchPay.Api.Tests.Fakes;

public sealed class InMemoryAchPaymentRepository : IAchPaymentRepository
{
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, AchPaymentRecord> _payments = [];
    private readonly Dictionary<Guid, List<AchPaymentStateHistoryRecord>> _history = [];
    private readonly List<AchOutboxEventDraft> _outbox = [];
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchPaymentRepository(IKeysetCursorCodec cursorCodec)
    {
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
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
                    p.UpdatedBy))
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
}
