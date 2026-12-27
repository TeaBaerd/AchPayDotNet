using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;

namespace AchPay.Api.Pagination;

internal static class PaginationQueryParser
{
    public static PageRequest Parse(int? pageSize, string? cursor, string? direction)
    {
        SortDirection parsedDirection = SortDirection.Descending;
        if (!string.IsNullOrWhiteSpace(direction))
        {
            string normalized = direction.Trim();
            if (string.Equals(normalized, "asc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "ascending", StringComparison.OrdinalIgnoreCase))
            {
                parsedDirection = SortDirection.Ascending;
            }
            else if (string.Equals(normalized, "desc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "descending", StringComparison.OrdinalIgnoreCase))
            {
                parsedDirection = SortDirection.Descending;
            }
            else
            {
                throw new BusinessRuleViolationException(
                    "Invalid pagination request.",
                    [
                        new BusinessRuleViolation(
                            "direction",
                            "INVALID_SORT_DIRECTION",
                            "Sort direction must be 'asc' or 'desc'.")
                    ]);
            }
        }

        return new PageRequest(
            pageSize ?? PaginationDefaults.DefaultPageSize,
            cursor,
            parsedDirection);
    }
}
