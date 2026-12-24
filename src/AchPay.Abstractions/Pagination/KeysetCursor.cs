namespace AchPay.Abstractions.Pagination;

public sealed record KeysetCursor(DateTimeOffset CreatedAtUtc, Guid Id);
