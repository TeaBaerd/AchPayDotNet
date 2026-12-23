using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Abstractions.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.EndToEnd.Tests;

public sealed class FoundationEndToEndTests
{
    [Fact]
    public async Task ApplicationBoots_ServesStatusAndHealth_AndEncryptsViaUnifiedService()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["Encryption:ActiveKeyVersion"] = "v1",
                        ["Encryption:Keys"] = $"v1:{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}",
                        ["Authentication:JwtBearer:Authority"] = "",
                        ["Authentication:JwtBearer:RequireHttpsMetadata"] = "false"
                    });
                });
            });

        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage statusResponse = await client.GetAsync(new Uri("/api/status", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        JsonElement statusJson = await statusResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", statusJson.GetProperty("status").GetString());
        Assert.Equal("achpay-api", statusJson.GetProperty("service").GetString());
        Assert.Equal(TimeSpan.Zero, statusJson.GetProperty("timestampUtc").GetDateTimeOffset().Offset);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/live", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode);

        IAeadEncryptionService crypto = factory.Services.GetRequiredService<IAeadEncryptionService>();
        AeadContext context = new(AeadDomains.AchAccountToken, Guid.NewGuid().ToString("D"));
        const string accountNumber = "000123456789";

        EncryptedPayload encrypted = await crypto.EncryptStringAsync(accountNumber, context);
        string decrypted = await crypto.DecryptStringAsync(encrypted, context);
        Assert.Equal(accountNumber, decrypted);
    }
}
