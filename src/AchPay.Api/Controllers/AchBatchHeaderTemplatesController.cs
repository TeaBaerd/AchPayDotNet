using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Security;
using AchPay.Abstractions.Templates;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-batch-header-templates")]
public sealed class AchBatchHeaderTemplatesController : ControllerBase
{
    private readonly IAchBatchHeaderTemplateService _service;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchBatchHeaderTemplatesController(
        IAchBatchHeaderTemplateService service,
        ICurrentClientAccessor currentClientAccessor)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpPost]
    [ProducesResponseType<AchBatchHeaderTemplateResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchBatchHeaderTemplateResponse>> Create(
        [FromBody] CreateAchBatchHeaderTemplateRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchBatchHeaderTemplateRecord created = await _service.CreateAsync(
            new CreateAchBatchHeaderTemplateInput(
                request.AchFileHeaderTemplateId,
                request.ServiceClassCode,
                request.CompanyName,
                request.CompanyDiscretionaryData,
                request.CompanyIdentification,
                request.StandardEntryClassCode,
                request.CompanyEntryDescription,
                request.CompanyDescriptiveDate,
                request.OriginatingDfiIdentification),
            clientId,
            cancellationToken);

        AchBatchHeaderTemplateResponse response = MapResponse(created);
        return CreatedAtAction(nameof(GetById), new { templateId = response.Id }, response);
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchBatchHeaderTemplateResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchBatchHeaderTemplateResponse>>> List(
        [FromQuery] Guid? achFileHeaderTemplateId,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        PagedResult<AchBatchHeaderTemplateRecord> page = await _service.ListAsync(
            clientId,
            achFileHeaderTemplateId,
            pageRequest,
            cancellationToken);

        IReadOnlyList<AchBatchHeaderTemplateResponse> items = page.Items.Select(MapResponse).ToArray();
        return Ok(new PagedResponse<AchBatchHeaderTemplateResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    [HttpGet("{templateId:guid}")]
    [ProducesResponseType<AchBatchHeaderTemplateResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchBatchHeaderTemplateResponse>> GetById(
        Guid templateId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchBatchHeaderTemplateRecord record = await _service.GetByIdAsync(templateId, clientId, cancellationToken);
        return Ok(MapResponse(record));
    }

    [HttpDelete("{templateId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        Guid templateId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        await _service.SoftDeleteAsync(templateId, clientId, cancellationToken);
        return NoContent();
    }

    private static AchBatchHeaderTemplateResponse MapResponse(AchBatchHeaderTemplateRecord record)
    {
        return new AchBatchHeaderTemplateResponse(
            record.Id,
            record.AchFileHeaderTemplateId,
            record.ServiceClassCode,
            record.CompanyName,
            record.CompanyDiscretionaryData,
            record.CompanyIdentification,
            record.StandardEntryClassCode,
            record.CompanyEntryDescription,
            record.CompanyDescriptiveDate,
            record.OriginatingDfiIdentification,
            record.CreatedAtUtc,
            record.CreatedBy);
    }
}
