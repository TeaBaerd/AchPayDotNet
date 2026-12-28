using AchPay.Abstractions.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AchPay.Api.Tests;

public sealed class StartupValidationTests
{
    [Fact]
    public void InvalidKeyRingConfiguration_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Encryption:ActiveKeyVersion"] = "v1",
            ["Encryption:Keys"] = ""
        });

        Assert.Throws<AeadEncryptionException>(() => _ = factory.CreateClient());
    }

    [Fact]
    public void ProductionWithAutoMigrationsEnabled_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory baseFactory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Authentication:JwtBearer:Authority"] = "https://login.example.com",
            ["Persistence:ConnectionString"] = "Server=prod-sql;Database=AchPay;Encrypt=true;",
            ["Persistence:ApplyMigrationsOnStartup"] = "true"
        });
        using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
        });

        Assert.Throws<InvalidOperationException>(() => _ = factory.CreateClient());
    }

    [Fact]
    public void ProductionWithMissingConnectionString_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory baseFactory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Authentication:JwtBearer:Authority"] = "https://login.example.com",
            ["Persistence:ConnectionString"] = "",
            ["ConnectionStrings:AchPay"] = "",
            ["Persistence:ApplyMigrationsOnStartup"] = "false"
        });
        using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
        });

        Assert.Throws<InvalidOperationException>(() => _ = factory.CreateClient());
    }

    [Fact]
    public void InvalidCalendarConfiguration_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AchCalendar:SameDayCutoffs:0"] = "15:00",
            ["AchCalendar:SameDayCutoffs:1"] = "14:00"
        });

        Assert.Throws<InvalidOperationException>(() => _ = factory.CreateClient());
    }

    [Fact]
    public void InvalidVelocityLimitConfiguration_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AchVelocityLimits:DefaultDuplicateAction"] = "INVALID"
        });

        Assert.Throws<InvalidOperationException>(() => _ = factory.CreateClient());
    }
}
