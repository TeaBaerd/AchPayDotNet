using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AchPay.Api.Dtos;

namespace AchPay.Api.Tests;

public sealed class AchInboundApiTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClientFor(AchPayWebApplicationFactory factory, string clientId)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.TokenIssuer.CreateToken(clientId: clientId));
        return client;
    }

    [Fact]
    public async Task InboundEndpoints_RequireAuth_AndRejectQueryTokenAndInvalidMethods()
    {
        using AchPayWebApplicationFactory factory = new();
        using HttpClient anon = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(new Uri("/api/ach-inbound/files", UriKind.Relative))).StatusCode);

        using HttpClient alpha = CreateClientFor(factory, "client-inb-sec");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alpha.GetAsync(new Uri("/api/ach-inbound/holds?accountTokenId=123", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alpha.GetAsync(new Uri("/api/ach-inbound/returns?account_token_id=123", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alpha.GetAsync(new Uri("/api/ach-inbound/nocs?accountTokenId=123", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alpha.GetAsync(new Uri("/api/ach-inbound/settlements?accountTokenId=123", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.PutAsJsonAsync(new Uri("/api/ach-inbound/files", UriKind.Relative), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.DeleteAsync(new Uri("/api/ach-inbound/files", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task FullInboundWorkflow_ReturnsNocsSettlementsHoldsIsolationAndReturnRates()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AchTransmission:Transport"] = "LocalMock",
            ["AchTransmission:LocalMock:Mode"] = "Accept",
            ["AchTransmission:EnableBackgroundSchedulers"] = "false"
        });

        using HttpClient alpha = CreateClientFor(factory, "client-inb-api-a");
        using HttpClient beta = CreateClientFor(factory, "client-inb-api-b");

        const string originalAccount = "778899001122";
        const string correctedAccount = "334455667788";

        (Guid tokenId, Guid batchTplId, DateOnly effDate, AchGeneratedFileDetailResponse file, AchPaymentResponse payment1, AchPaymentResponse payment2) =
            await SeedAndTransmitTwoPaymentsAsync(alpha, originalAccount);

        // Un-transmitted file returns 409? Test malformed inbound file -> 422 + sanitized FAILED audit row with zero PII.
        const string secretProbe = "SECRETACCT99887766";
        using HttpResponseMessage badResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("bad.ach", $"INVALID-{secretProbe}"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badResp.StatusCode);
        string badBody = await badResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretProbe, badBody, StringComparison.Ordinal);

        PagedResponse<AchInboundFileResponse>? failedFiles = await alpha.GetFromJsonAsync<PagedResponse<AchInboundFileResponse>>(
            new Uri("/api/ach-inbound/files?status=FAILED", UriKind.Relative));
        AchInboundFileResponse failedAudit = Assert.Single(failedFiles!.Items);
        Assert.Equal("FAILED", failedAudit.Status);
        Assert.DoesNotContain(secretProbe, failedAudit.ErrorMessage ?? string.Empty, StringComparison.Ordinal);

        // Manual settlement confirmation rolls batch up to SETTLED; repeat is idempotent.
        using HttpResponseMessage confirmResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/settlements/confirm", UriKind.Relative),
            new ConfirmAchSettlementsRequest(file.File.Id, null, null, null, effDate, "REF-100"));
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        ConfirmAchSettlementsResponse? confirmBody = await confirmResp.Content.ReadFromJsonAsync<ConfirmAchSettlementsResponse>();
        Assert.Equal(2, confirmBody!.SettledCount);
        Assert.Single(confirmBody.SettledBatchIds);

        using HttpResponseMessage confirmRepeat = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/settlements/confirm", UriKind.Relative),
            new ConfirmAchSettlementsRequest(null, file.Batches[0].Id, null, null, effDate, "REF-100"));
        Assert.Equal(HttpStatusCode.OK, confirmRepeat.StatusCode);
        Assert.Equal(2, (await confirmRepeat.Content.ReadFromJsonAsync<ConfirmAchSettlementsResponse>())!.AlreadySettledCount);

        // Cross-client 404 on settlement confirmation & file read.
        Assert.Equal(HttpStatusCode.NotFound, (await beta.PostAsJsonAsync(
            new Uri("/api/ach-inbound/settlements/confirm", UriKind.Relative),
            new ConfirmAchSettlementsRequest(file.File.Id, null, null, null, effDate, null))).StatusCode);

        // Ingest R10 late return on settled payment 1 -> 201, replay -> 200.
        string returnRaw = BuildSingleReturnNacha("R10", payment1.TraceNumber!, "021000020007777", payment1.AmountCents, "26");
        using HttpResponseMessage retResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("ret.ach", returnRaw));
        Assert.Equal(HttpStatusCode.Created, retResp.StatusCode);
        IngestAchInboundFileResponse? retBody = await retResp.Content.ReadFromJsonAsync<IngestAchInboundFileResponse>();
        Assert.False(retBody!.IsReplay);
        Assert.Equal(1, retBody.HoldsCreatedCount);
        AchReturnResponse retItem = Assert.Single(retBody.Returns);
        Assert.Equal("MATCHED", retItem.MatchStatus);

        using HttpResponseMessage replayResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("ret-dup.ach", returnRaw));
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        Assert.True((await replayResp.Content.ReadFromJsonAsync<IngestAchInboundFileResponse>())!.IsReplay);

        // Cross-client cannot see return -> 404; resolve return -> RESOLVED.
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-inbound/returns/{retItem.Id}", UriKind.Relative))).StatusCode);
        using HttpResponseMessage resolveResp = await alpha.PostAsJsonAsync(
            new Uri($"/api/ach-inbound/returns/{retItem.Id}/resolve", UriKind.Relative),
            new ResolveAchReturnRequest("Reviewed with customer"));
        Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
        Assert.Equal("RESOLVED", (await resolveResp.Content.ReadFromJsonAsync<AchReturnResponse>())!.Status);

        // Active UNAUTHORIZED_RETURN hold blocks new DEBIT origination.
        using HttpResponseMessage blockedResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"blocked-{Guid.NewGuid():N}", batchTplId, tokenId, "DEBIT", "LIVE", 1000L, false, effDate, null, "Blocked", null, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedResp.StatusCode);
        Assert.Contains("ACCOUNT_COMPLIANCE_HOLD", await blockedResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Search holds via POST body (never query string) and release the hold.
        using HttpResponseMessage searchHoldsResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/holds/search", UriKind.Relative),
            new SearchAchComplianceHoldsRequest(tokenId, "UNAUTHORIZED_RETURN", "ACTIVE", 20, null, "desc"));
        Assert.Equal(HttpStatusCode.OK, searchHoldsResp.StatusCode);
        AchComplianceHoldResponse activeHold = Assert.Single((await searchHoldsResp.Content.ReadFromJsonAsync<PagedResponse<AchComplianceHoldResponse>>())!.Items);

        using HttpResponseMessage releaseResp = await alpha.PostAsJsonAsync(
            new Uri($"/api/ach-inbound/holds/{activeHold.Id}/release", UriKind.Relative),
            new ReleaseAchComplianceHoldRequest("Re-authorized by debtor"));
        Assert.Equal(HttpStatusCode.OK, releaseResp.StatusCode);
        Assert.Equal("RELEASED", (await releaseResp.Content.ReadFromJsonAsync<AchComplianceHoldResponse>())!.Status);

        // Return rates show 50% unauthorized / overall breach.
        AchReturnRatesResponse? rates = await alpha.GetFromJsonAsync<AchReturnRatesResponse>(
            new Uri("/api/ach-inbound/return-rates?windowDays=60", UriKind.Relative));
        Assert.NotNull(rates);
        Assert.Equal(2, rates.TotalDebitEntryCount);
        Assert.Equal(1, rates.UnauthorizedReturnCount);
        Assert.True(rates.UnauthorizedThresholdExceeded);
        Assert.True(rates.OverallThresholdExceeded);
        Assert.True(rates.AnyThresholdExceeded);

        // Ingest C03 NOC -> masked only, creates hold, apply updates token & auto-releases hold!
        string nocRaw = BuildSingleNocNacha("C03", payment2.TraceNumber!, "021000020008888", $"021000021   {correctedAccount,-17}");
        using HttpResponseMessage nocResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-inbound/files", UriKind.Relative),
            new IngestAchInboundFileRequest("noc.ach", nocRaw));
        Assert.Equal(HttpStatusCode.Created, nocResp.StatusCode);
        string nocRawJson = await nocResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(correctedAccount, nocRawJson, StringComparison.Ordinal);

        IngestAchInboundFileResponse? nocBody = JsonSerializer.Deserialize<IngestAchInboundFileResponse>(nocRawJson, WebJsonOptions);
        AchNotificationOfChangeResponse noc = Assert.Single(nocBody!.Nocs);
        Assert.Equal("****7788", noc.MaskedCorrectedAccountNumber);

        using HttpResponseMessage applyResp = await alpha.PostAsJsonAsync(
            new Uri($"/api/ach-inbound/nocs/{noc.Id}/apply", UriKind.Relative),
            new ApplyAchNocRequest("Applied NOC update"));
        Assert.Equal(HttpStatusCode.OK, applyResp.StatusCode);
        ApplyAchNocResponse? applied = await applyResp.Content.ReadFromJsonAsync<ApplyAchNocResponse>();
        Assert.True(applied!.AccountTokenUpdated);
        Assert.Single(applied.ReleasedHoldIds);

        // Verify updated token via /api/account-tokens/search.
        using HttpResponseMessage tokSearch = await alpha.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        Assert.Equal(HttpStatusCode.OK, tokSearch.StatusCode);
        AccountTokenSummaryResponse? summary = await tokSearch.Content.ReadFromJsonAsync<AccountTokenSummaryResponse>();
        Assert.Equal("7788", summary!.AccountNumberLastFour);

        // Originating again succeeds after hold release & NOC apply.
        using HttpResponseMessage retryPay = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"unblocked-{Guid.NewGuid():N}", batchTplId, tokenId, "DEBIT", "LIVE", 1000L, false, effDate, null, "Unblocked", null, null));
        Assert.Equal(HttpStatusCode.Created, retryPay.StatusCode);
    }

    private static async Task<(Guid TokenId, Guid BatchTplId, DateOnly EffDate, AchGeneratedFileDetailResponse File, AchPaymentResponse Payment1, AchPaymentResponse Payment2)>
        SeedAndTransmitTwoPaymentsAsync(HttpClient client, string accountNumber)
    {
        AchCalendarScheduleResponse? schedule = await client.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        DateOnly effDate = schedule!.EarliestStandardEffectiveDate;

        using HttpResponseMessage tokResp = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(accountNumber, "021000021", "CHECKING", "Inbound User")]));
        tokResp.EnsureSuccessStatusCode();
        Guid tokenId = (await tokResp.Content.ReadFromJsonAsync<CreateAccountTokensResponse>())!.AccountTokenIds[0];

        using HttpResponseMessage fileTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "INBAPI"));
        fileTplResp.EnsureSuccessStatusCode();
        AchFileHeaderTemplateResponse? fileTpl = await fileTplResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();

        using HttpResponseMessage batchTplResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileTpl!.Id, "200", "ORIG CORP", null, "1234567890", "PPD", "PAYROLL", null, "00123456"));
        batchTplResp.EnsureSuccessStatusCode();
        AchBatchHeaderTemplateResponse? batchTpl = await batchTplResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();

        using HttpResponseMessage pay1Resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"p1-{Guid.NewGuid():N}", batchTpl!.Id, tokenId, "DEBIT", "LIVE", 4000L, false, effDate, null, "Pay One", null, null));
        pay1Resp.EnsureSuccessStatusCode();
        Guid p1Id = (await pay1Resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!.Id;

        using HttpResponseMessage pay2Resp = await client.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest($"p2-{Guid.NewGuid():N}", batchTpl.Id, tokenId, "DEBIT", "LIVE", 6000L, false, effDate, null, "Pay Two", null, null));
        pay2Resp.EnsureSuccessStatusCode();
        Guid p2Id = (await pay2Resp.Content.ReadFromJsonAsync<AchPaymentResponse>())!.Id;

        using HttpResponseMessage genResp = await client.PostAsJsonAsync(
            new Uri("/api/ach-files/generate", UriKind.Relative),
            new GenerateAchFilesRequest(fileTpl.Id));
        genResp.EnsureSuccessStatusCode();
        AchGeneratedFileDetailResponse file = Assert.Single((await genResp.Content.ReadFromJsonAsync<GenerateAchFilesResponse>())!.GeneratedFiles);

        using HttpResponseMessage txResp = await client.PostAsync(
            new Uri($"/api/ach-transmissions/files/{file.File.Id}/transmit", UriKind.Relative),
            null);
        txResp.EnsureSuccessStatusCode();

        AchPaymentResponse payment1 = (await client.GetFromJsonAsync<AchPaymentResponse>(new Uri($"/api/ach-payments/{p1Id}", UriKind.Relative)))!;
        AchPaymentResponse payment2 = (await client.GetFromJsonAsync<AchPaymentResponse>(new Uri($"/api/ach-payments/{p2Id}", UriKind.Relative)))!;
        return (tokenId, batchTpl.Id, effDate, file, payment1, payment2);
    }

    private static string BuildSingleReturnNacha(string reasonCode, string origTrace, string retTrace, long amountCents, string txCode)
    {
        const string rdfi = "02100002";
        const string hash = "0002100002";
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5225{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890PPD{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"6{txCode}{rdfi}1{"778899001122".PadRight(17)}{amountCents:D10}{"".PadRight(15)}{"TEST USER".PadRight(22)}  1{retTrace}",
            $"799{reasonCode}{origTrace}      {rdfi}{"".PadRight(44)}{retTrace}",
            $"8225000002{hash}{amountCents:D12}0000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000002{hash}{amountCents:D12}000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    private static string BuildSingleNocNacha(string changeCode, string origTrace, string nocTrace, string corrected29)
    {
        const string rdfi = "02100002";
        const string hash = "0002100002";
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5220{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890COR{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"621{rdfi}1{"778899001122".PadRight(17)}0000000000{"".PadRight(15)}{"TEST USER".PadRight(22)}  1{nocTrace}",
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
}
