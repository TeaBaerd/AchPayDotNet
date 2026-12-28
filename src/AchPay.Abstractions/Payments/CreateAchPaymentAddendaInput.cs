namespace AchPay.Abstractions.Payments;

public sealed record CreateAchPaymentAddendaInput(
    int? SequenceNumber,
    string? AddendaTypeCode,
    string PaymentRelatedInformation);
