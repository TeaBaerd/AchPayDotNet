using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Transmissions;
using AchPay.Api.Dtos;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Api.Tests;

public sealed class AchTransmissionsApiTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClientFor(AchPayWebApplicationFactory factory, string clientId, string? scope = null, string? role = null)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.TokenIssuer.CreateToken(clientId: clientId, scope: scope, role: role));
        return client;
    }

    [Fact]
    public async Task DispatchTransmitRetryAckPollListIsolationAndImmutability_WorkEndToEnd()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AchTransmission:Transport"] = "LocalMock",
            ["AchTransmission:LocalMock:Mode"] = "PendingAck",
            ["AchTransmission:LocalMock:AckPollResolution"] = "Acknowledged",
            ["AchTransmission:EnableBackgroundSchedulers"] = "false"
        });

        using HttpClient alpha = CreateClientFor(factory, "client-tx-alpha");
        using HttpClient beta = CreateClientFor(factory, "client-tx-beta");
        using HttpClient admin = CreateClientFor(factory, "client-tx-admin", scope: "achpay.admin");

        const string acctAlpha = "554433221199";
        const string acctBeta = "667788990011";

        (AchGeneratedFileDetailResponse fileAlpha, AchPaymentResponse payAlpha) = await SeedGeneratedFileAsync(alpha, acctAlpha, "Alpha Tx");
        (AchGeneratedFileDetailResponse fileBeta, AchPaymentResponse payBeta) = await SeedGeneratedFileAsync(beta, acctBeta, "Beta Tx");

        // Non-admin allClients dispatch & dispatch-runs listing -> 403 Forbidden
        using HttpResponseMessage forbiddenDispatch = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-transmissions/dispatch", UriKind.Relative),
            new DispatchAchTransmissionsRequest(AllClients: true));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenDispatch.StatusCode);

        using HttpResponseMessage forbiddenRuns = await alpha.GetAsync(
            new Uri("/api/ach-transmissions/dispatch-runs?allClients=true", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRuns.StatusCode);

        // Client-scoped dispatch transmits alpha's file only.
        using HttpResponseMessage alphaDispatchResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-transmissions/dispatch", UriKind.Relative),
            new DispatchAchTransmissionsRequest());
        Assert.Equal(HttpStatusCode.OK, alphaDispatchResp.StatusCode);
        string alphaRaw = await alphaDispatchResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(acctAlpha, alphaRaw, StringComparison.Ordinal);

        DispatchAchTransmissionsResponse? alphaDispatch = JsonSerializer.Deserialize<DispatchAchTransmissionsResponse>(alphaRaw, WebJsonOptions);
        Assert.NotNull(alphaDispatch);
        Assert.Equal("CLIENT", alphaDispatch.Run.Scope);
        AchFileTransmissionResponse alphaTx = Assert.Single(alphaDispatch.Transmissions);
        Assert.Equal("PENDING_ACK", alphaTx.Status);
        Assert.Equal(fileAlpha.File.Id, alphaTx.AchGeneratedFileId);

        // Cross-client isolation -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-transmissions/{alphaTx.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-transmissions/dispatch-runs/{alphaDispatch.Run.Id}", UriKind.Relative))).StatusCode);

        // Admin allClients dispatch transmits beta's file.
        using HttpResponseMessage adminDispatchResp = await admin.PostAsJsonAsync(
            new Uri("/api/ach-transmissions/dispatch", UriKind.Relative),
            new DispatchAchTransmissionsRequest(AllClients: true));
        Assert.Equal(HttpStatusCode.OK, adminDispatchResp.StatusCode);
        DispatchAchTransmissionsResponse? adminDispatch = await adminDispatchResp.Content.ReadFromJsonAsync<DispatchAchTransmissionsResponse>();
        Assert.NotNull(adminDispatch);
        Assert.Equal("ALL_CLIENTS", adminDispatch.Run.Scope);
        AchFileTransmissionResponse betaTx = Assert.Single(adminDispatch.Transmissions);
        Assert.Equal(fileBeta.File.Id, betaTx.AchGeneratedFileId);

        // Poll alpha's acknowledgment -> ACKNOWLEDGED
        using HttpResponseMessage pollResp = await alpha.PostAsync(
            new Uri($"/api/ach-transmissions/{alphaTx.Id}/poll-acknowledgment", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, pollResp.StatusCode);
        AchFileTransmissionResponse? polled = await pollResp.Content.ReadFromJsonAsync<AchFileTransmissionResponse>();
        Assert.NotNull(polled);
        Assert.Equal("ACKNOWLEDGED", polled.Status);

        // Explicitly reject beta's transmission -> cascades FAILED to file, batch, and payment
        using HttpResponseMessage rejectResp = await beta.PostAsJsonAsync(
            new Uri($"/api/ach-transmissions/{betaTx.Id}/acknowledge", UriKind.Relative),
            new AcknowledgeAchTransmissionRequest(Accepted: false, betaTx.OdfiReferenceId, "R01", "Rejected by bank"));
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);
        AchFileTransmissionResponse? rejected = await rejectResp.Content.ReadFromJsonAsync<AchFileTransmissionResponse>();
        Assert.NotNull(rejected);
        Assert.Equal("REJECTED", rejected.Status);

        AchGeneratedFileDetailResponse? betaFileAfter = await beta.GetFromJsonAsync<AchGeneratedFileDetailResponse>(
            new Uri($"/api/ach-files/{fileBeta.File.Id}", UriKind.Relative));
        Assert.Equal("FAILED", betaFileAfter?.File.Status);
        Assert.Equal("FAILED", betaFileAfter?.Batches[0].Status);

        AchPaymentResponse? betaPayAfter = await beta.GetFromJsonAsync<AchPaymentResponse>(
            new Uri($"/api/ach-payments/{payBeta.Id}", UriKind.Relative));
        Assert.Equal("FAILED", betaPayAfter?.Status);

        // Paginated archives list -> no PII & cross-client 404
        PagedResponse<AchTransmittedFileArchiveResponse>? alphaArchives = await alpha.GetFromJsonAsync<PagedResponse<AchTransmittedFileArchiveResponse>>(
            new Uri("/api/ach-transmissions/archives", UriKind.Relative));
        Assert.NotNull(alphaArchives);
        AchTransmittedFileArchiveResponse archive = Assert.Single(alphaArchives.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-transmissions/archives/{archive.Id}", UriKind.Relative))).StatusCode);

        // Lock contention returns SKIPPED_LOCK_UNAVAILABLE
        IDistributedLockStore lockStore = factory.Services.GetRequiredService<IDistributedLockStore>();
        DistributedLockAcquireResult held = await lockStore.TryAcquireAsync(
            $"{AchTransmissionConstants.ClientDispatchLockPrefix}client-tx-alpha",
            "other-worker",
            TimeSpan.FromMinutes(2),
            "other-worker");
        Assert.True(held.Acquired);

        using HttpResponseMessage skippedResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-transmissions/dispatch", UriKind.Relative),
            new DispatchAchTransmissionsRequest());
        Assert.Equal(HttpStatusCode.OK, skippedResp.StatusCode);
        DispatchAchTransmissionsResponse? skipped = await skippedResp.Content.ReadFromJsonAsync<DispatchAchTransmissionsResponse>();
        Assert.Equal("SKIPPED_LOCK_UNAVAILABLE", skipped?.Run.Status);

        // Immutability 405
        using HttpRequestMessage putTx = new(HttpMethod.Put, new Uri($"/api/ach-transmissions/{alphaTx.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.SendAsync(putTx)).StatusCode);

        _ = payAlpha;
    }

    [Fact]
    public async Task TransmitAndRetry_TransientFailureThenRetryEndpoint_SucceedsOrExhausts()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AchTransmission:Transport"] = "LocalMock",
            ["AchTransmission:LocalMock:Mode"] = "TransientFailure",
            ["AchTransmission:MaxAttempts"] = "2",
            ["AchTransmission:EnableBackgroundSchedulers"] = "false"
        });

        using HttpClient client = CreateClientFor(factory, "client-tx-retry");
        (AchGeneratedFileDetailResponse file, AchPaymentResponse payment) = await SeedGeneratedFileAsync(client, "112233445566", "Retry User");

        using HttpResponseMessage firstResp = await client.PostAsync(
            new Uri($"/api/ach-transmissions/files/{file.File.Id}/transmit", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);
        AchFileTransmissionResponse? firstTx = await firstResp.Content.ReadFromJsonAsync<AchFileTransmissionResponse>();
        Assert.Equal("RETRY_SCHEDULED", firstTx?.Status);

        // Calling /transmit again on a file with history -> 409 Conflict
        using HttpResponseMessage dupTransmit = await client.PostAsync(
            new Uri($"/api/ach-transmissions/files/{file.File.Id}/transmit", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.Conflict, dupTransmit.StatusCode);

        // Retry exhausts maxAttempts=2 -> FAILED cascade
        using HttpResponseMessage retryResp = await client.PostAsync(
            new Uri($"/api/ach-transmissions/files/{file.File.Id}/retry", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, retryResp.StatusCode);
        AchFileTransmissionResponse? secondTx = await retryResp.Content.ReadFromJsonAsync<AchFileTransmissionResponse>();
        Assert.Equal("FAILED", secondTx?.Status);

        AchPaymentResponse? payAfter = await client.GetFromJsonAsync<AchPaymentResponse>(
            new Uri($"/api/ach-payments/{payment.Id}", UriKind.Relative));
        Assert.Equal("FAILED", payAfter?.Status);
    }

    private static async Task<(AchGeneratedFileDetailResponse File, AchPaymentResponse Payment)> SeedGeneratedFileAsync(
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
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "TXAPI"));
        fileTplResp.EnsureSuccessStatusCode();
        AchFileHeaderTemplateResponse? fileTpl = await fileTplResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();

        using HttpResponseMessage batchTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTpl!.Id, "200", "ORIG CORP", null, "1234567890", "PPD", "PAYROLL", null, "00123456"));
        batchTplResp.EnsureSuccessStatusCode();
        AchBatchHeaderTemplateResponse? batchTpl = await batchTplResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();

        using HttpResponseMessage payResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"idem-{Guid.NewGuid():N}", batchTpl!.Id, tokBody!.AccountTokenIds[0], "DEBIT", "LIVE", 3500L, false, effDate, null, holderName, null, null));
        payResp.EnsureSuccessStatusCode();
        AchPaymentResponse? payment = await payResp.Content.ReadFromJsonAsync<AchPaymentResponse>();

        using HttpResponseMessage genResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id));
        genResp.EnsureSuccessStatusCode();
        GenerateAchFilesResponse? genBody = await genResp.Content.ReadFromJsonAsync<GenerateAchFilesResponse>();

        return (Assert.Single(genBody!.GeneratedFiles), payment!);
    }
}
