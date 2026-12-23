using Microsoft.AspNetCore.Authorization;

namespace AchPay.Api.Security;

public sealed class AdminPrivilegeAuthorizationHandler : AuthorizationHandler<AdminPrivilegeRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AdminPrivilegeRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (ClientClaimsHelper.HasAdminPrivilege(context.User))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
