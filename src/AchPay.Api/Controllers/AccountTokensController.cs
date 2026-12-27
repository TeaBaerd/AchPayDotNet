using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Security;
using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/account-tokens")]
public sealed class AccountTokensController : ControllerBase
{
    private readonly IAccountTokenService _accountTokenService;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AccountTokensController(
        IAccountTokenService accountTokenService,
        ICurrentClientAccessor currentClientAccessor)
    {
        _accountTokenService = accountTokenService ?? throw new ArgumentNullException(nameof(accountTokenService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpPost]
    [ProducesResponseType<CreateAccountTokensResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<CreateAccountTokensResponse>> CreateBulk(
        [FromBody] CreateAccountTokensRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        IReadOnlyList<CreateAccountTokenInput> inputs = request.Accounts
            .Select(static item => new CreateAccountTokenInput(
                item.AccountNumber,
                item.RoutingNumber,
                item.AccountType,
                item.AccountHolderName))
            .ToArray();

        IReadOnlyList<Guid> tokenIds = await _accountTokenService
            .CreateBulkAsync(inputs, clientId, cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new CreateAccountTokensResponse(tokenIds));
    }

    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DeleteBulk(
        [FromBody] DeleteAccountTokensRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        await _accountTokenService.SoftDeleteBulkAsync(request.AccountTokenIds, clientId, cancellationToken);
        return NoContent();
    }

    [HttpPost("search")]
    [ProducesResponseType<AccountTokenSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AccountTokenSummaryResponse>> Search(
        [FromBody] SearchAccountTokenRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AccountTokenSummary summary = await _accountTokenService
            .SearchAsync(request.AccountTokenId, clientId, cancellationToken);

        string accountType = summary.AccountType switch
        {
            AccountType.Checking => "CHECKING",
            AccountType.Savings => "SAVINGS",
            _ => throw new InvalidOperationException("Unsupported account type.")
        };

        return Ok(new AccountTokenSummaryResponse(
            summary.AccountNumberLastFour,
            summary.RoutingNumber,
            accountType,
            summary.AccountHolderName));
    }
}
