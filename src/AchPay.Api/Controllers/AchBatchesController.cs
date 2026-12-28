using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Security;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-batches")]
public sealed class AchBatchesController : ControllerBase
{
    private readonly IAchFileGenerationService _fileService;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchBatchesController(
        IAchFileGenerationService fileService,
        ICurrentClientAccessor currentClientAccessor)
    {
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchBatchResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchBatchResponse>>> List(
        [FromQuery] Guid? achGeneratedFileId,
        [FromQuery] Guid? achBatchHeaderTemplateId,
        [FromQuery] string? status,
        [FromQuery] string? standardEntryClassCode,
        [FromQuery] DateOnly? effectiveEntryDateFrom,
        [FromQuery] DateOnly? effectiveEntryDateTo,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchBatchListFilter filter = new(
            achGeneratedFileId,
            achBatchHeaderTemplateId,
            ParseOptionalStatus(status),
            standardEntryClassCode,
            effectiveEntryDateFrom,
            effectiveEntryDateTo);

        PagedResult<AchBatchRecord> page = await _fileService.ListBatchesAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        IReadOnlyList<AchBatchResponse> items = page.Items.Select(MapBatchResponse).ToArray();
        return Ok(new PagedResponse<AchBatchResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    [HttpGet("{batchId:guid}")]
    [ProducesResponseType<AchBatchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchBatchResponse>> GetById(
        Guid batchId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchBatchRecord batch = await _fileService.GetBatchByIdAsync(batchId, clientId, cancellationToken);
        return Ok(MapBatchResponse(batch));
    }

    internal static AchBatchResponse MapBatchResponse(AchBatchRecord record)
    {
        return new AchBatchResponse(
            record.Id,
            record.AchGeneratedFileId,
            record.AchBatchHeaderTemplateId,
            record.BatchNumber,
            record.ServiceClassCode,
            record.CompanyName,
            record.CompanyDiscretionaryData,
            record.CompanyIdentification,
            record.StandardEntryClassCode,
            record.CompanyEntryDescription,
            record.CompanyDescriptiveDate,
            record.EffectiveEntryDate,
            record.OriginatingDfiIdentification,
            record.PaymentCount,
            record.EntryAddendaCount,
            record.EntryHash,
            record.TotalDebitCents,
            record.TotalCreditCents,
            FormatBatchStatus(record.Status),
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }

    private static AchBatchStatus? ParseOptionalStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "BATCHED" => AchBatchStatus.Batched,
            "FILE_GENERATED" => AchBatchStatus.FileGenerated,
            "TRANSMITTED" => AchBatchStatus.Transmitted,
            "SETTLED" => AchBatchStatus.Settled,
            "FAILED" => AchBatchStatus.Failed,
            _ => throw new BusinessRuleViolationException(
                "Invalid batch filter.",
                [
                    new BusinessRuleViolation(
                        "status",
                        "INVALID_BATCH_STATUS",
                        "Status must be one of: BATCHED, FILE_GENERATED, TRANSMITTED, SETTLED, FAILED.")
                ])
        };
    }

    private static string FormatBatchStatus(AchBatchStatus status)
    {
        return status switch
        {
            AchBatchStatus.Batched => "BATCHED",
            AchBatchStatus.FileGenerated => "FILE_GENERATED",
            AchBatchStatus.Transmitted => "TRANSMITTED",
            AchBatchStatus.Settled => "SETTLED",
            AchBatchStatus.Failed => "FAILED",
            _ => throw new InvalidOperationException("Unsupported ACH batch status.")
        };
    }
}
