using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Abstractions.AccountTokens;
using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;

namespace AchPay.EndToEnd.Tests;

[Trait("Category", "SqlServer")]
public sealed class AccountTokensAndTemplatesEndToEndTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public async Task EndToEnd_SqlServerBacked_AccountTokensKeyRotationAndImmutableTemplates()
    {
        await using MsSqlContainer container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();

        string connectionString = container.GetConnectionString();
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyV2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        SymmetricSecurityKey signingKey = new(RandomNumberGenerator.GetBytes(32));

        using WebApplicationFactory<Program> factoryV1 = CreateFactory(
            connectionString,
            "v1",
            $"v1:{keyV1}",
            signingKey,
            applyMigrations: true);

        using HttpClient client = factoryV1.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e"));

        // 1. Tokenize bank account
        const string accountNumber = "0045678901234";
        using HttpResponseMessage tokenCreateResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(accountNumber, "021000021", "CHECKING", "E2E Holder")]));
        Assert.Equal(HttpStatusCode.Created, tokenCreateResp.StatusCode);

        using JsonDocument tokenDoc = JsonDocument.Parse(await tokenCreateResp.Content.ReadAsStringAsync());
        Guid tokenId = tokenDoc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();

        // 2. Projected search returns masked fields only
        using HttpResponseMessage searchResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        string searchBody = await searchResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(accountNumber, searchBody, StringComparison.Ordinal);
        AccountTokenSummaryResponse? summary = JsonSerializer.Deserialize<AccountTokenSummaryResponse>(
            searchBody,
            JsonOptions);
        Assert.NotNull(summary);
        Assert.Equal("1234", summary.AccountNumberLastFour);

        // 3. Create file and batch header templates preserving leading spaces/zeroes
        using HttpResponseMessage fileResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "E2E01"));
        Assert.Equal(HttpStatusCode.Created, fileResp.StatusCode);
        AchFileHeaderTemplateResponse? fileTemplate = await fileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileTemplate);
        Assert.Equal(" 021000021", fileTemplate.ImmediateDestination);

        using HttpResponseMessage batchResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileTemplate.Id, "200", "E2E CORP", null, "0001234567", "PPD", "PAYROLL", null, "00123456"));
        Assert.Equal(HttpStatusCode.Created, batchResp.StatusCode);
        AchBatchHeaderTemplateResponse? batchTemplate = await batchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(batchTemplate);
        Assert.Equal("0001234567", batchTemplate.CompanyIdentification);
        Assert.Equal("00123456", batchTemplate.OriginatingDfiIdentification);

        // 4. Key rotation v1 -> v2 via new host configured with v2 active
        using WebApplicationFactory<Program> factoryV2 = CreateFactory(
            connectionString,
            "v2",
            $"v1:{keyV1},v2:{keyV2}",
            signingKey,
            applyMigrations: false);

        using (IServiceScope scope = factoryV2.Services.CreateScope())
        {
            IAccountTokenService tokenService = scope.ServiceProvider.GetRequiredService<IAccountTokenService>();
            AccountTokenReEncryptionResult rotation = await tokenService.ReEncryptStaleTokensAsync(10, "e2e-rotator");
            Assert.Equal("v2", rotation.TargetKeyVersion);
            Assert.Equal(1, rotation.ReEncryptedCount);

            DecryptedAccountToken decrypted = await tokenService.ResolveDecryptedAsync(tokenId, "client-e2e");
            Assert.Equal(accountNumber, decrypted.AccountNumber);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string connectionString,
        string activeKeyVersion,
        string keys,
        SymmetricSecurityKey signingKey,
        bool applyMigrations)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["Persistence:ConnectionString"] = connectionString,
                    ["Persistence:ApplyMigrationsOnStartup"] = applyMigrations ? "true" : "false",
                    ["Persistence:EnableRetryOnFailure"] = "false",
                    ["Encryption:ActiveKeyVersion"] = activeKeyVersion,
                    ["Encryption:Keys"] = keys,
                    ["Authentication:JwtBearer:Authority"] = "",
                    ["Authentication:JwtBearer:Audience"] = "achpay-e2e",
                    ["Authentication:JwtBearer:RequireHttpsMetadata"] = "false"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.RequireHttpsMetadata = false;
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = signingKey,
                        ValidateIssuer = true,
                        ValidIssuer = "achpay-e2e-issuer",
                        ValidateAudience = true,
                        ValidAudience = "achpay-e2e",
                        ValidateLifetime = true
                    };
                });
            });
        });
    }

    private static string IssueJwt(SymmetricSecurityKey signingKey, string clientId)
    {
        SigningCredentials creds = new(signingKey, SecurityAlgorithms.HmacSha256);
        DateTime now = DateTime.UtcNow;
        JwtSecurityToken token = new(
            issuer: "achpay-e2e-issuer",
            audience: "achpay-e2e",
            claims: [new Claim("clientId", clientId)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(30),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
