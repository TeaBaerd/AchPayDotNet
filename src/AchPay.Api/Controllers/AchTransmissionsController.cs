using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Security;
using AchPay.Abstractions.Transmissions;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-transmissions")]
public sealed class AchTransmissionsController : ControllerBase
{
    private readonly IAchTransmissionService _transmissionService;
    private readonly ICurrentClientAccessor _currentClientAccessor;
    private readonly IAuthorizationService _authorizationService;

    public AchTransmissionsController(
        IAchTransmissionService transmissionService,
        ICurrentClientAccessor currentClientAccessor,
        IAuthorizationService authorizationService)
    {
        _transmissionService = transmissionService ?? throw new ArgumentNullException(nameof(transmissionService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
    }

    [HttpPost("dispatch")]
    [ProducesResponseType<DispatchAchTransmissionsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DispatchAchTransmissionsResponse>> Dispatch(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DispatchAchTransmissionsRequest? request,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool allClients = request?.AllClients ?? false;
        bool isAdmin = false;

        if (allClients)
        {
            AuthorizationResult authResult = await _authorizationService
                .AuthorizeAsync(User, resource: null, SecurityConstants.AdminPolicy);
            if (!authResult.Succeeded)
            {
                return Forbid();
            }

            isAdmin = true;
        }
        else
        {
            isAdmin = _currentClientAccessor.IsAdmin();
        }

        DispatchAchTransmissionsInput input = new(
            allClients,
            request?.AchFileHeaderTemplateId,
            request?.MaxFiles);

        AchDispatchExecutionResult result = await _transmissionService.DispatchAsync(
            input,
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(new DispatchAchTransmissionsResponse(
            MapDispatchRunResponse(result.Run),
            result.Transmissions.Select(MapTransmissionResponse).ToArray()));
    }

    [HttpPost("files/{fileId:guid}/transmit")]
    [ProducesResponseType<AchFileTransmissionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AchFileTransmissionResponse>> TransmitFile(
        Guid fileId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchFileTransmissionRecord result = await _transmissionService.TransmitFileAsync(fileId, clientId, cancellationToken);
        return Ok(MapTransmissionResponse(result));
    }

    [HttpPost("files/{fileId:guid}/retry")]
    [ProducesResponseType<AchFileTransmissionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AchFileTransmissionResponse>> RetryFile(
        Guid fileId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchFileTransmissionRecord result = await _transmissionService.RetryFileAsync(fileId, clientId, cancellationToken);
        return Ok(MapTransmissionResponse(result));
    }

    [HttpPost("{transmissionId:guid}/acknowledge")]
    [ProducesResponseType<AchFileTransmissionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchFileTransmissionResponse>> Acknowledge(
        Guid transmissionId,
        [FromBody] AcknowledgeAchTransmissionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();

        AchFileTransmissionRecord result = await _transmissionService.AcknowledgeTransmissionAsync(
            transmissionId,
            new AcknowledgeAchTransmissionInput(
                request.Accepted,
                request.OdfiReferenceId,
                request.AcknowledgmentCode,
                request.Reason),
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(MapTransmissionResponse(result));
    }

    [HttpPost("{transmissionId:guid}/poll-acknowledgment")]
    [ProducesResponseType<AchFileTransmissionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AchFileTransmissionResponse>> PollAcknowledgment(
        Guid transmissionId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        AchFileTransmissionRecord result = await _transmissionService.PollAcknowledgmentAsync(
            transmissionId,
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(MapTransmissionResponse(result));
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchFileTransmissionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchFileTransmissionResponse>>> ListTransmissions(
        [FromQuery] Guid? achGeneratedFileId,
        [FromQuery] Guid? achDispatchRunId,
        [FromQuery] string? status,
        [FromQuery] string? transportType,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchTransmissionListFilter filter = new(
            achGeneratedFileId,
            achDispatchRunId,
            ParseOptionalTransmissionStatus(status),
            ParseOptionalTransportType(transportType));

        PagedResult<AchFileTransmissionRecord> page = await _transmissionService.ListTransmissionsAsync(
            clientId,
            isAdmin,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchFileTransmissionResponse>(
            page.Items.Select(MapTransmissionResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("{transmissionId:guid}")]
    [ProducesResponseType<AchFileTransmissionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchFileTransmissionResponse>> GetTransmissionById(
        Guid transmissionId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        AchFileTransmissionRecord record = await _transmissionService.GetTransmissionByIdAsync(
            transmissionId,
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(MapTransmissionResponse(record));
    }

    [HttpGet("archives")]
    [ProducesResponseType<PagedResponse<AchTransmittedFileArchiveResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchTransmittedFileArchiveResponse>>> ListArchives(
        [FromQuery] Guid? achGeneratedFileId,
        [FromQuery] Guid? achFileTransmissionId,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        PagedResult<AchTransmittedFileArchiveRecord> page = await _transmissionService.ListArchivesAsync(
            clientId,
            isAdmin,
            new AchTransmittedFileArchiveListFilter(achGeneratedFileId, achFileTransmissionId),
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchTransmittedFileArchiveResponse>(
            page.Items.Select(MapArchiveResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("archives/{archiveId:guid}")]
    [ProducesResponseType<AchTransmittedFileArchiveResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchTransmittedFileArchiveResponse>> GetArchiveById(
        Guid archiveId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        AchTransmittedFileArchiveRecord record = await _transmissionService.GetArchiveByIdAsync(
            archiveId,
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(MapArchiveResponse(record));
    }

    [HttpGet("dispatch-runs")]
    [ProducesResponseType<PagedResponse<AchDispatchRunResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchDispatchRunResponse>>> ListDispatchRuns(
        [FromQuery] string? runType,
        [FromQuery] string? status,
        [FromQuery] bool allClients,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = false;

        if (allClients)
        {
            AuthorizationResult authResult = await _authorizationService
                .AuthorizeAsync(User, resource: null, SecurityConstants.AdminPolicy);
            if (!authResult.Succeeded)
            {
                return Forbid();
            }

            isAdmin = true;
        }
        else
        {
            isAdmin = _currentClientAccessor.IsAdmin();
        }

        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);
        AchDispatchRunListFilter filter = new(
            ParseOptionalRunType(runType),
            ParseOptionalRunStatus(status));

        PagedResult<AchDispatchRunRecord> page = await _transmissionService.ListDispatchRunsAsync(
            clientId,
            allClients,
            isAdmin,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchDispatchRunResponse>(
            page.Items.Select(MapDispatchRunResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("dispatch-runs/{dispatchRunId:guid}")]
    [ProducesResponseType<AchDispatchRunResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchDispatchRunResponse>> GetDispatchRunById(
        Guid dispatchRunId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        bool isAdmin = _currentClientAccessor.IsAdmin();
        AchDispatchRunRecord record = await _transmissionService.GetDispatchRunByIdAsync(
            dispatchRunId,
            clientId,
            isAdmin,
            cancellationToken);

        return Ok(MapDispatchRunResponse(record));
    }

    private static AchTransmissionStatus? ParseOptionalTransmissionStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "IN_PROGRESS" => AchTransmissionStatus.InProgress,
            "PENDING_ACK" => AchTransmissionStatus.PendingAck,
            "ACKNOWLEDGED" => AchTransmissionStatus.Acknowledged,
            "REJECTED" => AchTransmissionStatus.Rejected,
            "RETRY_SCHEDULED" => AchTransmissionStatus.RetryScheduled,
            "FAILED" => AchTransmissionStatus.Failed,
            _ => throw new BusinessRuleViolationException(
                "Invalid transmission filter.",
                [new BusinessRuleViolation("status", "INVALID_TRANSMISSION_STATUS", "Status must be one of: IN_PROGRESS, PENDING_ACK, ACKNOWLEDGED, REJECTED, RETRY_SCHEDULED, FAILED.")])
        };
    }

    private static string? ParseOptionalTransportType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, AchTransmissionConstants.TransportLocalMock, StringComparison.OrdinalIgnoreCase))
        {
            return AchTransmissionConstants.TransportLocalMock;
        }

        if (string.Equals(trimmed, AchTransmissionConstants.TransportBankApi, StringComparison.OrdinalIgnoreCase))
        {
            return AchTransmissionConstants.TransportBankApi;
        }

        if (string.Equals(trimmed, AchTransmissionConstants.TransportSftp, StringComparison.OrdinalIgnoreCase))
        {
            return AchTransmissionConstants.TransportSftp;
        }

        throw new BusinessRuleViolationException(
            "Invalid transmission filter.",
            [new BusinessRuleViolation("transportType", "INVALID_TRANSPORT_TYPE", "transportType must be one of: LocalMock, BankApi, Sftp.")]);
    }

    private static AchDispatchRunType? ParseOptionalRunType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "MANUAL" => AchDispatchRunType.Manual,
            "SCHEDULED_SAME_DAY" => AchDispatchRunType.ScheduledSameDay,
            "SCHEDULED_STANDARD" => AchDispatchRunType.ScheduledStandard,
            "RETRY_SWEEP" => AchDispatchRunType.RetrySweep,
            "ACK_POLL_SWEEP" => AchDispatchRunType.AckPollSweep,
            "RECOVERY_SWEEP" => AchDispatchRunType.RecoverySweep,
            _ => throw new BusinessRuleViolationException(
                "Invalid dispatch run filter.",
                [new BusinessRuleViolation("runType", "INVALID_DISPATCH_RUN_TYPE", "runType must be one of: MANUAL, SCHEDULED_SAME_DAY, SCHEDULED_STANDARD, RETRY_SWEEP, ACK_POLL_SWEEP, RECOVERY_SWEEP.")])
        };
    }

    private static AchDispatchRunStatus? ParseOptionalRunStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "IN_PROGRESS" => AchDispatchRunStatus.InProgress,
            "COMPLETED" => AchDispatchRunStatus.Completed,
            "COMPLETED_WITH_ERRORS" => AchDispatchRunStatus.CompletedWithErrors,
            "SKIPPED_LOCK_UNAVAILABLE" => AchDispatchRunStatus.SkippedLockUnavailable,
            "FAILED" => AchDispatchRunStatus.Failed,
            _ => throw new BusinessRuleViolationException(
                "Invalid dispatch run filter.",
                [new BusinessRuleViolation("status", "INVALID_DISPATCH_RUN_STATUS", "Status must be one of: IN_PROGRESS, COMPLETED, COMPLETED_WITH_ERRORS, SKIPPED_LOCK_UNAVAILABLE, FAILED.")])
        };
    }

    private static AchFileTransmissionResponse MapTransmissionResponse(AchFileTransmissionRecord record)
    {
        return new AchFileTransmissionResponse(
            record.Id,
            record.AchGeneratedFileId,
            record.AchDispatchRunId,
            record.AttemptNumber,
            record.MaxAttempts,
            record.TransportType,
            FormatTransmissionStatus(record.Status),
            record.OdfiReferenceId,
            record.AcknowledgmentCode,
            record.HttpStatusCode,
            record.ErrorCode,
            record.ErrorMessage,
            record.StartedAtUtc,
            record.CompletedAtUtc,
            record.AcknowledgedAtUtc,
            record.NextRetryAtUtc,
            record.LastAckPolledAtUtc,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }

    private static AchTransmittedFileArchiveResponse MapArchiveResponse(AchTransmittedFileArchiveRecord record)
    {
        return new AchTransmittedFileArchiveResponse(
            record.Id,
            record.AchGeneratedFileId,
            record.AchFileTransmissionId,
            record.FileName,
            record.TransportType,
            record.StorageProvider,
            record.StorageReference,
            record.EncryptionKeyVersion,
            record.ContentSha256,
            record.ContentByteLength,
            record.ArchivedAtUtc,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }

    private static AchDispatchRunResponse MapDispatchRunResponse(AchDispatchRunRecord record)
    {
        return new AchDispatchRunResponse(
            record.Id,
            FormatRunType(record.RunType),
            record.Scope,
            record.TargetClientId,
            record.CutoffWindowKey,
            FormatRunStatus(record.Status),
            record.LockOwnerId,
            record.StartedAtUtc,
            record.CompletedAtUtc,
            record.FilesAttempted,
            record.FilesTransmitted,
            record.FilesAcknowledged,
            record.FilesRetryScheduled,
            record.FilesFailed,
            record.ErrorMessage,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }

    private static string FormatTransmissionStatus(AchTransmissionStatus status)
    {
        return status switch
        {
            AchTransmissionStatus.InProgress => "IN_PROGRESS",
            AchTransmissionStatus.PendingAck => "PENDING_ACK",
            AchTransmissionStatus.Acknowledged => "ACKNOWLEDGED",
            AchTransmissionStatus.Rejected => "REJECTED",
            AchTransmissionStatus.RetryScheduled => "RETRY_SCHEDULED",
            AchTransmissionStatus.Failed => "FAILED",
            _ => throw new InvalidOperationException("Unsupported transmission status.")
        };
    }

    private static string FormatRunType(AchDispatchRunType runType)
    {
        return runType switch
        {
            AchDispatchRunType.Manual => "MANUAL",
            AchDispatchRunType.ScheduledSameDay => "SCHEDULED_SAME_DAY",
            AchDispatchRunType.ScheduledStandard => "SCHEDULED_STANDARD",
            AchDispatchRunType.RetrySweep => "RETRY_SWEEP",
            AchDispatchRunType.AckPollSweep => "ACK_POLL_SWEEP",
            AchDispatchRunType.RecoverySweep => "RECOVERY_SWEEP",
            _ => throw new InvalidOperationException("Unsupported dispatch run type.")
        };
    }

    private static string FormatRunStatus(AchDispatchRunStatus status)
    {
        return status switch
        {
            AchDispatchRunStatus.InProgress => "IN_PROGRESS",
            AchDispatchRunStatus.Completed => "COMPLETED",
            AchDispatchRunStatus.CompletedWithErrors => "COMPLETED_WITH_ERRORS",
            AchDispatchRunStatus.SkippedLockUnavailable => "SKIPPED_LOCK_UNAVAILABLE",
            AchDispatchRunStatus.Failed => "FAILED",
            _ => throw new InvalidOperationException("Unsupported dispatch run status.")
        };
    }
}
