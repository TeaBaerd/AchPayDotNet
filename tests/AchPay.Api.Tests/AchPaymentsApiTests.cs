using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AchPay.Api.Dtos;

namespace AchPay.Api.Tests;

public sealed class AchPaymentsApiTests : IClassFixture<AchPayWebApplicationFactory>
{
    private readonly AchPayWebApplicationFactory _factory;

    public AchPaymentsApiTests(AchPayWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientFor(string clientId)
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: clientId));
        return client;
    }

    private static async Task<(Guid BatchTemplateId, Guid AccountTokenId)> SeedClientResourcesAsync(
        HttpClient client,
        string serviceClassCode = "200",
        string accountType = "CHECKING",
        string secCode = "PPD")
    {
        using HttpResponseMessage fileResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "PAY01"));
        Assert.Equal(HttpStatusCode.Created, fileResp.StatusCode);
        AchFileHeaderTemplateResponse? fileHeader = await fileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileHeader);

        using HttpResponseMessage batchResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileHeader.Id, serviceClassCode, "ACME CORP", null, "0001234567", secCode, "PAYROLL", null, "00123456"));
        Assert.Equal(HttpStatusCode.Created, batchResp.StatusCode);
        AchBatchHeaderTemplateResponse? batchHeader = await batchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(batchHeader);

        using HttpResponseMessage tokenResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest("1234567890", "021000021", accountType, "Alice Example")]));
        Assert.Equal(HttpStatusCode.Created, tokenResp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync());
        Guid tokenId = doc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();

        return (batchHeader.Id, tokenId);
    }

    [Fact]
    public async Task AchPayments_FullLifecycleIdempotencyFilteringAndImmutability()
    {
        using HttpClient alpha = CreateClientFor("client-pay-alpha");
        using HttpClient beta = CreateClientFor("client-pay-beta");

        (Guid batchIdA, Guid tokenIdA) = await SeedClientResourcesAsync(alpha, "200", "CHECKING", "CTX");
        (Guid batchIdB, Guid tokenIdB) = await SeedClientResourcesAsync(beta, "220", "SAVINGS", "PPD");

        AchCalendarScheduleResponse? schedule = await alpha.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);
        DateOnly sameDayEffectiveDate = schedule.EarliestSameDayEffectiveDate;
        DateOnly standardEffectiveDate = schedule.EarliestStandardEffectiveDate;

        // 1. Create with Idempotency-Key header -> 201 Created.
        string idemKey = $"hdr-{Guid.NewGuid():N}";
        CreateAchPaymentRequest req = new(
            IdempotencyKey: null,
            batchIdA,
            tokenIdA,
            "DEBIT",
            "LIVE",
            1500L,
            SameDay: true,
            sameDayEffectiveDate,
            "INV-100",
            "Alice Example",
            "01",
            [
                new CreateAchPaymentAddendaRequest(2, null, "Second addenda"),
                new CreateAchPaymentAddendaRequest(1, "05", "First addenda")
            ]);

        using HttpRequestMessage createReq = new(HttpMethod.Post, new Uri("/api/ach-payments", UriKind.Relative))
        {
            Content = JsonContent.Create(req)
        };
        createReq.Headers.Add("Idempotency-Key", idemKey);
        using HttpResponseMessage createResp = await alpha.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        AchPaymentResponse? created = await createResp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(created);
        Assert.Equal("27", created.TransactionCode);
        Assert.Equal("PENDING", created.Status);
        Assert.Equal(2, created.AddendaCount);
        Assert.Equal("First addenda", created.Addenda[0].PaymentRelatedInformation);
        Assert.Equal("Second addenda", created.Addenda[1].PaymentRelatedInformation);

        // 2. Identical replay via body idempotencyKey -> 200 OK with same ID.
        using HttpResponseMessage replayResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            req with { IdempotencyKey = idemKey });
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        AchPaymentResponse? replayed = await replayResp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(replayed);
        Assert.Equal(created.Id, replayed.Id);

        // 3. Mismatched payload replay -> 409 Conflict.
        using HttpResponseMessage conflictResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            req with { IdempotencyKey = idemKey, AmountCents = 9999L });
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
        Assert.Equal("application/problem+json", conflictResp.Content.Headers.ContentType?.MediaType);

        // 4. Mismatched header and body Idempotency-Key -> 422.
        using HttpRequestMessage mismatchKeyReq = new(HttpMethod.Post, new Uri("/api/ach-payments", UriKind.Relative))
        {
            Content = JsonContent.Create(req with { IdempotencyKey = "body-key" })
        };
        mismatchKeyReq.Headers.Add("Idempotency-Key", "header-key");
        using HttpResponseMessage mismatchKeyResp = await alpha.SendAsync(mismatchKeyReq);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatchKeyResp.StatusCode);
        Assert.Contains("IDEMPOTENCY_KEY_MISMATCH", await mismatchKeyResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 5. Same key on beta succeeds independently; ServiceClassCode 220 rejects DEBIT.
        using HttpResponseMessage betaBadDir = await beta.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest(idemKey, batchIdB, tokenIdB, "DEBIT", "LIVE", 500L, false, standardEffectiveDate, null, "Bob", null, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, betaBadDir.StatusCode);
        Assert.Contains("SERVICE_CLASS_DIRECTION_MISMATCH", await betaBadDir.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using HttpResponseMessage betaOk = await beta.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest(idemKey, batchIdB, tokenIdB, "CREDIT", "PRENOTE", 0L, false, standardEffectiveDate, null, "Bob", null, null));
        Assert.Equal(HttpStatusCode.Created, betaOk.StatusCode);
        AchPaymentResponse? betaPayment = await betaOk.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(betaPayment);
        Assert.Equal("33", betaPayment.TransactionCode);
        Assert.NotEqual(created.Id, betaPayment.Id);

        // 6. Cross-client GET, history, cancel -> 404.
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-payments/{created.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-payments/{created.Id}/history", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.PostAsync(new Uri($"/api/ach-payments/{created.Id}/cancel", UriKind.Relative), null)).StatusCode);

        // 7. GET list with filters and pagination.
        using HttpResponseMessage listResp = await alpha.GetAsync(
            new Uri($"/api/ach-payments?status=PENDING&paymentDirection=DEBIT&entryType=LIVE&sameDay=true&achBatchHeaderTemplateId={batchIdA}&pageSize=10&direction=asc", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        using JsonDocument listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync());
        Assert.Contains(
            listDoc.RootElement.GetProperty("items").EnumerateArray(),
            e => e.GetProperty("id").GetGuid() == created.Id);

        // 8. Cancel with empty body -> 200 OK; second cancel -> 409 Conflict.
        using HttpResponseMessage cancelResp = await alpha.PostAsync(
            new Uri($"/api/ach-payments/{created.Id}/cancel", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        AchPaymentResponse? canceled = await cancelResp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(canceled);
        Assert.Equal("CANCELED", canceled.Status);
        Assert.NotNull(canceled.CanceledAtUtc);

        using HttpResponseMessage secondCancel = await alpha.PostAsJsonAsync(
            new Uri($"/api/ach-payments/{created.Id}/cancel", UriKind.Relative),
            new CancelAchPaymentRequest("Again"));
        Assert.Equal(HttpStatusCode.Conflict, secondCancel.StatusCode);

        // 9. History contains seq 1 (null -> PENDING) and seq 2 (PENDING -> CANCELED).
        using HttpResponseMessage historyResp = await alpha.GetAsync(
            new Uri($"/api/ach-payments/{created.Id}/history", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        AchPaymentHistoryResponse? history = await historyResp.Content.ReadFromJsonAsync<AchPaymentHistoryResponse>();
        Assert.NotNull(history);
        Assert.Equal(2, history.Items.Count);
        Assert.Null(history.Items[0].FromStatus);
        Assert.Equal("PENDING", history.Items[0].ToStatus);
        Assert.Equal("PENDING", history.Items[1].FromStatus);
        Assert.Equal("CANCELED", history.Items[1].ToStatus);

        // 10. PUT / PATCH / DELETE -> 405 Method Not Allowed (RFC 9457).
        foreach (string path in new[] { "/api/ach-payments", $"/api/ach-payments/{created.Id}" })
        {
            using HttpResponseMessage putResp = await alpha.PutAsJsonAsync(new Uri(path, UriKind.Relative), new { });
            Assert.Equal(HttpStatusCode.MethodNotAllowed, putResp.StatusCode);
            Assert.Equal("application/problem+json", putResp.Content.Headers.ContentType?.MediaType);

            using HttpRequestMessage patchReq = new(HttpMethod.Patch, new Uri(path, UriKind.Relative))
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            using HttpResponseMessage patchResp = await alpha.SendAsync(patchReq);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, patchResp.StatusCode);

            using HttpResponseMessage deleteResp = await alpha.DeleteAsync(new Uri(path, UriKind.Relative));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteResp.StatusCode);
        }
    }

    [Fact]
    public async Task List_WithAccountTokenIdInQueryString_Returns422WithoutLeakingValue()
    {
        string sensitiveTokenId = Guid.NewGuid().ToString("D");
        _factory.LogCapture.Clear();

        using HttpClient client = CreateClientFor("client-pay-query");
        using HttpResponseMessage response = await client.GetAsync(
            new Uri($"/api/ach-payments?accountTokenId={sensitiveTokenId}", UriKind.Relative));
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED", body, StringComparison.Ordinal);
        Assert.DoesNotContain(sensitiveTokenId, body, StringComparison.OrdinalIgnoreCase);
        // ASP.NET Core Hosting.Diagnostics logs raw request URLs at Information level when enabled in tests/dev
        // (suppressed by Microsoft.AspNetCore=Warning in appsettings.json); assert no app/handler log echoes the value.
        Assert.All(
            _factory.LogCapture.Entries.Where(static entry =>
                !string.Equals(entry.Category, "Microsoft.AspNetCore.Hosting.Diagnostics", StringComparison.Ordinal)),
            entry => Assert.DoesNotContain(sensitiveTokenId, entry.Message, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            _factory.LogCapture.Entries,
            static entry => string.Equals(entry.Category, "AchPay.Api.ErrorHandling.AchPayExceptionHandler", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AchPayments_AuthChecks_Enforce401And403()
    {
        using HttpClient anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(new Uri("/api/ach-payments", UriKind.Relative))).StatusCode);

        using HttpClient noClientId = _factory.CreateClient();
        noClientId.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: null));
        Assert.Equal(HttpStatusCode.Forbidden, (await noClientId.GetAsync(new Uri("/api/ach-payments", UriKind.Relative))).StatusCode);
    }
}
