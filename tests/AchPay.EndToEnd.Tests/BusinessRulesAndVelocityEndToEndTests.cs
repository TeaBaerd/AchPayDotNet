using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;

namespace AchPay.EndToEnd.Tests;

[Trait("Category", "SqlServer")]
public sealed class BusinessRulesAndVelocityEndToEndTests
{
    [Fact]
    public async Task EndToEnd_SqlServerBacked_CalendarVelocityBurstDuplicateFlagAndValidation()
    {
        await using MsSqlContainer container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();

        string connectionString = container.GetConnectionString();
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        SymmetricSecurityKey signingKey = new(RandomNumberGenerator.GetBytes(32));

        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["Persistence:ConnectionString"] = connectionString,
                    ["Persistence:ApplyMigrationsOnStartup"] = "true",
                    ["Persistence:EnableRetryOnFailure"] = "false",
                    ["Encryption:ActiveKeyVersion"] = "v1",
                    ["Encryption:Keys"] = $"v1:{keyV1}",
                    ["Authentication:JwtBearer:Authority"] = "",
                    ["Authentication:JwtBearer:Audience"] = "achpay-e2e-v22",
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
                        ValidAudience = "achpay-e2e-v22",
                        ValidateLifetime = true
                    };
                });
            });
        });

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v22"));

        // 1. Calendar schedule & holidays.
        AchCalendarScheduleResponse? schedule = await client.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);
        DateOnly effDate = schedule.EarliestStandardEffectiveDate;

        // 2. Seed token + templates.
        const string rawAccountNumber = "00998877665544";
        const string routingNumber = "021000021";

        using HttpResponseMessage tokResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(rawAccountNumber, routingNumber, "CHECKING", "E2E User")]));
        using JsonDocument tokDoc = JsonDocument.Parse(await tokResp.Content.ReadAsStringAsync());
        Guid tokenId = tokDoc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();

        using HttpResponseMessage fileResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "V2201"));
        AchFileHeaderTemplateResponse? fileTpl = await fileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileTpl);

        using HttpResponseMessage batchResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTpl.Id, "200", "E2E CORP", null, "0001234567", "PPD", "PAYROLL", null, "00123456"));
        AchBatchHeaderTemplateResponse? batchTpl = await batchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(batchTpl);

        // 3. Configure tight velocity limit: daily cap 2000 cents, duplicate action FLAG.
        using HttpResponseMessage putLim = await client.PutAsJsonAsync(
            new Uri("/api/ach-velocity-limits", UriKind.Relative),
            new UpsertAchVelocityLimitRequest(1000, 2000, 2000, 1000, 2000, 2000, 10, 24, "FLAG"));
        Assert.Equal(HttpStatusCode.OK, putLim.StatusCode);

        // 4. Concurrent HTTP burst of 6 identical 1000-cent debits -> exactly 2 succeed (1 unflagged, 1 FLAGGED_DUPLICATE), 4 fail with 422.
        Task<HttpResponseMessage>[] burst = Enumerable.Range(0, 6)
            .Select(i => client.PostAsJsonAsync(
                new Uri("/api/ach-payments", UriKind.Relative),
                new CreateAchPaymentRequest($"burst-{i}", batchTpl.Id, tokenId, "DEBIT", "LIVE", 1000L, false, effDate, null, "E2E User", null, null)))
            .ToArray();

        HttpResponseMessage[] responses = await Task.WhenAll(burst);
        try
        {
            List<AchPaymentResponse> created = [];
            int velocityRejected = 0;
            foreach (HttpResponseMessage resp in responses)
            {
                if (resp.StatusCode == HttpStatusCode.Created)
                {
                    AchPaymentResponse? body = await resp.Content.ReadFromJsonAsync<AchPaymentResponse>();
                    Assert.NotNull(body);
                    created.Add(body);
                }
                else
                {
                    Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
                    Assert.Contains("VELOCITY_DAILY_DEBIT_LIMIT_EXCEEDED", await resp.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                    velocityRejected++;
                }
            }

            Assert.Equal(2, created.Count);
            Assert.Equal(4, velocityRejected);
            Assert.Single(created, p => p.DuplicateFlag is null);
            AchPaymentResponse flagged = Assert.Single(created, p => string.Equals(p.DuplicateFlag, "FLAGGED_DUPLICATE", StringComparison.Ordinal));

            // 5. Validate endpoint reports valid=true with FLAGGED_DUPLICATE warning.
            using HttpResponseMessage valResp = await client.PostAsync(new Uri($"/api/ach-payments/{flagged.Id}/validate", UriKind.Relative), null);
            Assert.Equal(HttpStatusCode.OK, valResp.StatusCode);
            AchPaymentValidationResponse? valBody = await valResp.Content.ReadFromJsonAsync<AchPaymentValidationResponse>();
            Assert.NotNull(valBody);
            Assert.True(valBody.Valid);
            Assert.Contains(valBody.Warnings, w => w.Code == "FLAGGED_DUPLICATE");

            // 6. Outbox payload for flagged payment carries duplicateFlag and zero PII.
            await using SqlConnection conn = new(connectionString);
            await conn.OpenAsync();
            await using SqlCommand cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT [PayloadJson] FROM [dbo].[AchOutboxEvent] WHERE [AggregateId] = @id;";
            cmd.Parameters.AddWithValue("@id", flagged.Id);
            string payload = Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.Contains("FLAGGED_DUPLICATE", payload, StringComparison.Ordinal);
            Assert.DoesNotContain(rawAccountNumber, payload, StringComparison.Ordinal);
            Assert.DoesNotContain(routingNumber, payload, StringComparison.Ordinal);
            Assert.DoesNotContain(tokenId.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);

            // 7. Delete custom velocity limit reverts to default.
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(new Uri("/api/ach-velocity-limits", UriKind.Relative))).StatusCode);
            AchVelocityLimitResponse? reverted = await client.GetFromJsonAsync<AchVelocityLimitResponse>(new Uri("/api/ach-velocity-limits", UriKind.Relative));
            Assert.NotNull(reverted);
            Assert.False(reverted.IsCustom);
        }
        finally
        {
            foreach (HttpResponseMessage resp in responses)
            {
                resp.Dispose();
            }
        }
    }

    private static string IssueJwt(SymmetricSecurityKey signingKey, string clientId)
    {
        SigningCredentials creds = new(signingKey, SecurityAlgorithms.HmacSha256);
        DateTime now = DateTime.UtcNow;
        JwtSecurityToken token = new(
            issuer: "achpay-e2e-issuer",
            audience: "achpay-e2e-v22",
            claims: [new Claim("clientId", clientId)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(30),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
