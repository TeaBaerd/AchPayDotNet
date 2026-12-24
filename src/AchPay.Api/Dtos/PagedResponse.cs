namespace AchPay.Api.Dtos;

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    string? NextCursor,
    bool HasMore,
    int PageSize);
