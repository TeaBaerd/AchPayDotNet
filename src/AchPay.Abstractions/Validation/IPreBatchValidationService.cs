namespace AchPay.Abstractions.Validation;

public interface IPreBatchValidationService
{
    Task<AchPaymentValidationResult> ValidatePaymentAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PreBatchValidationResult> ValidateBatchGroupAsync(
        PreBatchValidationRequest request,
        CancellationToken cancellationToken = default);
}
