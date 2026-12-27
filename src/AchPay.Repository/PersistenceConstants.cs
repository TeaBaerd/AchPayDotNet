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
    public const int MaxEncryptedAccountNumberLength = 512;
    public const int MaxEncryptionKeyVersionLength = 50;
    public const int MaxAccountNumberLastFourLength = 4;
    public const int RoutingNumberLength = 9;
    public const int MaxAccountTypeLength = 16;
    public const int MaxAccountHolderNameLength = 22;
    public const int ImmediateDestinationLength = 10;
    public const int ImmediateOriginLength = 10;
    public const int MaxImmediateDestinationNameLength = 23;
    public const int MaxImmediateOriginNameLength = 23;
    public const int MaxReferenceCodeLength = 8;
    public const int ServiceClassCodeLength = 3;
    public const int MaxCompanyNameLength = 16;
    public const int MaxCompanyDiscretionaryDataLength = 20;
    public const int MaxCompanyIdentificationLength = 10;
    public const int StandardEntryClassCodeLength = 3;
    public const int MaxCompanyEntryDescriptionLength = 10;
    public const int MaxCompanyDescriptiveDateLength = 6;
    public const int OriginatingDfiIdentificationLength = 8;
    public const int MaxPaymentDirectionLength = 16;
    public const int MaxEntryTypeLength = 16;
    public const int TransactionCodeLength = 2;
    public const int RequestHashLength = 64;
    public const int MaxIndividualIdentificationNumberLength = 15;
    public const int MaxIndividualNameLength = 22;
    public const int MaxDiscretionaryDataLength = 2;
    public const int MaxCancellationReasonLength = 256;
    public const int AddendaTypeCodeLength = 2;
    public const int MaxPaymentRelatedInformationLength = 80;
    public const string PaymentIdempotencyUniqueIndexName = "UQ_AchPayment_CreatedBy_IdempotencyKey_Active";
}
