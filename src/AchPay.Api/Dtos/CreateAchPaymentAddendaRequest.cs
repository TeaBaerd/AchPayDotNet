namespace AchPay.Api.Dtos;

public sealed record CreateAchPaymentAddendaRequest(
    int? SequenceNumber,
    string? AddendaTypeCode,
    string PaymentRelatedInformation);
