using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Security;
using AchPay.Abstractions.Templates;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-file-header-templates")]
public sealed class AchFileHeaderTemplatesController : ControllerBase
{
    private readonly IAchFileHeaderTemplateService _service;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchFileHeaderTemplatesController(
        IAchFileHeaderTemplateService service,
        ICurrentClientAccessor currentClientAccessor)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpPost]
    [ProducesResponseType<AchFileHeaderTemplateResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchFileHeaderTemplateResponse>> Create(
        [FromBody] CreateAchFileHeaderTemplateRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchFileHeaderTemplateRecord created = await _service.CreateAsync(
            new CreateAchFileHeaderTemplateInput(
                request.ImmediateDestination,
                request.ImmediateOrigin,
                request.ImmediateDestinationName,
                request.ImmediateOriginName,
                request.ReferenceCode),
            clientId,
            cancellationToken);

        AchFileHeaderTemplateResponse response = MapResponse(created);
        return CreatedAtAction(nameof(GetById), new { templateId = response.Id }, response);
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchFileHeaderTemplateResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchFileHeaderTemplateResponse>>> List(
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        PagedResult<AchFileHeaderTemplateRecord> page = await _service.ListAsync(clientId, pageRequest, cancellationToken);
        IReadOnlyList<AchFileHeaderTemplateResponse> items = page.Items.Select(MapResponse).ToArray();
        return Ok(new PagedResponse<AchFileHeaderTemplateResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    [HttpGet("{templateId:guid}")]
    [ProducesResponseType<AchFileHeaderTemplateResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchFileHeaderTemplateResponse>> GetById(
        Guid templateId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchFileHeaderTemplateRecord record = await _service.GetByIdAsync(templateId, clientId, cancellationToken);
        return Ok(MapResponse(record));
    }

    [HttpDelete("{templateId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(
        Guid templateId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        await _service.SoftDeleteAsync(templateId, clientId, cancellationToken);
        return NoContent();
    }

    private static AchFileHeaderTemplateResponse MapResponse(AchFileHeaderTemplateRecord record)
    {
        return new AchFileHeaderTemplateResponse(
            record.Id,
            record.ImmediateDestination,
            record.ImmediateOrigin,
            record.ImmediateDestinationName,
            record.ImmediateOriginName,
            record.ReferenceCode,
            record.CreatedAtUtc,
            record.CreatedBy);
    }
}
