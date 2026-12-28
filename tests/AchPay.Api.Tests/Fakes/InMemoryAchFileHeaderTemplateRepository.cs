using System.Collections.Concurrent;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchFileHeaderTemplateRepository : IAchFileHeaderTemplateRepository
{
    private readonly ConcurrentDictionary<Guid, StoredRecord> _records = new();
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchFileHeaderTemplateRepository(IKeysetCursorCodec cursorCodec)
    {
        _cursorCodec = cursorCodec;
    }

    public Task CreateAsync(AchFileHeaderTemplateRecord record, CancellationToken cancellationToken = default)
    {
        _records[record.Id] = new StoredRecord(record, false);
        return Task.CompletedTask;
    }

    public Task<AchFileHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
    {
        if (!_records.TryGetValue(templateId, out StoredRecord? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult<AchFileHeaderTemplateRecord?>(null);
        }

        return Task.FromResult<AchFileHeaderTemplateRecord?>(stored.Record);
    }

    public Task<bool> ExistsActiveForClientAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
    {
        bool exists = _records.TryGetValue(templateId, out StoredRecord? stored)
            && !stored.IsRemoved
            && string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal);
        return Task.FromResult(exists);
    }

    public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(string clientId, PageRequest pageRequest, CancellationToken cancellationToken = default)
    {
        IEnumerable<AchFileHeaderTemplateRecord> query = _records.Values
            .Where(s => !s.IsRemoved && string.Equals(s.Record.CreatedBy, clientId, StringComparison.Ordinal))
            .Select(s => s.Record);

        return Task.FromResult(Paginate(query, pageRequest, _cursorCodec, static r => new KeysetCursor(r.CreatedAtUtc, r.Id)));
    }

    public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
    {
        if (!_records.TryGetValue(templateId, out StoredRecord? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult(false);
        }

        _records[templateId] = stored with { IsRemoved = true };
        return Task.FromResult(true);
    }

    internal IReadOnlyDictionary<Guid, AchFileHeaderTemplateRecord> GetActiveByIdsForClient(
        IReadOnlyCollection<Guid> templateIds,
        string clientId)
    {
        Dictionary<Guid, AchFileHeaderTemplateRecord> map = [];
        foreach (Guid id in templateIds.Distinct())
        {
            if (_records.TryGetValue(id, out StoredRecord? stored)
                && !stored.IsRemoved
                && string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                map[id] = stored.Record;
            }
        }

        return map;
    }

    internal static PagedResult<T> Paginate<T>(
        IEnumerable<T> source,
        PageRequest request,
        IKeysetCursorCodec cursorCodec,
        Func<T, KeysetCursor> cursorExtractor)
    {
        if (request.PageSize < PaginationDefaults.MinPageSize || request.PageSize > PaginationDefaults.MaxPageSize)
        {
            throw new BusinessRuleViolationException(
                "Invalid pagination request.",
                [new BusinessRuleViolation("pageSize", "INVALID_PAGE_SIZE", "Page size is out of bounds.")]);
        }

        KeysetCursor? cursor = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            if (!cursorCodec.TryDecode(request.Cursor, out cursor) || cursor is null)
            {
                throw new BusinessRuleViolationException(
                    "Invalid pagination request.",
                    [new BusinessRuleViolation("cursor", "INVALID_CURSOR", "The pagination cursor is malformed or unsupported.")]);
            }
        }

        IEnumerable<T> filtered = source;
        if (cursor is not null)
        {
            filtered = request.Direction == SortDirection.Descending
                ? filtered.Where(item =>
                {
                    KeysetCursor c = cursorExtractor(item);
                    return c.CreatedAtUtc < cursor.CreatedAtUtc || (c.CreatedAtUtc == cursor.CreatedAtUtc && c.Id.CompareTo(cursor.Id) < 0);
                })
                : filtered.Where(item =>
                {
                    KeysetCursor c = cursorExtractor(item);
                    return c.CreatedAtUtc > cursor.CreatedAtUtc || (c.CreatedAtUtc == cursor.CreatedAtUtc && c.Id.CompareTo(cursor.Id) > 0);
                });
        }

        IEnumerable<T> ordered = request.Direction == SortDirection.Descending
            ? filtered.OrderByDescending(i => cursorExtractor(i).CreatedAtUtc).ThenByDescending(i => cursorExtractor(i).Id)
            : filtered.OrderBy(i => cursorExtractor(i).CreatedAtUtc).ThenBy(i => cursorExtractor(i).Id);

        List<T> rows = ordered.Take(request.PageSize + 1).ToList();
        bool hasMore = rows.Count > request.PageSize;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        string? nextCursor = hasMore && rows.Count > 0 ? cursorCodec.Encode(cursorExtractor(rows[^1])) : null;
        return new PagedResult<T>(rows, nextCursor, hasMore, request.PageSize);
    }

    private sealed record StoredRecord(AchFileHeaderTemplateRecord Record, bool IsRemoved);
}
