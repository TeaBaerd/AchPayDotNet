namespace AchPay.Repository;

internal static class PersistenceConstants
{
    public const string Schema = "dbo";
    public const string TraceNumberSequenceName = "SeqAchTraceNumber";
    public const string MigrationsHistoryTable = "__EFMigrationsHistory";
    public const long MaxTraceSequenceValue = 9_999_999L;
    public const int MaxActorLength = 50;
    public const int MaxClientIdLength = 50;
    public const int MaxLockNameLength = 100;
    public const int MaxOwnerIdLength = 100;
    public const int MaxEventTypeLength = 64;
    public const int MaxAggregateTypeLength = 64;
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxStatusLength = 32;
}
