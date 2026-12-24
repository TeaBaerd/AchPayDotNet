using System.Linq.Expressions;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository.Pagination;

internal static class QueryableKeysetPaginationExtensions
{
    public static async Task<PagedResult<TResult>> ToPagedResultAsync<TEntity, TResult>(
        this IQueryable<TEntity> query,
        PageRequest request,
        IKeysetCursorCodec cursorCodec,
        Expression<Func<TEntity, TResult>> selector,
        Func<TResult, KeysetCursor> cursorExtractor,
        CancellationToken cancellationToken = default)
        where TEntity : AuditableEntity
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(cursorCodec);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(cursorExtractor);

        if (request.PageSize < PaginationDefaults.MinPageSize || request.PageSize > PaginationDefaults.MaxPageSize)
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
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            if (!cursorCodec.TryDecode(request.Cursor, out cursor) || cursor is null)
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
        }

        IQueryable<TEntity> filtered = query;
        if (cursor is not null)
        {
            DateTimeOffset cursorCreatedAt = cursor.CreatedAtUtc;
            Guid cursorId = cursor.Id;

            filtered = request.Direction == SortDirection.Descending
                ? filtered.Where(e =>
                    e.CreatedAt < cursorCreatedAt
                    || (e.CreatedAt == cursorCreatedAt && e.Id.CompareTo(cursorId) < 0))
                : filtered.Where(e =>
                    e.CreatedAt > cursorCreatedAt
                    || (e.CreatedAt == cursorCreatedAt && e.Id.CompareTo(cursorId) > 0));
        }

        IOrderedQueryable<TEntity> ordered = request.Direction == SortDirection.Descending
            ? filtered.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            : filtered.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id);

        List<TResult> rows = await ordered
            .Take(request.PageSize + 1)
            .Select(selector)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > request.PageSize;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        string? nextCursor = hasMore && rows.Count > 0
            ? cursorCodec.Encode(cursorExtractor(rows[^1]))
            : null;

        return new PagedResult<TResult>(rows, nextCursor, hasMore, request.PageSize);
    }
}
