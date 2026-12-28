using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Abstractions.Files;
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
public sealed class AchFileGenerationEndToEndTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task EndToEnd_SqlServerBacked_GeneratesValid94CharEncryptedNachaFilesAndRotatesModifiers()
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
                    ["Authentication:JwtBearer:Authority"] = "",
                    ["Authentication:JwtBearer:Audience"] = "achpay-e2e-v23",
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
                        ValidAudience = "achpay-e2e-v23",
                        ValidateLifetime = true
                    };
                });
            });
        });

        using HttpClient alpha = factory.CreateClient();
        alpha.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v23-a"));
        using HttpClient beta = factory.CreateClient();
        beta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v23-b"));

        AchCalendarScheduleResponse? schedule = await alpha.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);
        DateOnly effDate = schedule.EarliestStandardEffectiveDate;

        const string acct1 = "00998877665544";
        const string acct2 = "554433221100";
        const string routing = "021000021";

        Guid token1 = await CreateTokenAsync(alpha, acct1, routing, "CHECKING", "Alice E2E");
        Guid token2 = await CreateTokenAsync(alpha, acct2, routing, "SAVINGS", "ACME CORP");
        Guid tokenToDelete = await CreateTokenAsync(alpha, "112233445566", routing, "CHECKING", "Deleted User");

        AchFileHeaderTemplateResponse fileTpl1 = await CreateFileTemplateAsync(alpha, " 021000021", "0123456789", "DEST BANK ONE", "ORIG CORP", "E23F1");
        AchFileHeaderTemplateResponse fileTpl2 = await CreateFileTemplateAsync(alpha, " 011000015", "0123456789", "DEST BANK TWO", "ORIG CORP", "E23F2");
        AchBatchHeaderTemplateResponse ppdTpl = await CreateBatchTemplateAsync(alpha, fileTpl1.Id, "200", "E2E PAYROLL", "PPD", "PAYROLL", "00123456");
        AchBatchHeaderTemplateResponse ctxTpl = await CreateBatchTemplateAsync(alpha, fileTpl1.Id, "220", "E2E VENDORS", "CTX", "INVOICES", "00123456");
        AchBatchHeaderTemplateResponse ccdTpl = await CreateBatchTemplateAsync(alpha, fileTpl2.Id, "225", "E2E DEBITS", "CCD", "COLLECT", "00654321");

        AchPaymentResponse ppdPay = await CreatePaymentAsync(alpha, ppdTpl.Id, token1, "DEBIT", 15000L, effDate, "Alice E2E", null);
        AchPaymentResponse ctxPay = await CreatePaymentAsync(
            alpha, ctxTpl.Id, token2, "CREDIT", 25000L, effDate, "ACME CORP",
            [
                new CreateAchPaymentAddendaRequest(1, "05", "CTX INV 001"),
                new CreateAchPaymentAddendaRequest(2, "05", "CTX INV 002")
            ]);
        AchPaymentResponse ccdPay = await CreatePaymentAsync(alpha, ccdTpl.Id, token1, "DEBIT", 7500L, effDate, "Alice E2E", null);
        AchPaymentResponse skippedPay = await CreatePaymentAsync(alpha, ppdTpl.Id, tokenToDelete, "DEBIT", 500L, effDate, "Deleted User", null);

        using HttpRequestMessage delTok = new(HttpMethod.Delete, new Uri("/api/account-tokens", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountTokensRequest([tokenToDelete]))
        };
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.SendAsync(delTok)).StatusCode);

        // 1. Generate 2 files (1 for fileTpl1 with PPD+CTX, 1 for fileTpl2 with CCD), skipping soft-deleted token payment.
        using HttpResponseMessage genResp = await alpha.PostAsync(new Uri("/api/ach-files/generate", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.Created, genResp.StatusCode);
        string genRaw = await genResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(acct1, genRaw, StringComparison.Ordinal);
        Assert.DoesNotContain(acct2, genRaw, StringComparison.Ordinal);

        GenerateAchFilesResponse? genBody = JsonSerializer.Deserialize<GenerateAchFilesResponse>(genRaw, WebJsonOptions);
        Assert.NotNull(genBody);
        Assert.Equal(2, genBody.GeneratedFiles.Count);
        Assert.Equal(3, genBody.TotalPaymentsIncluded);
        Assert.Equal(1, genBody.TotalSkippedPayments);
        Assert.Contains(genBody.SkippedPayments, s => s.PaymentId == skippedPay.Id);

        AchGeneratedFileDetailResponse file1Detail = Assert.Single(genBody.GeneratedFiles, f => f.File.AchFileHeaderTemplateId == fileTpl1.Id);
        Assert.Equal("A", file1Detail.File.FileIdModifier);
        Assert.Equal(2, file1Detail.Batches.Count);

        // Cross-client 404 & immutability 405
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-files/{file1Detail.File.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-batches/{file1Detail.Batches[0].Id}", UriKind.Relative))).StatusCode);
        using HttpRequestMessage putFile = new(HttpMethod.Put, new Uri($"/api/ach-files/{file1Detail.File.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.SendAsync(putFile)).StatusCode);

        // Payment history shows PENDING -> BATCHED -> FILE_GENERATED
        AchPaymentHistoryResponse? hist = await alpha.GetFromJsonAsync<AchPaymentHistoryResponse>(
            new Uri($"/api/ach-payments/{ppdPay.Id}/history", UriKind.Relative));
        Assert.NotNull(hist);
        Assert.Equal(["PENDING", "BATCHED", "FILE_GENERATED"], hist.Items.Select(static h => h.ToStatus).ToArray());

        // 2. Direct SQL verification: ciphertext only in AchGeneratedFileContent & zero PII in AchOutboxEvent
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();

        await using (SqlCommand cipherCmd = conn.CreateCommand())
        {
            cipherCmd.CommandText = "SELECT [Ciphertext] FROM [dbo].[AchGeneratedFileContent] WHERE [FileId] = @fileId;";
            cipherCmd.Parameters.AddWithValue("@fileId", file1Detail.File.Id);
            string ciphertext = Convert.ToString(await cipherCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.NotEmpty(ciphertext);
            Assert.DoesNotContain(acct1, ciphertext, StringComparison.Ordinal);
            Assert.DoesNotContain(acct2, ciphertext, StringComparison.Ordinal);
            Assert.DoesNotContain("E2E PAYROLL", ciphertext, StringComparison.Ordinal);
        }

        await using (SqlCommand outboxCmd = conn.CreateCommand())
        {
            outboxCmd.CommandText = """
                SELECT [PayloadJson] FROM [dbo].[AchOutboxEvent]
                WHERE [EventType] IN (N'ACH_FILE_GENERATED', N'PAYMENT_FILE_GENERATED');
                """;
            await using SqlDataReader reader = await outboxCmd.ExecuteReaderAsync();
            int count = 0;
            while (await reader.ReadAsync())
            {
                string payload = reader.GetString(0);
                Assert.DoesNotContain(acct1, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(acct2, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(routing, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(token1.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(token2.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
                count++;
            }

            Assert.Equal(5, count); // 2 ACH_FILE_GENERATED + 3 PAYMENT_FILE_GENERATED
        }

        // 3. Decrypt via IAchFileContentStore from DI and validate 94-character NACHA structure
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IAchFileContentStore contentStore = scope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            string plaintext = await contentStore.RetrievePlaintextStringAsync(
                file1Detail.File.Id,
                file1Detail.File.StorageReference,
                file1Detail.File.EncryptionKeyVersion,
                file1Detail.File.ContentSha256);

            string[] lines = plaintext.Split('\n');
            Assert.Equal(0, lines.Length % 10);
            Assert.Equal(file1Detail.File.TotalLineCount, lines.Length);
            Assert.All(lines, static line => Assert.Equal(94, line.Length));
            Assert.StartsWith("101 0210000210123456789", lines[0], StringComparison.Ordinal);
            Assert.Equal('A', lines[0][33]);

            int ppdIdx = Array.FindIndex(lines, static l => l.StartsWith("5200E2E PAYROLL", StringComparison.Ordinal));
            Assert.True(ppdIdx >= 1);
            Assert.StartsWith("627021000021", lines[ppdIdx + 1], StringComparison.Ordinal);
            Assert.Contains(acct1.PadRight(17), lines[ppdIdx + 1][12..29], StringComparison.Ordinal);

            int ctxIdx = Array.FindIndex(lines, static l => l.StartsWith("5220E2E VENDORS", StringComparison.Ordinal));
            Assert.True(ctxIdx >= 1);
            Assert.StartsWith("632021000021", lines[ctxIdx + 1], StringComparison.Ordinal);
            Assert.Equal("0002", lines[ctxIdx + 1][54..58]); // CTX addenda count
            Assert.Equal("ACME CORP".PadRight(16), lines[ctxIdx + 1][58..74]); // CTX receiving company name
            Assert.Equal("  ", lines[ctxIdx + 1][74..76]); // CTX reserved 2 spaces
            Assert.StartsWith("705CTX INV 001", lines[ctxIdx + 2], StringComparison.Ordinal);
            Assert.StartsWith("705CTX INV 002", lines[ctxIdx + 3], StringComparison.Ordinal);
            Assert.StartsWith("9000002", lines[9], StringComparison.Ordinal);
        }

        // 4. Daily FileIdModifier rotation: A -> B, soft-delete B, next file gets C
        _ = await CreatePaymentAsync(alpha, ppdTpl.Id, token1, "DEBIT", 100L, effDate, "Alice E2E", null);
        using HttpResponseMessage genB = await alpha.PostAsJsonAsync(new Uri("/api/ach-files/generate", UriKind.Relative), new GenerateAchFilesRequest(fileTpl1.Id));
        Assert.Equal(HttpStatusCode.Created, genB.StatusCode);
        GenerateAchFilesResponse? bodyB = await genB.Content.ReadFromJsonAsync<GenerateAchFilesResponse>();
        Assert.NotNull(bodyB);
        AchGeneratedFileResponse fileB = bodyB.GeneratedFiles[0].File;
        Assert.Equal("B", fileB.FileIdModifier);

        await using (SqlCommand softDeleteCmd = conn.CreateCommand())
        {
            softDeleteCmd.CommandText = "UPDATE [dbo].[AchGeneratedFile] SET [RemovedAt] = TODATETIMEOFFSET(SYSUTCDATETIME(), 0), [RemovedBy] = N'e2e' WHERE [Id] = @id;";
            softDeleteCmd.Parameters.AddWithValue("@id", fileB.Id);
            Assert.Equal(1, await softDeleteCmd.ExecuteNonQueryAsync());
        }

        _ = await CreatePaymentAsync(alpha, ppdTpl.Id, token1, "DEBIT", 101L, effDate, "Alice E2E", null);
        using HttpResponseMessage genC = await alpha.PostAsJsonAsync(new Uri("/api/ach-files/generate", UriKind.Relative), new GenerateAchFilesRequest(fileTpl1.Id));
        Assert.Equal(HttpStatusCode.Created, genC.StatusCode);
        GenerateAchFilesResponse? bodyC = await genC.Content.ReadFromJsonAsync<GenerateAchFilesResponse>();
        Assert.NotNull(bodyC);
        Assert.Equal("C", bodyC.GeneratedFiles[0].File.FileIdModifier);

        Assert.NotEqual(ctxPay.Id, ccdPay.Id);
    }

    private static async Task<Guid> CreateTokenAsync(HttpClient client, string accountNumber, string routing, string accountType, string holder)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(accountNumber, routing, accountType, holder)]));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();
    }

    private static async Task<AchFileHeaderTemplateResponse> CreateFileTemplateAsync(
        HttpClient client, string dest, string origin, string destName, string origName, string refCode)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(dest, origin, destName, origName, refCode));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>())!;
    }

    private static async Task<AchBatchHeaderTemplateResponse> CreateBatchTemplateAsync(
        HttpClient client, Guid fileTplId, string serviceClass, string companyName, string sec, string desc, string odfi8)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTplId, serviceClass, companyName, null, "0001234567", sec, desc, null, odfi8));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>())!;
    }

    private static async Task<AchPaymentResponse> CreatePaymentAsync(
        HttpClient client, Guid batchTplId, Guid tokenId, string direction, long amountCents, DateOnly effDate, string individualName,
        IReadOnlyList<CreateAchPaymentAddendaRequest>? addenda)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest(Guid.NewGuid().ToString("N"), batchTplId, tokenId, direction, "LIVE", amountCents, false, effDate, "E2E", individualName, null, addenda));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!;
    }

    private static string IssueJwt(SymmetricSecurityKey signingKey, string clientId)
    {
        SigningCredentials creds = new(signingKey, SecurityAlgorithms.HmacSha256);
        DateTime now = DateTime.UtcNow;
        JwtSecurityToken token = new(
            issuer: "achpay-e2e-issuer",
            audience: "achpay-e2e-v23",
            claims: [new Claim("clientId", clientId)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(30),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
