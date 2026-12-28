namespace AchPay.Abstractions.Transmissions;

public interface IAchTransmissionSchedulerOrchestrator
{
    Task<AchDispatchExecutionResult?> RunScheduledCutoffDispatchAsync(
        CancellationToken cancellationToken = default);

    Task<AchDispatchExecutionResult?> RunDueRetriesAsync(
        CancellationToken cancellationToken = default);

    Task<int> RunPendingAcknowledgmentPollingAsync(
        CancellationToken cancellationToken = default);

    Task<AchStaleRecoveryResult?> RunStaleRecoverySweepAsync(
        CancellationToken cancellationToken = default);
}
