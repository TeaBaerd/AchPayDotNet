namespace AchPay.Abstractions.Pagination;

public sealed record PageRequest(
    int PageSize = PaginationDefaults.DefaultPageSize,
    string? Cursor = null,
    SortDirection Direction = SortDirection.Descending);
