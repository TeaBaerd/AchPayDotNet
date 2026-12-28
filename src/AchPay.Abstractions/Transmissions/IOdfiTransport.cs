namespace AchPay.Abstractions.Transmissions;

public interface IOdfiTransport
{
    string TransportName { get; }

    bool SupportsAcknowledgmentPolling { get; }

    Task<OdfiTransmissionResponse> TransmitAsync(
        OdfiTransmissionRequest request,
        CancellationToken cancellationToken = default);

    Task<OdfiAcknowledgmentResponse> PollAcknowledgmentAsync(
        OdfiAcknowledgmentPollRequest request,
        CancellationToken cancellationToken = default);
}
