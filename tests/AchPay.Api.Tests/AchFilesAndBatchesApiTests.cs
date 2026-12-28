using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AchPay.Api.Dtos;
using AchPay.Api.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Api.Tests;

public sealed class AchFilesAndBatchesApiTests : IClassFixture<AchPayWebApplicationFactory>
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AchPayWebApplicationFactory _factory;

    public AchFilesAndBatchesApiTests(AchPayWebApplicationFactory factory)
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

    [Fact]
    public async Task GenerateListInspectImmutabilityTenantIsolationAndNoPiiLeak()
    {
        using HttpClient alpha = CreateClientFor("client-files-alpha");
        using HttpClient beta = CreateClientFor("client-files-beta");

        const string rawAccount = "77889900112233";
        const string routing = "021000021";

        AchCalendarScheduleResponse? schedule = await alpha.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);
        DateOnly effDate = schedule.EarliestStandardEffectiveDate;

        // 0 pending -> 200 OK empty result
        using HttpResponseMessage emptyGen = await alpha.PostAsync(new Uri("/api/ach-files/generate", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, emptyGen.StatusCode);
        GenerateAchFilesResponse? emptyBody = await emptyGen.Content.ReadFromJsonAsync<GenerateAchFilesResponse>();
        Assert.NotNull(emptyBody);
        Assert.Empty(emptyBody.GeneratedFiles);
        Assert.Equal(0, emptyBody.TotalPaymentsIncluded);

        // Seed templates and tokens
        AchFileHeaderTemplateResponse fileTpl = await CreateFileTemplateAsync(alpha, " 021000021", "0123456789", "DEST BANK", "ORIG CORP", "F23A");
        AchBatchHeaderTemplateResponse ppdTpl = await CreateBatchTemplateAsync(alpha, fileTpl.Id, "200", "ALPHA CO", "PPD", "PAYROLL", "00123456");
        AchBatchHeaderTemplateResponse ctxTpl = await CreateBatchTemplateAsync(alpha, fileTpl.Id, "220", "ALPHA VEND", "CTX", "INVOICES", "00123456");

        Guid goodToken = await CreateTokenAsync(alpha, rawAccount, routing, "CHECKING", "Alice Example");
        Guid deletedToken = await CreateTokenAsync(alpha, "445566778899", routing, "CHECKING", "Bob Deleted");

        AchPaymentResponse ppdPay = await CreatePaymentAsync(alpha, ppdTpl.Id, goodToken, "DEBIT", 2500L, effDate, "Alice Example", null);
        AchPaymentResponse ctxPay = await CreatePaymentAsync(
            alpha, ctxTpl.Id, goodToken, "CREDIT", 4500L, effDate, "VENDOR INC",
            [new CreateAchPaymentAddendaRequest(1, "05", "INVOICE 1001")]);
        AchPaymentResponse skippedPay = await CreatePaymentAsync(alpha, ppdTpl.Id, deletedToken, "DEBIT", 900L, effDate, "Bob Deleted", null);

        // Soft-delete Bob's token so generation skips it without blocking valid batches.
        using HttpRequestMessage delTok = new(HttpMethod.Delete, new Uri("/api/account-tokens", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountTokensRequest([deletedToken]))
        };
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.SendAsync(delTok)).StatusCode);

        // Empty GUID template filter -> 422
        using HttpResponseMessage badGuid = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(Guid.Empty));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badGuid.StatusCode);

        // Cross-client template filter -> 404
        using HttpResponseMessage crossTpl = await beta.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossTpl.StatusCode);

        // Generate filtered to fileTpl.Id -> 201 Created
        using HttpResponseMessage genResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id, effDate, false));
        Assert.Equal(HttpStatusCode.Created, genResp.StatusCode);
        string genRaw = await genResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawAccount, genRaw, StringComparison.Ordinal);
        Assert.DoesNotContain(routing, genRaw.Replace(" 021000021", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        GenerateAchFilesResponse? genBody = JsonSerializer.Deserialize<GenerateAchFilesResponse>(genRaw, WebJsonOptions);
        Assert.NotNull(genBody);
        Assert.Single(genBody.GeneratedFiles);
        Assert.Equal(2, genBody.TotalPaymentsIncluded);
        Assert.Equal(1, genBody.TotalSkippedPayments);
        Assert.Single(genBody.SkippedPayments, s => s.PaymentId == skippedPay.Id && s.Violations.Any(v => v.Code == "INACTIVE_ACCOUNT_TOKEN"));

        AchGeneratedFileDetailResponse fileDetail = genBody.GeneratedFiles[0];
        Assert.Equal("A", fileDetail.File.FileIdModifier);
        Assert.Equal(2, fileDetail.Batches.Count);
        Assert.Equal("GENERATED", fileDetail.File.Status);

        // Read endpoints (files, batches, trace mappings) + pagination + cross-client 404
        PagedResponse<AchGeneratedFileResponse>? filesPage = await alpha.GetFromJsonAsync<PagedResponse<AchGeneratedFileResponse>>(
            new Uri($"/api/ach-files?status=GENERATED&achFileHeaderTemplateId={fileTpl.Id}&pageSize=10", UriKind.Relative));
        Assert.NotNull(filesPage);
        Assert.Contains(filesPage.Items, f => f.Id == fileDetail.File.Id);

        using HttpResponseMessage getFile = await alpha.GetAsync(new Uri($"/api/ach-files/{fileDetail.File.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, getFile.StatusCode);
        Assert.DoesNotContain(rawAccount, await getFile.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-files/{fileDetail.File.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-files/{fileDetail.File.Id}/trace-mappings", UriKind.Relative))).StatusCode);

        using HttpResponseMessage traceResp = await alpha.GetAsync(
            new Uri($"/api/ach-files/{fileDetail.File.Id}/trace-mappings?pageSize=1&direction=asc", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, traceResp.StatusCode);
        string traceRaw = await traceResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawAccount, traceRaw, StringComparison.Ordinal);
        Assert.DoesNotContain(goodToken.ToString("D"), traceRaw, StringComparison.OrdinalIgnoreCase);

        PagedResponse<AchFileTraceMappingResponse>? tracePage1 = JsonSerializer.Deserialize<PagedResponse<AchFileTraceMappingResponse>>(
            traceRaw, WebJsonOptions);
        Assert.NotNull(tracePage1);
        Assert.Single(tracePage1.Items);
        Assert.True(tracePage1.HasMore);
        Assert.NotNull(tracePage1.NextCursor);

        AchBatchResponse firstBatch = fileDetail.Batches[0];
        Assert.Equal(HttpStatusCode.OK, (await alpha.GetAsync(new Uri($"/api/ach-batches/{firstBatch.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-batches/{firstBatch.Id}", UriKind.Relative))).StatusCode);

        PagedResponse<AchBatchResponse>? batchesPage = await alpha.GetFromJsonAsync<PagedResponse<AchBatchResponse>>(
            new Uri($"/api/ach-batches?achGeneratedFileId={fileDetail.File.Id}&standardEntryClassCode=CTX", UriKind.Relative));
        Assert.NotNull(batchesPage);
        Assert.Single(batchesPage.Items);
        Assert.Equal("CTX", batchesPage.Items[0].StandardEntryClassCode);

        // Payment GET and history show FILE_GENERATED + batch/file/trace link + PENDING -> BATCHED -> FILE_GENERATED
        AchPaymentResponse? updatedPayment = await alpha.GetFromJsonAsync<AchPaymentResponse>(
            new Uri($"/api/ach-payments/{ppdPay.Id}", UriKind.Relative));
        Assert.NotNull(updatedPayment);
        Assert.Equal("FILE_GENERATED", updatedPayment.Status);
        Assert.Equal(fileDetail.File.Id, updatedPayment.AchGeneratedFileId);
        Assert.NotNull(updatedPayment.AchBatchId);
        Assert.NotNull(updatedPayment.TraceNumber);
        Assert.Equal(15, updatedPayment.TraceNumber.Length);

        AchPaymentHistoryResponse? history = await alpha.GetFromJsonAsync<AchPaymentHistoryResponse>(
            new Uri($"/api/ach-payments/{ppdPay.Id}/history", UriKind.Relative));
        Assert.NotNull(history);
        Assert.Equal(["PENDING", "BATCHED", "FILE_GENERATED"], history.Items.Select(static h => h.ToStatus).ToArray());

        // Immutability: 405 Method Not Allowed (application/problem+json)
        string[] immutablePaths =
        [
            $"/api/ach-files/{fileDetail.File.Id}",
            $"/api/ach-files/{fileDetail.File.Id}/trace-mappings",
            $"/api/ach-batches/{firstBatch.Id}"
        ];
        foreach (string path in immutablePaths)
        {
            foreach (HttpMethod method in new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            {
                using HttpRequestMessage req = new(method, new Uri(path, UriKind.Relative));
                using HttpResponseMessage resp = await alpha.SendAsync(req);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, resp.StatusCode);
                Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
            }
        }

        // Verify captured logs and stored ciphertext never expose plaintext account number.
        string logs = string.Join('\n', _factory.LogCapture.Entries.Select(static e => e.Message));
        Assert.DoesNotContain(rawAccount, logs, StringComparison.Ordinal);

        InMemoryAchFileEncryptedBlobStore blobStore = _factory.Services.GetRequiredService<InMemoryAchFileEncryptedBlobStore>();
        Assert.DoesNotContain(rawAccount, blobStore.GetAll()[fileDetail.File.Id].Ciphertext, StringComparison.Ordinal);
        Assert.NotEqual(ctxPay.Id, ppdPay.Id);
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

    private static async Task<Guid> CreateTokenAsync(
        HttpClient client, string accountNumber, string routing, string accountType, string holder)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(accountNumber, routing, accountType, holder)]));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();
    }

    private static async Task<AchPaymentResponse> CreatePaymentAsync(
        HttpClient client, Guid batchTplId, Guid tokenId, string direction, long amountCents, DateOnly effDate, string individualName,
        IReadOnlyList<CreateAchPaymentAddendaRequest>? addenda)
    {
        using HttpResponseMessage resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest(Guid.NewGuid().ToString("N"), batchTplId, tokenId, direction, "LIVE", amountCents, false, effDate, "ID1", individualName, null, addenda));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!;
    }
}
