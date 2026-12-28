using System.Security.Cryptography;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Api.Tests.Fakes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace AchPay.Api.Tests;

public sealed class AchPayWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _overrides;

    public AchPayWebApplicationFactory()
        : this(null)
    {
    }

    private AchPayWebApplicationFactory(Dictionary<string, string?>? overrides)
    {
        _overrides = overrides ?? new Dictionary<string, string?>(StringComparer.Ordinal);
    }

    public static AchPayWebApplicationFactory WithOverrides(Dictionary<string, string?> overrides)
    {
        return new AchPayWebApplicationFactory(overrides);
    }

    public TestJwtTokenIssuer TokenIssuer { get; } = new();

    public CapturingLoggerProvider LogCapture { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        Dictionary<string, string?> configValues = new(StringComparer.Ordinal)
        {
            ["Encryption:ActiveKeyVersion"] = "v1",
            ["Encryption:Keys"] = $"v1:{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}",
            ["Authentication:JwtBearer:Authority"] = "",
            ["Authentication:JwtBearer:Audience"] = TokenIssuer.Audience,
            ["Authentication:JwtBearer:RequireHttpsMetadata"] = "false",
            ["RateLimiting:PermitLimit"] = "100",
            ["RateLimiting:WindowSeconds"] = "60",
            ["RequestLimits:MaxRequestBodySizeBytes"] = "1048576"
        };

        foreach (KeyValuePair<string, string?> pair in _overrides)
        {
            configValues[pair.Key] = pair.Value;
        }

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            configBuilder.AddInMemoryCollection(configValues);
        });

        builder.ConfigureLogging(logging =>
        {
            logging.AddProvider(LogCapture);
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(TestProbeController).Assembly);
            services.RemoveAll<IAccountTokenRepository>();
            services.RemoveAll<IAchFileHeaderTemplateRepository>();
            services.RemoveAll<IAchBatchHeaderTemplateRepository>();
            services.RemoveAll<IAchPaymentRepository>();
            services.RemoveAll<IAchVelocityLimitRepository>();
            services.AddSingleton<IAccountTokenRepository, InMemoryAccountTokenRepository>();
            services.AddSingleton<IAchFileHeaderTemplateRepository, InMemoryAchFileHeaderTemplateRepository>();
            services.AddSingleton<IAchBatchHeaderTemplateRepository, InMemoryAchBatchHeaderTemplateRepository>();
            services.AddSingleton<IAchVelocityLimitRepository, InMemoryAchVelocityLimitRepository>();
            services.AddSingleton<IAchPaymentRepository, InMemoryAchPaymentRepository>();

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.RequireHttpsMetadata = false;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = TokenIssuer.SecurityKey,
                    ValidateIssuer = true,
                    ValidIssuer = TokenIssuer.Issuer,
                    ValidateAudience = true,
                    ValidAudience = TokenIssuer.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
            });
        });
    }
}
