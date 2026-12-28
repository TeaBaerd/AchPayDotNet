using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AchPay.Api.Dtos;

namespace AchPay.Api.Tests;

public sealed class CalendarVelocityAndValidationApiTests : IClassFixture<AchPayWebApplicationFactory>
{
    private readonly AchPayWebApplicationFactory _factory;

    public CalendarVelocityAndValidationApiTests(AchPayWebApplicationFactory factory)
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
    public async Task CalendarEndpoints_ReturnScheduleHolidaysValidationAndEnforceAuthAnd405()
    {
        using HttpClient anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(new Uri("/api/ach-calendar/schedule", UriKind.Relative))).StatusCode);

        using HttpClient noClient = _factory.CreateClient();
        noClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.TokenIssuer.CreateToken(clientId: null));
        Assert.Equal(HttpStatusCode.Forbidden, (await noClient.GetAsync(new Uri("/api/ach-calendar/holidays", UriKind.Relative))).StatusCode);

        using HttpClient client = CreateClientFor("client-cal-api");
        using HttpResponseMessage schedResp = await client.GetAsync(new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, schedResp.StatusCode);
        AchCalendarScheduleResponse? schedule = await schedResp.Content.ReadFromJsonAsync<AchCalendarScheduleResponse>();
        Assert.NotNull(schedule);
        Assert.Equal(3, schedule.SameDayWindows.Count);
        Assert.Equal("17:00", schedule.StandardCutoffTimeEastern);
        Assert.Equal(100_000_000L, schedule.SameDayMaxAmountCents);
        Assert.Equal(60, schedule.MaxFutureBankingDays);

        using HttpResponseMessage holResp = await client.GetAsync(new Uri("/api/ach-calendar/holidays?year=2027", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, holResp.StatusCode);
        AchCalendarHolidaysResponse? holidays = await holResp.Content.ReadFromJsonAsync<AchCalendarHolidaysResponse>();
        Assert.NotNull(holidays);
        Assert.Equal(2027, holidays.Year);
        Assert.Equal(11, holidays.Holidays.Count);

        using HttpResponseMessage badYearResp = await client.GetAsync(new Uri("/api/ach-calendar/holidays?year=1999", UriKind.Relative));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badYearResp.StatusCode);
        Assert.Contains("INVALID_YEAR", await badYearResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using HttpResponseMessage postResp = await client.PostAsJsonAsync(new Uri("/api/ach-calendar/schedule", UriKind.Relative), new { });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, postResp.StatusCode);
    }

    [Fact]
    public async Task VelocityLimitsEndpoints_SupportGetPutDeleteIsolationValidationAnd405()
    {
        using HttpClient alpha = CreateClientFor("client-vel-alpha");
        using HttpClient beta = CreateClientFor("client-vel-beta");

        AchVelocityLimitResponse? defAlpha = await alpha.GetFromJsonAsync<AchVelocityLimitResponse>(new Uri("/api/ach-velocity-limits", UriKind.Relative));
        Assert.NotNull(defAlpha);
        Assert.False(defAlpha.IsCustom);

        // Invalid hierarchy -> 422.
        using HttpResponseMessage badPut = await alpha.PutAsJsonAsync(
            new Uri("/api/ach-velocity-limits", UriKind.Relative),
            new UpsertAchVelocityLimitRequest(5000, 4000, 3000, 1000, 2000, 3000, 5, 24, "REJECT"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badPut.StatusCode);
        Assert.Contains("VELOCITY_HIERARCHY_VIOLATION", await badPut.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Valid PUT updates only alpha.
        using HttpResponseMessage okPut = await alpha.PutAsJsonAsync(
            new Uri("/api/ach-velocity-limits", UriKind.Relative),
            new UpsertAchVelocityLimitRequest(1000, 5000, 10000, 1000, 5000, 10000, 10, 24, "FLAG"));
        Assert.Equal(HttpStatusCode.OK, okPut.StatusCode);
        AchVelocityLimitResponse? updated = await okPut.Content.ReadFromJsonAsync<AchVelocityLimitResponse>();
        Assert.NotNull(updated);
        Assert.True(updated.IsCustom);
        Assert.Equal("FLAG", updated.DuplicateAction);

        AchVelocityLimitResponse? betaStillDefault = await beta.GetFromJsonAsync<AchVelocityLimitResponse>(new Uri("/api/ach-velocity-limits", UriKind.Relative));
        Assert.NotNull(betaStillDefault);
        Assert.False(betaStillDefault.IsCustom);

        // 405 on POST / PATCH.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.PostAsJsonAsync(new Uri("/api/ach-velocity-limits", UriKind.Relative), new { })).StatusCode);
        using HttpRequestMessage patchReq = new(HttpMethod.Patch, new Uri("/api/ach-velocity-limits", UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await alpha.SendAsync(patchReq)).StatusCode);

        // DELETE -> 204; second DELETE -> 404.
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.DeleteAsync(new Uri("/api/ach-velocity-limits", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alpha.DeleteAsync(new Uri("/api/ach-velocity-limits", UriKind.Relative))).StatusCode);

        AchVelocityLimitResponse? reverted = await alpha.GetFromJsonAsync<AchVelocityLimitResponse>(new Uri("/api/ach-velocity-limits", UriKind.Relative));
        Assert.NotNull(reverted);
        Assert.False(reverted.IsCustom);
    }

    [Fact]
    public async Task PaymentValidateAndDuplicateFlagFilterAndSecRedaction_WorkEndToEnd()
    {
        using HttpClient alpha = CreateClientFor("client-val-alpha");
        using HttpClient beta = CreateClientFor("client-val-beta");

        AchCalendarScheduleResponse? schedule = await alpha.GetFromJsonAsync<AchCalendarScheduleResponse>(
            new Uri("/api/ach-calendar/schedule", UriKind.Relative));
        Assert.NotNull(schedule);
        DateOnly effDate = schedule.EarliestStandardEffectiveDate;

        // Seed file header, WEB batch header, and account token.
        using HttpResponseMessage fileResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "VAL01"));
        AchFileHeaderTemplateResponse? fileHeader = await fileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileHeader);

        using HttpResponseMessage batchResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(fileHeader.Id, "200", "ACME CORP", null, "0001234567", "WEB", "PAYMENT", null, "00123456"));
        AchBatchHeaderTemplateResponse? webBatch = await batchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(webBatch);

        using HttpResponseMessage tokResp = await alpha.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest("1234567890", "021000021", "CHECKING", "Alice Example")]));
        using JsonDocument tokDoc = JsonDocument.Parse(await tokResp.Content.ReadAsStringAsync());
        Guid tokenId = tokDoc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();

        // WEB missing Payment Type Code -> 422.
        using HttpResponseMessage badWeb = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest("web-bad", webBatch.Id, tokenId, "DEBIT", "LIVE", 500L, false, effDate, null, "Alice Example", null, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badWeb.StatusCode);
        Assert.Contains("WEB_PAYMENT_TYPE_CODE_REQUIRED", await badWeb.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Non-ASCII individualName -> 422 without echoing value.
        const string badAscii = "Alice\u00E9Secret";
        using HttpResponseMessage nonAscii = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest("ascii-bad", webBatch.Id, tokenId, "DEBIT", "LIVE", 500L, false, effDate, null, badAscii, "S", null));
        string nonAsciiBody = await nonAscii.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, nonAscii.StatusCode);
        Assert.Contains("NON_ASCII_CHARACTER", nonAsciiBody, StringComparison.Ordinal);
        Assert.DoesNotContain(badAscii, nonAsciiBody, StringComparison.Ordinal);

        // Create valid WEB payment under default REJECT mode -> 201; duplicate -> 409.
        using HttpResponseMessage p1Resp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest("web-ok-1", webBatch.Id, tokenId, "DEBIT", "LIVE", 500L, false, effDate, null, "Alice Example", "S", null));
        Assert.Equal(HttpStatusCode.Created, p1Resp.StatusCode);
        AchPaymentResponse? p1 = await p1Resp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(p1);

        using HttpResponseMessage dupReject = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest("web-ok-dup-rej", webBatch.Id, tokenId, "DEBIT", "LIVE", 500L, false, effDate, null, "Alice Example", "S", null));
        Assert.Equal(HttpStatusCode.Conflict, dupReject.StatusCode);

        // Switch alpha to FLAG mode -> duplicate returns 201 with FLAGGED_DUPLICATE and appears in flaggedDuplicate=true filter.
        await alpha.PutAsJsonAsync(
            new Uri("/api/ach-velocity-limits", UriKind.Relative),
            new UpsertAchVelocityLimitRequest(10_000, 50_000, 100_000, 10_000, 50_000, 100_000, 50, 24, "FLAG"));

        using HttpResponseMessage p2Resp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-payments", UriKind.Relative),
            new CreateAchPaymentRequest("web-ok-dup-flag", webBatch.Id, tokenId, "DEBIT", "LIVE", 500L, false, effDate, null, "Alice Example", "S", null));
        Assert.Equal(HttpStatusCode.Created, p2Resp.StatusCode);
        AchPaymentResponse? p2 = await p2Resp.Content.ReadFromJsonAsync<AchPaymentResponse>();
        Assert.NotNull(p2);
        Assert.Equal("FLAGGED_DUPLICATE", p2.DuplicateFlag);
        Assert.Equal(p1.Id, p2.DuplicateOfPaymentId);

        using HttpResponseMessage listFlagged = await alpha.GetAsync(new Uri("/api/ach-payments?flaggedDuplicate=true&pageSize=10", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, listFlagged.StatusCode);
        using JsonDocument listDoc = JsonDocument.Parse(await listFlagged.Content.ReadAsStringAsync());
        Assert.Contains(listDoc.RootElement.GetProperty("items").EnumerateArray(), e => e.GetProperty("id").GetGuid() == p2.Id);
        Assert.DoesNotContain(listDoc.RootElement.GetProperty("items").EnumerateArray(), e => e.GetProperty("id").GetGuid() == p1.Id);

        // Cross-client validate -> 404.
        Assert.Equal(HttpStatusCode.NotFound, (await beta.PostAsync(new Uri($"/api/ach-payments/{p2.Id}/validate", UriKind.Relative), null)).StatusCode);

        // Validate p2 -> 200 valid with FLAGGED_DUPLICATE warning.
        using HttpResponseMessage valOkResp = await alpha.PostAsync(new Uri($"/api/ach-payments/{p2.Id}/validate", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, valOkResp.StatusCode);
        AchPaymentValidationResponse? valOk = await valOkResp.Content.ReadFromJsonAsync<AchPaymentValidationResponse>();
        Assert.NotNull(valOk);
        Assert.True(valOk.Valid);
        Assert.Contains(valOk.Warnings, w => w.Code == "FLAGGED_DUPLICATE");

        // Soft-delete token -> validate returns valid=false with INACTIVE_ACCOUNT_TOKEN.
        using HttpRequestMessage delTokReq = new(HttpMethod.Delete, new Uri("/api/account-tokens", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountTokensRequest([tokenId]))
        };
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.SendAsync(delTokReq)).StatusCode);

        using HttpResponseMessage valInvalidResp = await alpha.PostAsync(new Uri($"/api/ach-payments/{p2.Id}/validate", UriKind.Relative), null);
        AchPaymentValidationResponse? valInvalid = await valInvalidResp.Content.ReadFromJsonAsync<AchPaymentValidationResponse>();
        Assert.NotNull(valInvalid);
        Assert.False(valInvalid.Valid);
        Assert.Contains(valInvalid.Violations, v => v.Code == "INACTIVE_ACCOUNT_TOKEN");
    }
}
