namespace AchPay.Abstractions.Security;

public interface ICurrentClientAccessor
{
    string GetRequiredClientId();

    bool TryGetClientId(out string clientId);

    bool IsAdmin();
}
