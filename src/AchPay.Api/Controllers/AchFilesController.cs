using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Security;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-files")]
public sealed class AchFilesController : ControllerBase
{
    private readonly IAchFileGenerationService _fileService;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchFilesController(
        IAchFileGenerationService fileService,
        ICurrentClientAccessor currentClientAccessor)
    {
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpPost("generate")]
    [ProducesResponseType<GenerateAchFilesResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<GenerateAchFilesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<GenerateAchFilesResponse>> Generate(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] GenerateAchFilesRequest? request,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        GenerateAchFilesInput input = request is null
            ? new GenerateAchFilesInput()
            : new GenerateAchFilesInput(
                request.AchFileHeaderTemplateId,
                request.EffectiveEntryDate,
                request.SameDay);

        GenerateAchFilesResult result = await _fileService.GenerateAsync(input, clientId, cancellationToken);

        GenerateAchFilesResponse response = new(
            result.GeneratedFiles.Select(MapFileDetailResponse).ToArray(),
            result.SkippedPayments
                .Select(static s => new SkippedAchPaymentResponse(
                    s.PaymentId,
                    s.Violations.Select(static v => new AchValidationIssueResponse(v.Field, v.Code, v.Message)).ToArray()))
                .ToArray(),
            result.Warnings
                .Select(static w => new AchPaymentValidationWarningResponse(
                    w.PaymentId,
                    w.Warnings.Select(static v => new AchValidationIssueResponse(v.Field, v.Code, v.Message)).ToArray()))
                .ToArray(),
            result.TotalPaymentsIncluded,
            result.TotalSkippedPayments,
            result.GeneratedAtUtc);

        return response.GeneratedFiles.Count > 0
            ? StatusCode(StatusCodes.Status201Created, response)
            : Ok(response);
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchGeneratedFileResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchGeneratedFileResponse>>> List(
        [FromQuery] string? status,
        [FromQuery] Guid? achFileHeaderTemplateId,
        [FromQuery] DateOnly? fileCreationDateFrom,
        [FromQuery] DateOnly? fileCreationDateTo,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchFileListFilter filter = new(
            ParseOptionalStatus(status),
            achFileHeaderTemplateId,
            fileCreationDateFrom,
            fileCreationDateTo);

        PagedResult<AchGeneratedFileRecord> page = await _fileService.ListFilesAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        IReadOnlyList<AchGeneratedFileResponse> items = page.Items.Select(MapFileResponse).ToArray();
        return Ok(new PagedResponse<AchGeneratedFileResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    [HttpGet("{fileId:guid}")]
    [ProducesResponseType<AchGeneratedFileDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchGeneratedFileDetailResponse>> GetById(
        Guid fileId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchGeneratedFileDetailRecord detail = await _fileService.GetFileByIdAsync(fileId, clientId, cancellationToken);
        return Ok(MapFileDetailResponse(detail));
    }

    [HttpGet("{fileId:guid}/trace-mappings")]
    [ProducesResponseType<PagedResponse<AchFileTraceMappingResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchFileTraceMappingResponse>>> ListTraceMappings(
        Guid fileId,
        [FromQuery] Guid? achBatchId,
        [FromQuery] int? batchNumber,
        [FromQuery] string? traceNumber,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchFileTraceMappingListFilter filter = new(achBatchId, batchNumber, traceNumber);
        PagedResult<AchFileTraceMappingRecord> page = await _fileService.ListTraceMappingsAsync(
            fileId,
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        IReadOnlyList<AchFileTraceMappingResponse> items = page.Items.Select(MapTraceMappingResponse).ToArray();
        return Ok(new PagedResponse<AchFileTraceMappingResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    private static AchFileStatus? ParseOptionalStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "GENERATED" => AchFileStatus.Generated,
            "TRANSMITTING" => AchFileStatus.Transmitting,
            "TRANSMITTED" => AchFileStatus.Transmitted,
            "ACKNOWLEDGED" => AchFileStatus.Acknowledged,
            "FAILED" => AchFileStatus.Failed,
            _ => throw new BusinessRuleViolationException(
                "Invalid file filter.",
                [
                    new BusinessRuleViolation(
                        "status",
                        "INVALID_FILE_STATUS",
                        "Status must be one of: GENERATED, TRANSMITTING, TRANSMITTED, ACKNOWLEDGED, FAILED.")
                ])
        };
    }

    private static AchGeneratedFileDetailResponse MapFileDetailResponse(AchGeneratedFileDetailRecord detail)
    {
        return new AchGeneratedFileDetailResponse(
            MapFileResponse(detail.File),
            detail.Batches.Select(AchBatchesController.MapBatchResponse).ToArray());
    }

    private static AchGeneratedFileResponse MapFileResponse(AchGeneratedFileRecord record)
    {
        return new AchGeneratedFileResponse(
            record.Id,
            record.AchFileHeaderTemplateId,
            record.FileName,
            record.ImmediateDestination,
            record.ImmediateOrigin,
            record.ImmediateDestinationName,
            record.ImmediateOriginName,
            record.ReferenceCode,
            record.FileCreationDate,
            record.FileCreationTime,
            record.FileIdModifier,
            record.BatchCount,
            record.BlockCount,
            record.EntryAddendaCount,
            record.EntryHash,
            record.TotalDebitCents,
            record.TotalCreditCents,
            record.TotalLineCount,
            FormatFileStatus(record.Status),
            record.StorageProvider,
            record.StorageReference,
            record.EncryptionKeyVersion,
            record.ContentSha256,
            record.ContentByteLength,
            record.GeneratedAtUtc,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }

    private static AchFileTraceMappingResponse MapTraceMappingResponse(AchFileTraceMappingRecord record)
    {
        return new AchFileTraceMappingResponse(
            record.Id,
            record.AchGeneratedFileId,
            record.AchBatchId,
            record.AchPaymentId,
            record.TraceNumber,
            record.BatchNumber,
            record.EntrySequenceNumber,
            record.TransactionCode,
            record.Direction == AchPaymentDirection.Debit ? "DEBIT" : "CREDIT",
            record.AmountCents,
            record.EffectiveEntryDate,
            record.AddendaCount,
            record.CreatedAtUtc,
            record.CreatedBy);
    }

    private static string FormatFileStatus(AchFileStatus status)
    {
        return status switch
        {
            AchFileStatus.Generated => "GENERATED",
            AchFileStatus.Transmitting => "TRANSMITTING",
            AchFileStatus.Transmitted => "TRANSMITTED",
            AchFileStatus.Acknowledged => "ACKNOWLEDGED",
            AchFileStatus.Failed => "FAILED",
            _ => throw new InvalidOperationException("Unsupported ACH file status.")
        };
    }
}
