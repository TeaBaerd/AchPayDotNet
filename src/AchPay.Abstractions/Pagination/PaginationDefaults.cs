namespace AchPay.Abstractions.Pagination;

public static class PaginationDefaults
{
    public const int DefaultPageSize = 50;
    public const int MinPageSize = 1;
    public const int MaxPageSize = 200;
    public const int MaxCursorLength = 512;
}
