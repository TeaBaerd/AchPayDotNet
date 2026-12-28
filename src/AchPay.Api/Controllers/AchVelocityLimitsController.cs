using AchPay.Abstractions.Security;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-velocity-limits")]
public sealed class AchVelocityLimitsController : ControllerBase
{
    private readonly IAchVelocityLimitService _velocityLimitService;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchVelocityLimitsController(
        IAchVelocityLimitService velocityLimitService,
        ICurrentClientAccessor currentClientAccessor)
    {
        _velocityLimitService = velocityLimitService ?? throw new ArgumentNullException(nameof(velocityLimitService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpGet]
    [ProducesResponseType<AchVelocityLimitResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AchVelocityLimitResponse>> Get(CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchVelocityLimitRecord record = await _velocityLimitService.GetEffectiveAsync(clientId, cancellationToken);
        return Ok(MapResponse(record));
    }

    [HttpPut]
    [ProducesResponseType<AchVelocityLimitResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchVelocityLimitResponse>> Upsert(
        [FromBody] UpsertAchVelocityLimitRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchVelocityLimitRecord updated = await _velocityLimitService.UpsertAsync(
            new UpsertAchVelocityLimitInput(
                request.MaxSingleDebitCents,
                request.MaxBatchDebitCents,
                request.MaxDailyDebitCents,
                request.MaxSingleCreditCents,
                request.MaxBatchCreditCents,
                request.MaxDailyCreditCents,
                request.MaxDailyPaymentCount,
                request.DuplicateWindowHours,
                request.DuplicateAction),
            clientId,
            cancellationToken);

        return Ok(MapResponse(updated));
    }

    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        await _velocityLimitService.DeleteAsync(clientId, cancellationToken);
        return NoContent();
    }

    private static AchVelocityLimitResponse MapResponse(AchVelocityLimitRecord record)
    {
        string duplicateAction = record.DuplicateAction switch
        {
            DuplicatePaymentAction.Reject => "REJECT",
            DuplicatePaymentAction.Flag => "FLAG",
            _ => throw new InvalidOperationException("Unsupported duplicate payment action.")
        };

        return new AchVelocityLimitResponse(
            record.Id,
            record.ClientId,
            record.IsCustom,
            record.MaxSingleDebitCents,
            record.MaxBatchDebitCents,
            record.MaxDailyDebitCents,
            record.MaxSingleCreditCents,
            record.MaxBatchCreditCents,
            record.MaxDailyCreditCents,
            record.MaxDailyPaymentCount,
            record.DuplicateWindowHours,
            duplicateAction,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy);
    }
}
