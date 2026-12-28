namespace AchPay.Abstractions.Files;

public static class AchFileGenerationConstants
{
    public const int NachaRecordLength = 94;
    public const int NachaBlockingFactor = 10;
    public const long EntryHashModulus = 10_000_000_000L;
    public const int MaxBatchCountPerFile = 999_999;
    public const int MaxBlockCountPerFile = 999_999;
    public const int MaxFileEntryAddendaCount = 99_999_999;
    public const long MaxFileControlTotalCents = 999_999_999_999L;
    public const int TraceSequenceChunkSize = 100_000;
    public const int TraceNumberLength = 15;
    public const int EntryHashLength = 10;
    public const int FileCreationTimeLength = 4;
    public const string FileIdModifiers = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    public const string FileGenAdvisoryLockPrefix = "achpay:filegen:";
    public const string StorageProviderSqlServer = "SqlServer";
    public const string StorageProviderAzureBlob = "AzureBlob";
}
