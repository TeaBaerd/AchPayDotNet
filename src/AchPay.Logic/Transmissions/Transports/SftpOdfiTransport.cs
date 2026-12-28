using System.Net.Sockets;
using System.Security.Cryptography;
using AchPay.Abstractions.Transmissions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;

namespace AchPay.Logic.Transmissions.Transports;

internal sealed partial class SftpOdfiTransport : IOdfiTransport
{
    private readonly ISftpSessionFactory _sessionFactory;
    private readonly SftpOdfiOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SftpOdfiTransport> _logger;

    public SftpOdfiTransport(
        ISftpSessionFactory sessionFactory,
        IOptions<AchTransmissionOptions> options,
        TimeProvider timeProvider,
        ILogger<SftpOdfiTransport> logger)
    {
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Sftp ?? new SftpOdfiOptions();
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string TransportName => AchTransmissionConstants.TransportSftp;

    public bool SupportsAcknowledgmentPolling => !string.IsNullOrWhiteSpace(_options.RemoteAckDirectory);

    public async Task<OdfiTransmissionResponse> TransmitAsync(
        OdfiTransmissionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (!IsValidFileName(request.FileName))
        {
            return new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.PermanentFailure,
                null,
                null,
                "ACH file name failed SFTP path safety validation.",
                HttpStatusCode: null,
                IsRetryable: false,
                nowUtc);
        }

        string remoteDir = NormalizeRemoteDirectory(_options.RemoteUploadDirectory);
        string tempPath = $"{remoteDir}/.{request.FileName}.{request.TransmissionId:N}.tmp";
        string finalPath = $"{remoteDir}/{request.FileName}";

        try
        {
            await using ISftpSession session = await _sessionFactory.ConnectAsync(cancellationToken).ConfigureAwait(false);
            bool uploadedTemp = false;
            try
            {
                byte[] payloadBuffer = request.PlaintextNachaBytes.ToArray();
                try
                {
                    using MemoryStream payloadStream = new(payloadBuffer, writable: false);
                    await session.UploadFileAsync(payloadStream, tempPath, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(payloadBuffer);
                }
                uploadedTemp = true;
                await session.RenameFileAsync(tempPath, finalPath, cancellationToken).ConfigureAwait(false);

                LogSftpUploadSucceeded(_logger, request.FileId, request.TransmissionId);
                return new OdfiTransmissionResponse(
                    OdfiTransmissionOutcome.PendingAcknowledgment,
                    finalPath,
                    "PENDING",
                    "Uploaded atomically via SFTP (.tmp + rename).",
                    HttpStatusCode: null,
                    IsRetryable: false,
                    _timeProvider.GetUtcNow());
            }
            catch
            {
                if (uploadedTemp)
                {
                    await TryCleanupTempFileAsync(session, tempPath, request.TransmissionId).ConfigureAwait(false);
                }

                throw;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SshAuthenticationException)
        {
            LogSftpPermanentFailure(_logger, request.FileId, request.TransmissionId, nameof(SshAuthenticationException));
            return new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.PermanentFailure,
                null,
                null,
                "SFTP authentication failed.",
                HttpStatusCode: null,
                IsRetryable: false,
                _timeProvider.GetUtcNow());
        }
        catch (SshConnectionException ex)
        {
            bool isHostKeyFailure = ex.DisconnectReason == DisconnectReason.HostKeyNotVerifiable;
            LogSftpFailure(_logger, request.FileId, request.TransmissionId, nameof(SshConnectionException), isHostKeyFailure);
            return new OdfiTransmissionResponse(
                isHostKeyFailure ? OdfiTransmissionOutcome.PermanentFailure : OdfiTransmissionOutcome.TransientFailure,
                null,
                null,
                isHostKeyFailure ? "SFTP host key verification failed." : "SFTP connection error.",
                HttpStatusCode: null,
                IsRetryable: !isHostKeyFailure,
                _timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or SshException)
        {
            LogSftpFailure(_logger, request.FileId, request.TransmissionId, ex.GetType().Name, isPermanent: false);
            return new OdfiTransmissionResponse(
                OdfiTransmissionOutcome.TransientFailure,
                null,
                null,
                $"SFTP transport error ({ex.GetType().Name}).",
                HttpStatusCode: null,
                IsRetryable: true,
                _timeProvider.GetUtcNow());
        }
    }

    public async Task<OdfiAcknowledgmentResponse> PollAcknowledgmentAsync(
        OdfiAcknowledgmentPollRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (string.IsNullOrWhiteSpace(_options.RemoteAckDirectory))
        {
            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Unavailable,
                request.OdfiReferenceId,
                null,
                "SFTP acknowledgment directory is not configured.",
                nowUtc);
        }

        if (!IsValidFileName(request.FileName))
        {
            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Unavailable,
                request.OdfiReferenceId,
                null,
                "ACH file name failed SFTP path safety validation.",
                nowUtc);
        }

        string ackDir = NormalizeRemoteDirectory(_options.RemoteAckDirectory);
        string ackPath = $"{ackDir}/{request.FileName}.ack";
        string rejPath = $"{ackDir}/{request.FileName}.rej";

        try
        {
            await using ISftpSession session = await _sessionFactory.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (await session.ExistsAsync(rejPath, cancellationToken).ConfigureAwait(false))
            {
                return new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Rejected,
                    request.OdfiReferenceId,
                    "REJ",
                    "SFTP rejection marker detected.",
                    _timeProvider.GetUtcNow());
            }

            if (await session.ExistsAsync(ackPath, cancellationToken).ConfigureAwait(false))
            {
                return new OdfiAcknowledgmentResponse(
                    OdfiAcknowledgmentStatus.Acknowledged,
                    request.OdfiReferenceId,
                    "ACK",
                    "SFTP acknowledgment marker detected.",
                    _timeProvider.GetUtcNow());
            }

            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Pending,
                request.OdfiReferenceId,
                null,
                "No SFTP acknowledgment marker found yet.",
                _timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or SshException)
        {
            LogSftpAckPollError(_logger, request.TransmissionId, ex.GetType().Name);
            return new OdfiAcknowledgmentResponse(
                OdfiAcknowledgmentStatus.Pending,
                request.OdfiReferenceId,
                null,
                $"SFTP acknowledgment poll error ({ex.GetType().Name}).",
                _timeProvider.GetUtcNow());
        }
    }

    private async Task TryCleanupTempFileAsync(ISftpSession session, string tempPath, Guid transmissionId)
    {
        try
        {
            await session.DeleteFileIfExistsAsync(tempPath, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or SshException)
        {
            LogSftpTempCleanupError(_logger, transmissionId, ex.GetType().Name);
        }
    }

    private static string NormalizeRemoteDirectory(string directory)
    {
        string trimmed = directory.Trim().TrimEnd('/');
        return string.IsNullOrEmpty(trimmed) ? "/" : trimmed;
    }

    private static bool IsValidFileName(string fileName)
    {
        return !string.IsNullOrWhiteSpace(fileName)
            && !fileName.Contains('/', StringComparison.Ordinal)
            && !fileName.Contains('\\', StringComparison.Ordinal)
            && !fileName.Contains("..", StringComparison.Ordinal)
            && !fileName.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SFTP ODFI upload completed atomically (fileId={FileId}, transmissionId={TransmissionId}).")]
    private static partial void LogSftpUploadSucceeded(ILogger logger, Guid fileId, Guid transmissionId);

    [LoggerMessage(Level = LogLevel.Error, Message = "SFTP ODFI permanent failure (fileId={FileId}, transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogSftpPermanentFailure(ILogger logger, Guid fileId, Guid transmissionId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SFTP ODFI failure (fileId={FileId}, transmissionId={TransmissionId}, exceptionType={ExceptionType}, permanent={IsPermanent}).")]
    private static partial void LogSftpFailure(ILogger logger, Guid fileId, Guid transmissionId, string exceptionType, bool isPermanent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SFTP acknowledgment poll error (transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogSftpAckPollError(ILogger logger, Guid transmissionId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete temporary SFTP upload (transmissionId={TransmissionId}, exceptionType={ExceptionType}).")]
    private static partial void LogSftpTempCleanupError(ILogger logger, Guid transmissionId, string exceptionType);
}
