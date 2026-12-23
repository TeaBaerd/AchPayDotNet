using System.Security.Claims;
using AchPay.Abstractions.Security;

namespace AchPay.Api.Security;

internal static class ClientClaimsHelper
{
    private static readonly string[] ScopeClaimTypes = ["scope", "scp"];
    private static readonly string[] RoleClaimTypes = ["role", "roles", ClaimTypes.Role];

    public static bool TryExtractValidClientId(ClaimsPrincipal? principal, out string clientId)
    {
        clientId = string.Empty;

        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        string? raw = principal.FindFirst(SecurityConstants.ClientIdClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > SecurityConstants.MaxClientIdLength)
        {
            return false;
        }

        clientId = raw;
        return true;
    }

    public static bool HasAdminPrivilege(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        foreach (string claimType in ScopeClaimTypes)
        {
            foreach (Claim claim in principal.FindAll(claimType))
            {
                string[] scopes = claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (scopes.Contains(SecurityConstants.AdminScope, StringComparer.Ordinal))
                {
                    return true;
                }
            }
        }

        foreach (string claimType in RoleClaimTypes)
        {
            foreach (Claim claim in principal.FindAll(claimType))
            {
                if (string.Equals(claim.Value, SecurityConstants.AdminScope, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
