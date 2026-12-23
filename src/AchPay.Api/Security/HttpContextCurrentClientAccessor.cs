using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Security;

namespace AchPay.Api.Security;

public sealed class HttpContextCurrentClientAccessor : ICurrentClientAccessor
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextCurrentClientAccessor(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
    }

    public string GetRequiredClientId()
    {
        if (!TryGetClientId(out string clientId))
        {
            throw new ClientIdentityException("Client identity claim is missing or invalid.");
        }

        return clientId;
    }

    public bool TryGetClientId(out string clientId)
    {
        return ClientClaimsHelper.TryExtractValidClientId(_httpContextAccessor.HttpContext?.User, out clientId);
    }

    public bool IsAdmin()
    {
        return ClientClaimsHelper.HasAdminPrivilege(_httpContextAccessor.HttpContext?.User);
    }
}
