namespace AchPay.Repository.Entities;

internal static class OutboxStatuses
{
    public const string Pending = "PENDING";
    public const string InProgress = "IN_PROGRESS";
    public const string Processed = "PROCESSED";
    public const string DeadLettered = "DEAD_LETTERED";
}
