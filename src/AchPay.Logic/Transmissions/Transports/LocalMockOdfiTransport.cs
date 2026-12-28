using System.Collections.Concurrent;
using AchPay.Abstractions.Transmissions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Transmissions.Transports;

internal sealed class LocalMockOdfiTransport : IOdfiTransport
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _submittedReferences = new(StringComparer.Ordinal);
    private readonly IOptions<AchTransmissionOptions> _options;
    private readonly TimeProvider _timeProvider;

    public LocalMockOdfiTransport(
        IOptions<AchTransmissionOptions> options,
        TimeProvider timeProvider)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string TransportName => AchTransmissionConstants.TransportLocalMock;

    public bool SupportsAcknowledgmentPolling => true;

    public Task<OdfiTransmissionResponse> TransmitAsync(
        OdfiTransmissionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        LocalMockOdfiOptions mock = _options.Value.LocalMock ?? new LocalMockOdfiOptions();
        string mode = mock.Mode?.Trim() ?? "Accept";
        string referenceId = $"MOCK-{request.TransmissionId:N}";

        OdfiTransmissionResponse response = mode.ToUpperInvariant() switch
        {
            "ACCEPT" => new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.Accepted,
                referenceId,
                "ACK",
                "Accepted by local mock ODFI.",
                HttpStatusCode: 200,
                IsRetryable: false,
                nowUtc),

            "PENDINGACK" => CreatePendingAckResponse(referenceId, nowUtc),

            "REJECT" => new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.Rejected,
                referenceId,
                "REJ",
                "Rejected by local mock ODFI.",
                HttpStatusCode: 422,
                IsRetryable: false,
                nowUtc),

            "TRANSIENTFAILURE" => new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.TransientFailure,
                null,
                null,
                "Simulated transient local mock ODFI outage.",
                HttpStatusCode: 503,
                IsRetryable: true,
                nowUtc),

            "PERMANENTFAILURE" => new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.PermanentFailure,
                null,
                null,
                "Simulated permanent local mock ODFI rejection.",
                HttpStatusCode: 403,
                IsRetryable: false,
                nowUtc),

            _ => new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.Accepted,
                referenceId,
                "ACK",
                "Accepted by local mock ODFI.",
                HttpStatusCode: 200,
                IsRetryable: false,
                nowUtc)
        };

        return Task.FromResult(response);
    }

    public Task<OdfiAcknowledgmentResponse> PollAcknowledgmentAsync(
        OdfiAcknowledgmentPollRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (string.IsNullOrWhiteSpace(request.OdfiReferenceId)
            || !_submittedReferences.ContainsKey(request.OdfiReferenceId))
        {
            return Task.FromResult(new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Pending,
                request.OdfiReferenceId,
                null,
                "No mock acknowledgment available yet.",
                nowUtc));
        }

        string resolution = _options.Value.LocalMock?.AckPollResolution?.Trim() ?? "Acknowledged";
        OdfiAcknowledgmentResponse response = resolution.ToUpperInvariant() switch
        {
            "REJECTED" => new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Rejected,
                request.OdfiReferenceId,
                "REJ",
                "Rejected during mock acknowledgment poll.",
                nowUtc),

            "PENDING" => new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Pending,
                request.OdfiReferenceId,
                null,
                "Still awaiting mock acknowledgment.",
                nowUtc),

            _ => new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Acknowledged,
                request.OdfiReferenceId,
                "ACK",
                "Acknowledged during mock acknowledgment poll.",
                nowUtc)
        };

        return Task.FromResult(response);
    }

    private OdfiTransmissionResponse CreatePendingAckResponse(string referenceId, DateTimeOffset nowUtc)
    {
        _submittedReferences[referenceId] = nowUtc;
        return new OdfiTransmissionResponse(
            OdfiTransmissionOutcome.PendingAcknowledgment,
            referenceId,
            "PENDING",
            "Accepted pending asynchronous acknowledgment by local mock ODFI.",
            HttpStatusCode: 202,
            IsRetryable: false,
            nowUtc);
    }
}
