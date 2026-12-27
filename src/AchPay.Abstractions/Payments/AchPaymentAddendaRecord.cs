namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentAddendaRecord(
    Guid Id,
    int SequenceNumber,
    string AddendaTypeCode,
    string PaymentRelatedInformation);
