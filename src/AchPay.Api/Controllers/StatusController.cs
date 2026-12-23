using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
public sealed class StatusController : ControllerBase
{
    private readonly TimeProvider _timeProvider;

    public StatusController(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    [HttpGet("/api/status")]
    [AllowAnonymous]
    [ProducesResponseType<StatusResponse>(StatusCodes.Status200OK)]
    public ActionResult<StatusResponse> GetStatus()
    {
        return Ok(new StatusResponse("ok", "achpay-api", _timeProvider.GetUtcNow()));
    }
}
