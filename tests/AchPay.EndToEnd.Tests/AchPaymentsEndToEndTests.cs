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
public sealed class AchPaymentsEndToEndTests
{
    [Fact]
    public async Task EndToEnd_SqlServerBacked_PaymentOriginationIdempotencyCancelAndPiiFreeOutbox()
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

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-pay"));

        // 1. Seed account token and header templates.
        const string rawAccountNumber = "0045678901234";
        const string routingNumber = "021000021";

        using HttpResponseMessage tokenResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(rawAccountNumber, routingNumber, "CHECKING", "E2E Holder")]));
        Assert.Equal(HttpStatusCode.Created, tokenResp.StatusCode);
        using JsonDocument tokenDoc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync());
        Guid tokenId = tokenDoc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();

        using HttpResponseMessage fileResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "E2E01"));
        Assert.Equal(HttpStatusCode.Created, fileResp.StatusCode);
        AchFileHeaderTemplateResponse? fileTemplate = await fileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileTemplate);

        using HttpResponseMessage batchResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileTemplate.Id, "200", "E2E CORP", null, "0001234567", "CTX", "PAYROLL", null, "00123456"));
        Assert.Equal(HttpStatusCode.Created, batchResp.StatusCode);
        AchBatchHeaderTemplateResponse? batchTemplate = await batchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(batchTemplate);

        AchCalendarScheduleResponse? schedule = await client.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);

        // 2. Originate payment with addenda -> 201 Created.
        CreateAchPaymentRequest paymentReq = new(
            "e2e-pay-001",
            batchTemplate.Id,
            tokenId,
            "DEBIT",
            "LIVE",
            42500L,
            SameDay: false,
            schedule.EarliestStandardEffectiveDate,
            "INV-99",
            "E2E Holder",
            null,
            [
                new CreateAchPaymentAddendaRequest(null, null, "Invoice line 1"),
                new CreateAchPaymentAddendaRequest(null, "05", "Invoice line 2")
            ]);

        using HttpResponseMessage createResp = await client.PostAsJsonAsync(new Uri("/api/ach-payments", UriKind.Relative), paymentReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        AchPaymentResponse? created = await createResp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(created);
        Assert.Equal("27", created.TransactionCode);
        Assert.Equal(2, created.Addenda.Count);

        // 3. Replay identical payload -> 200 OK; mismatched -> 409 Conflict.
        using HttpResponseMessage replayResp = await client.PostAsJsonAsync(new Uri("/api/ach-payments", UriKind.Relative), paymentReq);
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        AchPaymentResponse? replayed = await replayResp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(replayed);
        Assert.Equal(created.Id, replayed.Id);

        using HttpResponseMessage conflictResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            paymentReq with { AmountCents = 999L });
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

        // 4. List, Get, Cancel, second Cancel -> 409, History.
        using HttpResponseMessage listResp = await client.GetAsync(new Uri("/api/ach-payments?status=PENDING&pageSize=10", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        using HttpResponseMessage cancelResp = await client.PostAsJsonAsync(
            new Uri($"/api/ach-payments/{created.Id}/cancel", UriKind.Relative),
            new CancelAchPaymentRequest("Customer canceled"));
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        using HttpResponseMessage secondCancel = await client.PostAsJsonAsync(
            new Uri($"/api/ach-payments/{created.Id}/cancel", UriKind.Relative),
            new CancelAchPaymentRequest("Duplicate cancel"));
        Assert.Equal(HttpStatusCode.Conflict, secondCancel.StatusCode);

        using HttpResponseMessage historyResp = await client.GetAsync(new Uri($"/api/ach-payments/{created.Id}/history", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        AchPaymentHistoryResponse? history = await historyResp.Content.ReadFromJsonAsync<AchPaymentHistoryResponse>();
        Assert.NotNull(history);
        Assert.Equal(2, history.Items.Count);
        Assert.Equal("PENDING", history.Items[0].ToStatus);
        Assert.Equal("CANCELED", history.Items[1].ToStatus);

        // 5. Inspect SQL Server dbo.AchOutboxEvent directly: both events committed and PII-free.
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using SqlCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT [EventType], [PayloadJson] FROM [dbo].[AchOutboxEvent] WHERE [AggregateId] = @id ORDER BY [CreatedAt] ASC;";
        cmd.Parameters.AddWithValue("@id", created.Id);

        List<(string EventType, string Payload)> events = [];
        await using SqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            events.Add((reader.GetString(0), reader.GetString(1)));
        }

        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.EventType == "PAYMENT_SUBMITTED");
        Assert.Contains(events, e => e.EventType == "PAYMENT_CANCELED");
        Assert.All(events, e =>
        {
            Assert.DoesNotContain(rawAccountNumber, e.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain(routingNumber, e.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain(tokenId.ToString("D"), e.Payload, StringComparison.OrdinalIgnoreCase);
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
