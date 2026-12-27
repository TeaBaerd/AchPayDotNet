namespace AchPay.Abstractions.Payments;

public static class AchPaymentLimits
{
    public const long MinLiveAmountCents = 1L;
    public const long MaxLiveAmountCents = 9_999_999_999L;
    public const long PrenoteAmountCents = 0L;

    public const int MaxAddendaCount = 9_999;
    public const int MinAddendaSequenceNumber = 1;
    public const int MaxAddendaSequenceNumber = 9_999;

    public const int AddendaTypeCodeLength = 2;
    public const string DefaultAddendaTypeCode = "05";
    public const int MaxPaymentRelatedInformationLength = 80;

    public const int MaxIndividualIdentificationNumberLength = 15;
    public const int MaxIndividualNameLength = 22;
    public const int MaxDiscretionaryDataLength = 2;

    public const int TransactionCodeLength = 2;
    public const int MaxIdempotencyKeyLength = 128;
    public const int RequestHashLength = 64;
    public const int MaxCancellationReasonLength = 256;

    public const int MinEffectiveEntryYear = 2000;
    public const int MaxEffectiveEntryYear = 2099;
}
