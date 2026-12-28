using System.Globalization;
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
public sealed class AchInboundReconciliationEndToEndTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task EndToEnd_SqlServerBacked_SettlementLateReturnNocEncryptionHoldsAndZeroPii()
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
                    ["FileStorage:Provider"] = "SqlServer",
                    ["AchTransmission:Transport"] = "LocalMock",
                    ["AchTransmission:LocalMock:Mode"] = "Accept",
                    ["AchTransmission:EnableBackgroundSchedulers"] = "false",
                    ["Authentication:JwtBearer:Authority"] = "",
                    ["Authentication:JwtBearer:Audience"] = "achpay-e2e-v25",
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
                        ValidAudience = "achpay-e2e-v25",
                        ValidateLifetime = true
                    };
                });
            });
        });

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v25"));

        const string originalAcct = "8877665544332";
        const string correctedAcct = "1122998877665";
        const string malformedSecret = "SENSITIVE-BAD-ACCT-9900";

        AchCalendarScheduleResponse? schedule = await client.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        DateOnly effDate = schedule!.EarliestStandardEffectiveDate;

        // Seed account token, headers, and two debit payments -> generate -> transmit.
        using HttpResponseMessage tokResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(originalAcct, "021000021", "CHECKING", "E2E User")]));
        tokResp.EnsureSuccessStatusCode();
        Guid tokenId = (await tokResp.Content.ReadFromJsonAsync<CreateAccountTokensResponse>())!.AccountTokenIds[0];

        using HttpResponseMessage fileTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "E2E25"));
        fileTplResp.EnsureSuccessStatusCode();
        AchFileHeaderTemplateResponse? fileTpl = await fileTplResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();

        using HttpResponseMessage batchTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTpl!.Id, "200", "ORIG CORP", null, "1234567890", "PPD", "PAYROLL", null, "00123456"));
        batchTplResp.EnsureSuccessStatusCode();
        AchBatchHeaderTemplateResponse? batchTpl = await batchTplResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();

        using HttpResponseMessage p1Resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"e2e1-{Guid.NewGuid():N}", batchTpl!.Id, tokenId, "DEBIT", "LIVE", 5000L, false, effDate, null, "E2E Debit One", null, null));
        p1Resp.EnsureSuccessStatusCode();
        Guid p1Id = (await p1Resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!.Id;

        using HttpResponseMessage p2Resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"e2e2-{Guid.NewGuid():N}", batchTpl.Id, tokenId, "DEBIT", "LIVE", 8000L, false, effDate, null, "E2E Debit Two", null, null));
        p2Resp.EnsureSuccessStatusCode();
        Guid p2Id = (await p2Resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!.Id;

        using HttpResponseMessage genResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id));
        genResp.EnsureSuccessStatusCode();
        AchGeneratedFileDetailResponse genFile = Assert.Single((await genResp.Content.ReadFromJsonAsync<GenerateAchFilesResponse>())!.GeneratedFiles);

        using HttpResponseMessage txResp = await client.PostAsync(
            new Uri($"/api/ach-transmissions/files/{genFile.File.Id}/transmit", UriKind.Relative),
            null);
        txResp.EnsureSuccessStatusCode();

        AchPaymentResponse p1 = (await client.GetFromJsonAsync<AchPaymentResponse>(new Uri($"/api/ach-payments/{p1Id}", UriKind.Relative)))!;
        AchPaymentResponse p2 = (await client.GetFromJsonAsync<AchPaymentResponse>(new Uri($"/api/ach-payments/{p2Id}", UriKind.Relative)))!;

        // 1. Ingest inbound settlement file for both payments -> batch rolls up to SETTLED.
        string settlementRaw = BuildSettlementNacha(p1.TraceNumber!, p1.AmountCents, p2.TraceNumber!, p2.AmountCents);
        using HttpResponseMessage settleResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("settlement.ach", settlementRaw));
        Assert.Equal(HttpStatusCode.Created, settleResp.StatusCode);
        IngestAchInboundFileResponse? settleBody = await settleResp.Content.ReadFromJsonAsync<IngestAchInboundFileResponse>();
        Assert.Contains(genFile.Batches[0].Id, settleBody!.SettledBatchIds);

        // 2. Late R10 return on settled p1 + R02 return on settled p2.
        string retRaw = BuildReturnNacha("R10", p1.TraceNumber!, "021000020001111", p1.AmountCents, "R02", p2.TraceNumber!, "021000020002222", p2.AmountCents);
        using HttpResponseMessage retResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("returns.ach", retRaw));
        Assert.Equal(HttpStatusCode.Created, retResp.StatusCode);
        IngestAchInboundFileResponse? retBody = await retResp.Content.ReadFromJsonAsync<IngestAchInboundFileResponse>();
        Assert.Equal(2, retBody!.HoldsCreatedCount);

        // Return rates breach all three NACHA thresholds (50% unauth, 50% admin, 100% overall).
        AchReturnRatesResponse? rates = await client.GetFromJsonAsync<AchReturnRatesResponse>(
            new Uri("/api/ach-inbound/return-rates", UriKind.Relative));
        Assert.True(rates!.UnauthorizedThresholdExceeded);
        Assert.True(rates.AdministrativeThresholdExceeded);
        Assert.True(rates.OverallThresholdExceeded);

        // 3. Ingest COR C03 NOC -> encrypted at rest, masked over REST, apply updates & re-encrypts token.
        string nocRaw = BuildNocNacha("C03", p1.TraceNumber!, "021000020003333", $"021000021   {correctedAcct,-17}");
        using HttpResponseMessage nocResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("noc.ach", nocRaw));
        Assert.Equal(HttpStatusCode.Created, nocResp.StatusCode);
        string nocJson = await nocResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(correctedAcct, nocJson, StringComparison.Ordinal);
        AchNotificationOfChangeResponse noc = Assert.Single(JsonSerializer.Deserialize<IngestAchInboundFileResponse>(nocJson, WebJsonOptions)!.Nocs);

        // Verify raw ciphertext in SQL Server does NOT contain plaintext account number.
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();

        await using (SqlCommand nocCipherCmd = conn.CreateCommand())
        {
            nocCipherCmd.CommandText = "SELECT [CorrectedDataEncrypted] FROM [dbo].[AchNotificationOfChange] WHERE [Id] = @id;";
            nocCipherCmd.Parameters.AddWithValue("@id", noc.Id);
            string ciphertext = Convert.ToString(await nocCipherCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.NotEmpty(ciphertext);
            Assert.DoesNotContain(correctedAcct, ciphertext, StringComparison.Ordinal);
        }

        // Apply NOC -> updates token & auto-releases NOC_CORRECTION_REQUIRED hold.
        using HttpResponseMessage applyResp = await client.PostAsJsonAsync(
            new Uri($"/api/ach-inbound/nocs/{noc.Id}/apply", UriKind.Relative),
            new ApplyAchNocRequest("Applied C03"));
        Assert.Equal(HttpStatusCode.OK, applyResp.StatusCode);
        Assert.True((await applyResp.Content.ReadFromJsonAsync<ApplyAchNocResponse>())!.AccountTokenUpdated);

        using HttpResponseMessage searchResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        AccountTokenSummaryResponse? tokSummary = await searchResp.Content.ReadFromJsonAsync<AccountTokenSummaryResponse>();
        Assert.Equal("7665", tokSummary!.AccountNumberLastFour);

        // 4. Malformed file -> 422, sanitized FAILED row in SQL Server, zero PII in response/DB/outbox.
        using HttpResponseMessage badResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("malformed.ach", $"CORRUPT-{malformedSecret}-LINE"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badResp.StatusCode);
        Assert.DoesNotContain(malformedSecret, await badResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        await using (SqlCommand failedCmd = conn.CreateCommand())
        {
            failedCmd.CommandText = "SELECT [ErrorMessage] FROM [dbo].[AchInboundFile] WHERE [Status] = N'FAILED';";
            string errorMsg = Convert.ToString(await failedCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.NotEmpty(errorMsg);
            Assert.DoesNotContain(malformedSecret, errorMsg, StringComparison.Ordinal);
        }

        await using (SqlCommand outboxCmd = conn.CreateCommand())
        {
            outboxCmd.CommandText = """
                SELECT [PayloadJson] FROM [dbo].[AchOutboxEvent]
                WHERE [EventType] IN (N'PAYMENT_SETTLED', N'PAYMENT_RETURNED', N'ACCOUNT_NOC_RECEIVED');
                """;
            await using SqlDataReader reader = await outboxCmd.ExecuteReaderAsync();
            int count = 0;
            while (await reader.ReadAsync())
            {
                string payload = reader.GetString(0);
                Assert.DoesNotContain(originalAcct, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(correctedAcct, payload, StringComparison.Ordinal);
                Assert.DoesNotContain("accountTokenId", payload, StringComparison.OrdinalIgnoreCase);
                count++;
            }

            Assert.Equal(5, count);
        }
    }

    private static string BuildSettlementNacha(string trace1, long amt1, string trace2, long amt2)
    {
        const string rdfi = "02100002";
        const string hash = "0004200004";
        long total = amt1 + amt2;
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5225{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890PPD{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"627{rdfi}1{"8877665544332".PadRight(17)}{amt1:D10}{"".PadRight(15)}{"E2E ONE".PadRight(22)}  0{trace1}",
            $"627{rdfi}1{"8877665544332".PadRight(17)}{amt2:D10}{"".PadRight(15)}{"E2E TWO".PadRight(22)}  0{trace2}",
            $"8225000002{hash}{total:D12}0000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000002{hash}{total:D12}000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    private static string BuildReturnNacha(string r1, string orig1, string ret1, long amt1, string r2, string orig2, string ret2, long amt2)
    {
        const string rdfi = "02100002";
        const string hash = "0004200004";
        long total = amt1 + amt2;
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5225{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890PPD{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"626{rdfi}1{"8877665544332".PadRight(17)}{amt1:D10}{"".PadRight(15)}{"E2E ONE".PadRight(22)}  1{ret1}",
            $"799{r1}{orig1}      {rdfi}{"".PadRight(44)}{ret1}",
            $"626{rdfi}1{"8877665544332".PadRight(17)}{amt2:D10}{"".PadRight(15)}{"E2E TWO".PadRight(22)}  1{ret2}",
            $"799{r2}{orig2}      {rdfi}{"".PadRight(44)}{ret2}",
            $"8225000004{hash}{total:D12}0000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000004{hash}{total:D12}000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    private static string BuildNocNacha(string changeCode, string origTrace, string nocTrace, string corrected29)
    {
        const string rdfi = "02100002";
        const string hash = "0002100002";
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5220{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890COR{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"621{rdfi}1{"8877665544332".PadRight(17)}0000000000{"".PadRight(15)}{"E2E USER".PadRight(22)}  1{nocTrace}",
            $"798{changeCode}{origTrace}      {rdfi}{corrected29.PadRight(29)[..29]}{"".PadRight(15)}{nocTrace}",
            $"8220000002{hash}0000000000000000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000002{hash}000000000000000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    private static string IssueJwt(SymmetricSecurityKey key, string clientId)
    {
        DateTime now = DateTime.UtcNow;
        JwtSecurityToken token = new(
            issuer: "achpay-e2e-issuer",
            audience: "achpay-e2e-v25",
            claims: [new Claim("clientId", clientId)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(30),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
