using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using AchPay.Abstractions.Security;
using Microsoft.IdentityModel.Tokens;

namespace AchPay.Api.Tests;

public sealed class TestJwtTokenIssuer
{
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);

    public string Issuer { get; } = "https://issuer.achpay.test";

    public string Audience { get; } = "achpay-api-test";

    public SymmetricSecurityKey SecurityKey => new(_signingKey);

    public string CreateToken(
        string? clientId = "client-alpha",
        string? scope = null,
        string? role = null,
        bool includeClientIdClaim = true)
    {
        List<Claim> claims = [];
        if (includeClientIdClaim && clientId is not null)
        {
            claims.Add(new Claim(SecurityConstants.ClientIdClaimType, clientId));
        }

        if (scope is not null)
        {
            claims.Add(new Claim("scope", scope));
        }

        if (role is not null)
        {
            claims.Add(new Claim("role", role));
        }

        SigningCredentials credentials = new(SecurityKey, SecurityAlgorithms.HmacSha256);
        JwtSecurityToken token = new(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
