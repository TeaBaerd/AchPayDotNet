namespace AchPay.Api.Dtos;

public sealed record AchPaymentAddendaResponse(
    Guid Id,
    int SequenceNumber,
    string AddendaTypeCode,
    string PaymentRelatedInformation);
