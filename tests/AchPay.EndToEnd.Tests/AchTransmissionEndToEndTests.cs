using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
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
public sealed class AchTransmissionEndToEndTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task EndToEnd_SqlServerBacked_AdminDispatchArchivesAckRejectCascadesAndRedactsPii()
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
                    ["AchTransmission:LocalMock:Mode"] = "PendingAck",
                    ["AchTransmission:EnableBackgroundSchedulers"] = "false",
                    ["Authentication:JwtBearer:Authority"] = "",
                    ["Authentication:JwtBearer:Audience"] = "achpay-e2e-v24",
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
                        ValidAudience = "achpay-e2e-v24",
                        ValidateLifetime = true
                    };
                });
            });
        });

        using HttpClient alpha = factory.CreateClient();
        alpha.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v24-a"));
        using HttpClient beta = factory.CreateClient();
        beta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v24-b"));
        using HttpClient admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueJwt(signingKey, "client-e2e-v24-admin", scope: "achpay.admin"));

        const string acctAlpha = "88990011223344";
        const string acctBeta = "77665544332211";

        (AchGeneratedFileDetailResponse fileAlpha, AchPaymentResponse payAlpha) = await CreateGeneratedFileAsync(alpha, acctAlpha, "Alpha E2E");
        (AchGeneratedFileDetailResponse fileBeta, AchPaymentResponse payBeta) = await CreateGeneratedFileAsync(beta, acctBeta, "Beta E2E");

        // Admin dispatches both clients' generated files in one lock-protected run.
        using HttpResponseMessage dispatchResp = await admin.PostAsJsonAsync(
            new Uri("/api/ach-transmissions/dispatch", UriKind.Relative),
            new DispatchAchTransmissionsRequest(AllClients: true));
        Assert.Equal(HttpStatusCode.OK, dispatchResp.StatusCode);
        string dispatchRaw = await dispatchResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(acctAlpha, dispatchRaw, StringComparison.Ordinal);
        Assert.DoesNotContain(acctBeta, dispatchRaw, StringComparison.Ordinal);

        DispatchAchTransmissionsResponse? dispatchBody = JsonSerializer.Deserialize<DispatchAchTransmissionsResponse>(dispatchRaw, WebJsonOptions);
        Assert.NotNull(dispatchBody);
        Assert.Equal("COMPLETED", dispatchBody.Run.Status);
        Assert.Equal("ALL_CLIENTS", dispatchBody.Run.Scope);
        Assert.Equal(2, dispatchBody.Transmissions.Count);

        AchFileTransmissionResponse txAlpha = Assert.Single(dispatchBody.Transmissions, t => t.AchGeneratedFileId == fileAlpha.File.Id);
        AchFileTransmissionResponse txBeta = Assert.Single(dispatchBody.Transmissions, t => t.AchGeneratedFileId == fileBeta.File.Id);

        // Verify archive exists and decrypts via IAchFileContentStore to the exact 94-char NACHA file.
        PagedResponse<AchTransmittedFileArchiveResponse>? alphaArchives = await alpha.GetFromJsonAsync<PagedResponse<AchTransmittedFileArchiveResponse>>(
            new Uri("/api/ach-transmissions/archives", UriKind.Relative));
        AchTransmittedFileArchiveResponse archiveAlpha = Assert.Single(alphaArchives!.Items);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IAchFileContentStore contentStore = scope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            byte[] archivedBytes = await contentStore.RetrieveArchivePlaintextBytesAsync(
                archiveAlpha.Id,
                archiveAlpha.StorageReference,
                archiveAlpha.EncryptionKeyVersion,
                archiveAlpha.ContentSha256);

            string plaintext = Encoding.ASCII.GetString(archivedBytes);
            string[] lines = plaintext.Split('\n');
            Assert.Equal(0, lines.Length % 10);
            Assert.All(lines, static line => Assert.Equal(94, line.Length));
            Assert.Contains(acctAlpha, plaintext, StringComparison.Ordinal);
        }

        // Acknowledge alpha -> ACKNOWLEDGED
        using HttpResponseMessage ackResp = await alpha.PostAsJsonAsync(
            new Uri($"/api/ach-transmissions/{txAlpha.Id}/acknowledge", UriKind.Relative),
            new AcknowledgeAchTransmissionRequest(Accepted: true, txAlpha.OdfiReferenceId, "ACK", "Accepted"));
        Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);

        AchGeneratedFileDetailResponse? alphaFileAfter = await alpha.GetFromJsonAsync<AchGeneratedFileDetailResponse>(
            new Uri($"/api/ach-files/{fileAlpha.File.Id}", UriKind.Relative));
        Assert.Equal("ACKNOWLEDGED", alphaFileAfter?.File.Status);

        // Reject beta -> file, batch, payment cascade FAILED
        using HttpResponseMessage rejResp = await beta.PostAsJsonAsync(
            new Uri($"/api/ach-transmissions/{txBeta.Id}/acknowledge", UriKind.Relative),
            new AcknowledgeAchTransmissionRequest(Accepted: false, txBeta.OdfiReferenceId, "R01", "Rejected"));
        Assert.Equal(HttpStatusCode.OK, rejResp.StatusCode);

        AchGeneratedFileDetailResponse? betaFileAfter = await beta.GetFromJsonAsync<AchGeneratedFileDetailResponse>(
            new Uri($"/api/ach-files/{fileBeta.File.Id}", UriKind.Relative));
        Assert.Equal("FAILED", betaFileAfter?.File.Status);
        Assert.Equal("FAILED", betaFileAfter?.Batches[0].Status);

        AchPaymentHistoryResponse? betaHist = await beta.GetFromJsonAsync<AchPaymentHistoryResponse>(
            new Uri($"/api/ach-payments/{payBeta.Id}/history", UriKind.Relative));
        Assert.Equal(["PENDING", "BATCHED", "FILE_GENERATED", "TRANSMITTED", "FAILED"], betaHist!.Items.Select(static h => h.ToStatus).ToArray());

        // Direct SQL check: ciphertext only in archive blob table and zero PII in transmission outbox events.
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();

        await using (SqlCommand cipherCmd = conn.CreateCommand())
        {
            cipherCmd.CommandText = "SELECT [Ciphertext] FROM [dbo].[AchGeneratedFileContent] WHERE [FileId] = @archiveId;";
            cipherCmd.Parameters.AddWithValue("@archiveId", archiveAlpha.Id);
            string ciphertext = Convert.ToString(await cipherCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.NotEmpty(ciphertext);
            Assert.DoesNotContain(acctAlpha, ciphertext, StringComparison.Ordinal);
        }

        await using (SqlCommand outboxCmd = conn.CreateCommand())
        {
            outboxCmd.CommandText = """
                SELECT [PayloadJson] FROM [dbo].[AchOutboxEvent]
                WHERE [EventType] IN (
                    N'ACH_FILE_TRANSMITTED',
                    N'ACH_FILE_ACKNOWLEDGED',
                    N'ACH_FILE_TRANSMISSION_REJECTED',
                    N'ACH_FILE_TRANSMISSION_FAILED',
                    N'PAYMENT_TRANSMITTED',
                    N'PAYMENT_FAILED'
                );
                """;
            await using SqlDataReader reader = await outboxCmd.ExecuteReaderAsync();
            int count = 0;
            while (await reader.ReadAsync())
            {
                string payload = reader.GetString(0);
                Assert.DoesNotContain(acctAlpha, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(acctBeta, payload, StringComparison.Ordinal);
                Assert.DoesNotContain("021000021", payload, StringComparison.Ordinal);
                count++;
            }

            Assert.True(count >= 6);
        }

        _ = payAlpha;
    }

    private static async Task<(AchGeneratedFileDetailResponse File, AchPaymentResponse Payment)> CreateGeneratedFileAsync(
        HttpClient client,
        string accountNumber,
        string holderName)
    {
        AchCalendarScheduleResponse? schedule = await client.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        DateOnly effDate = schedule!.EarliestStandardEffectiveDate;

        using HttpResponseMessage tokResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(accountNumber, "021000021", "CHECKING", holderName)]));
        tokResp.EnsureSuccessStatusCode();
        CreateAccountTokensResponse? tokBody = await tokResp.Content.ReadFromJsonAsync<CreateAccountTokensResponse>();

        using HttpResponseMessage fileTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "E24TX"));
        fileTplResp.EnsureSuccessStatusCode();
        AchFileHeaderTemplateResponse? fileTpl = await fileTplResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();

        using HttpResponseMessage batchTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTpl!.Id, "200", "ORIG CORP", null, "1234567890", "PPD", "PAYROLL", null, "00123456"));
        batchTplResp.EnsureSuccessStatusCode();
        AchBatchHeaderTemplateResponse? batchTpl = await batchTplResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();

        using HttpResponseMessage payResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"e2e24-{Guid.NewGuid():N}", batchTpl!.Id, tokBody!.AccountTokenIds[0], "DEBIT", "LIVE", 4200L, false, effDate, null, holderName, null, null));
        payResp.EnsureSuccessStatusCode();
        AchPaymentResponse? payment = await payResp.Content.ReadFromJsonAsync<AchPaymentResponse>();

        using HttpResponseMessage genResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id));
        genResp.EnsureSuccessStatusCode();
        GenerateAchFilesResponse? genBody = await genResp.Content.ReadFromJsonAsync<GenerateAchFilesResponse>();

        return (Assert.Single(genBody!.GeneratedFiles), payment!);
    }

    private static string IssueJwt(SymmetricSecurityKey signingKey, string clientId, string? scope = null)
    {
        List<Claim> claims = [new("clientId", clientId)];
        if (!string.IsNullOrEmpty(scope))
        {
            claims.Add(new("scope", scope));
        }

        JwtSecurityToken token = new(
            issuer: "achpay-e2e-issuer",
            audience: "achpay-e2e-v24",
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
