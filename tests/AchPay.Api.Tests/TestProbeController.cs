using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Tests;

public sealed record TestProbePayload(string AccountNumber, decimal Amount);

[ApiController]
[Route("api/_test")]
public sealed class TestProbeController : ControllerBase
{
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public TestProbeController(ICurrentClientAccessor currentClientAccessor)
    {
        _currentClientAccessor = currentClientAccessor;
    }

    [HttpGet("protected")]
    public ActionResult<object> Protected()
    {
        return Ok(new
        {
            clientId = _currentClientAccessor.GetRequiredClientId(),
            isAdmin = _currentClientAccessor.IsAdmin()
        });
    }

    [HttpGet("admin")]
    [Authorize(Policy = SecurityConstants.AdminPolicy)]
    public ActionResult<object> AdminOnly()
    {
        return Ok(new
        {
            clientId = _currentClientAccessor.GetRequiredClientId(),
            isAdmin = _currentClientAccessor.IsAdmin()
        });
    }

    [HttpPost("echo")]
    public ActionResult<object> Echo([FromBody] TestProbePayload payload)
    {
        return Ok(new { received = payload.AccountNumber.Length });
    }

    [HttpGet("error/{kind}")]
#pragma warning disable CA1822 // MVC controller actions must be instance methods
    public IActionResult ThrowError(string kind)
#pragma warning restore CA1822
    {
        throw kind switch
        {
            "not-found" => new ResourceNotFoundException("Hidden internal id"),
            "conflict" => new DomainConflictException("Idempotency key already used."),
            "rule" => new BusinessRuleViolationException(
                "Business rules failed.",
                [new BusinessRuleViolation("secCode", "UNSUPPORTED_SEC", "IAT is not supported.")]),
            "crypto" => new AeadEncryptionException("SUPER_SECRET_KEY_MATERIAL"),
            "unhandled" => new InvalidOperationException("RAW_ACCOUNT_9876543210123456"),
            "client-id" => new ClientIdentityException("bad-client-value"),
            _ => new InvalidOperationException("Unknown probe")
        };
    }
}
