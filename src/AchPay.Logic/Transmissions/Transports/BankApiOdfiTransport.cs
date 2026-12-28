using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AchPay.Abstractions.Transmissions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Transmissions.Transports;

internal sealed partial class BankApiOdfiTransport : IOdfiTransport
{
    private readonly HttpClient _httpClient;
    private readonly BankApiOdfiOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BankApiOdfiTransport> _logger;

    public BankApiOdfiTransport(
        HttpClient httpClient,
        IOptions<AchTransmissionOptions> options,
        TimeProvider timeProvider,
        ILogger<BankApiOdfiTransport> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.BankApi ?? new BankApiOdfiOptions();
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string TransportName => AchTransmissionConstants.TransportBankApi;

    public bool SupportsAcknowledgmentPolling => true;

    public async Task<OdfiTransmissionResponse> TransmitAsync(
        OdfiTransmissionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        Uri targetUri = BuildValidatedUri(_options.UploadPath);

        using HttpRequestMessage httpRequest = new(HttpMethod.Post, targetUri);
        ReadOnlyMemoryContent content = new(request.PlaintextNachaBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "us-ascii" };
        httpRequest.Content = content;

        httpRequest.Headers.TryAddWithoutValidation("Idempotency-Key", request.IdempotencyKey);
        httpRequest.Headers.TryAddWithoutValidation("X-Ach-File-Id", request.FileId.ToString("D"));
        httpRequest.Headers.TryAddWithoutValidation("X-Ach-File-Name", request.FileName);
        httpRequest.Headers.TryAddWithoutValidation("X-Ach-Content-Sha256", request.ContentSha256);
        ApplyAuthentication(httpRequest);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            int statusCode = (int)response.StatusCode;
            BankApiPayload? payload = await TryReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
            string? referenceId = payload?.ReferenceId ?? payload?.OdfiReferenceId;
            string? ackCode = payload?.AcknowledgmentCode ?? payload?.Code;

            LogBankApiTransmitCompleted(_logger, request.FileId, request.TransmissionId, statusCode);

            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                return new OdfiTransmissionResponse(
                    OdfiTransmissionOutcome.PendingAcknowledgment,
                    referenceId,
                    ackCode ?? "PENDING",
                    "Bank API accepted file pending asynchronous acknowledgment.",
                    statusCode,
                    IsRetryable: false,
                    _timeProvider.GetUtcNow());
            }

            if (response.IsSuccessStatusCode)
            {
                string? statusText = payload?.Status?.Trim();
                if (string.Equals(statusText, "REJECTED", StringComparison.OrdinalIgnoreCase))
                {
                    return new OdfiTransmissionResponse(
                        OdfiTransmissionOutcome.Rejected,
                        referenceId,
                        ackCode ?? "REJ",
                        "Bank API rejected the submitted ACH file.",
                        statusCode,
                        IsRetryable: false,
                        _timeProvider.GetUtcNow());
                }

                if (string.Equals(statusText, "PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(statusText, "PENDING_ACK", StringComparison.OrdinalIgnoreCase))
                {
                    return new OdfiTransmissionResponse(
                        OdfiTransmissionOutcome.PendingAcknowledgment,
                        referenceId,
                        ackCode ?? "PENDING",
                        "Bank API accepted file pending asynchronous acknowledgment.",
                        statusCode,
                        IsRetryable: false,
                        _timeProvider.GetUtcNow());
                }

                return new OdfiTransmissionResponse(
                    OdfiTransmissionOutcome.Accepted,
                    referenceId,
                    ackCode ?? "ACK",
                    "Bank API accepted the submitted ACH file.",
                    statusCode,
                    IsRetryable: false,
                    _timeProvider.GetUtcNow());
            }

            if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                || statusCode >= 500)
            {
                return new OdfiTransmissionResponse(
                    OdfiTransmissionOutcome.TransientFailure,
                    referenceId,
                    ackCode,
                    $"Bank API returned transient HTTP {statusCode}.",
                    statusCode,
                    IsRetryable: true,
                    _timeProvider.GetUtcNow());
            }

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                return new OdfiTransmissionResponse(
                    OdfiTransmissionOutcome.Rejected,
                    referenceId,
                    ackCode ?? "REJ",
                    $"Bank API rejected the ACH file with HTTP {statusCode}.",
                    statusCode,
                    IsRetryable: false,
                    _timeProvider.GetUtcNow());
            }

            return new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.PermanentFailure,
                referenceId,
                ackCode,
                $"Bank API returned non-retryable HTTP {statusCode}.",
                statusCode,
                IsRetryable: false,
                _timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            LogBankApiTransportError(_logger, request.FileId, request.TransmissionId, ex.GetType().Name);
            return new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.TransientFailure,
                null,
                null,
                $"Bank API transport error ({ex.GetType().Name}).",
                HttpStatusCode: null,
                IsRetryable: true,
                nowUtc);
        }
    }

    public async Task<OdfiAcknowledgmentResponse> PollAcknowledgmentAsync(
        OdfiAcknowledgmentPollRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (string.IsNullOrWhiteSpace(request.OdfiReferenceId))
        {
            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Unavailable,
                null,
                null,
                "ODFI reference ID is missing.",
                nowUtc);
        }

        string path = _options.AcknowledgmentPathTemplate.Replace(
            "{referenceId}",
            Uri.EscapeDataString(request.OdfiReferenceId.Trim()),
            StringComparison.Ordinal);

        Uri targetUri = BuildValidatedUri(path);
        using HttpRequestMessage httpRequest = new(HttpMethod.Get, targetUri);
        ApplyAuthentication(httpRequest);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Pending,
                    request.OdfiReferenceId,
                    null,
                    "Acknowledgment is not yet available.",
                    _timeProvider.GetUtcNow());
            }

            if (!response.IsSuccessStatusCode)
            {
                LogBankApiAckPollNonSuccess(_logger, request.TransmissionId, (int)response.StatusCode);
                return new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Pending,
                    request.OdfiReferenceId,
                    null,
                    $"Acknowledgment poll returned HTTP {(int)response.StatusCode}.",
                    _timeProvider.GetUtcNow());
            }

            BankApiPayload? payload = await TryReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
            string statusText = payload?.Status?.Trim().ToUpperInvariant() ?? string.Empty;
            string? ackCode = payload?.AcknowledgmentCode ?? payload?.Code;

            return statusText switch
            {
                "ACKNOWLEDGED" or "ACCEPTED" or "ACK" => new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Acknowledged,
                    payload?.ReferenceId ?? payload?.OdfiReferenceId ?? request.OdfiReferenceId,
                    ackCode ?? "ACK",
                    "Bank API confirmed acknowledgment.",
                    _timeProvider.GetUtcNow()),

                "REJECTED" or "FAILED" or "REJ" => new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Rejected,
                    payload?.ReferenceId ?? payload?.OdfiReferenceId ?? request.OdfiReferenceId,
                    ackCode ?? "REJ",
                    "Bank API reported rejection.",
                    _timeProvider.GetUtcNow()),

                _ => new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Pending,
                    request.OdfiReferenceId,
                    ackCode,
                    "Acknowledgment is still pending.",
                    _timeProvider.GetUtcNow())
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            LogBankApiAckPollError(_logger, request.TransmissionId, ex.GetType().Name);
            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Pending,
                request.OdfiReferenceId,
                null,
                $"Acknowledgment poll transport error ({ex.GetType().Name}).",
                _timeProvider.GetUtcNow());
        }
    }

    private Uri BuildValidatedUri(string relativePath)
    {
        if (!Uri.TryCreate(_options.BaseUri?.Trim(), UriKind.Absolute, out Uri? baseUri))
        {
            throw new InvalidOperationException("AchTransmission:BankApi:BaseUri must be a valid absolute URI.");
        }

        Uri resolved = new(baseUri, relativePath.Trim());
        if (!AchTransmissionStartupValidator.IsAllowedBankApiUri(resolved))
        {
            throw new InvalidOperationException("Bank API endpoint URI must use HTTPS (HTTP allowed only for localhost/loopback).");
        }

        return resolved;
    }

    private void ApplyAuthentication(HttpRequestMessage request)
    {
        if (!string.IsNullOrWhiteSpace(_options.BearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.BearerToken.Trim());
        }

        if (!string.IsNullOrWhiteSpace(_options.ApiKeyHeaderName) && !string.IsNullOrWhiteSpace(_options.ApiKeyValue))
        {
            request.Headers.TryAddWithoutValidation(_options.ApiKeyHeaderName.Trim(), _options.ApiKeyValue.Trim());
        }
    }

    private static async Task<BankApiPayload?> TryReadPayloadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength == 0)
        {
            return null;
        }

        string? mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer
                .DeserializeAsync<BankApiPayload>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bank API ODFI transmit completed (fileId={FileId}, transmissionId={TransmissionId}, statusCode={StatusCode}).")]
    private static partial void LogBankApiTransmitCompleted(ILogger logger, Guid fileId, Guid transmissionId, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bank API ODFI transmit error (fileId={FileId}, transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogBankApiTransportError(ILogger logger, Guid fileId, Guid transmissionId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bank API acknowledgment poll returned non-success (transmissionId={TransmissionId}, statusCode={StatusCode}).")]
    private static partial void LogBankApiAckPollNonSuccess(ILogger logger, Guid transmissionId, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bank API acknowledgment poll error (transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogBankApiAckPollError(ILogger logger, Guid transmissionId, string exceptionType);

    private sealed record BankApiPayload(
        string? ReferenceId,
        string? OdfiReferenceId,
        string? Status,
        string? AcknowledgmentCode,
        string? Code);
}
