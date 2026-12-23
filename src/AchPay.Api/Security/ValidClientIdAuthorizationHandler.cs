using Microsoft.AspNetCore.Authorization;

namespace AchPay.Api.Security;

public sealed class ValidClientIdAuthorizationHandler : AuthorizationHandler<ValidClientIdRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ValidClientIdRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (ClientClaimsHelper.TryExtractValidClientId(context.User, out _))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
