using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AchPay.Api.Dtos;

namespace AchPay.Api.Tests;

public sealed class HeaderTemplatesApiTests : IClassFixture<AchPayWebApplicationFactory>
{
    private const string ValidImmediateDestination = " 021000021";
    private const string ValidImmediateOrigin = "0123456789";
    private readonly AchPayWebApplicationFactory _factory;

    public HeaderTemplatesApiTests(AchPayWebApplicationFactory factory)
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
    public async Task FileAndBatchHeaderTemplates_FullLifecycleImmutabilityAndConflicts()
    {
        using HttpClient alpha = CreateClientFor("client-alpha");
        using HttpClient beta = CreateClientFor("client-beta");

        // Create file header template
        using HttpResponseMessage createFileResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-file-header-templates", UriKind.Relative),
            new CreateAchFileHeaderTemplateRequest(
                ValidImmediateDestination,
                ValidImmediateOrigin,
                "FIRST NATIONAL BANK",
                "ACME PAYROLL",
                "FILE01"));
        Assert.Equal(HttpStatusCode.Created, createFileResp.StatusCode);
        AchFileHeaderTemplateResponse? fileHeader = await createFileResp.Content.ReadFromJsonAsync<AchFileHeaderTemplateResponse>();
        Assert.NotNull(fileHeader);
        Assert.Equal(" 021000021", fileHeader.ImmediateDestination);
        Assert.Equal("0123456789", fileHeader.ImmediateOrigin);

        // GET by ID and list
        Assert.Equal(HttpStatusCode.OK, (await alpha.GetAsync(new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync(new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative))).StatusCode);

        // PUT / PATCH -> 405 Method Not Allowed
        using HttpResponseMessage putFile = await alpha.PutAsJsonAsync(new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative), new { });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, putFile.StatusCode);
        Assert.Equal("application/problem+json", putFile.Content.Headers.ContentType?.MediaType);

        using HttpRequestMessage patchFileReq = new(HttpMethod.Patch, new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        using HttpResponseMessage patchFile = await alpha.SendAsync(patchFileReq);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, patchFile.StatusCode);

        // Cross-client batch creation referencing alpha's file header -> 404
        using HttpResponseMessage crossParentResp = await beta.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileHeader.Id, "220", "BETA CORP", null, "1234567890", "PPD", "PAYROLL", null, "02100002"));
        Assert.Equal(HttpStatusCode.NotFound, crossParentResp.StatusCode);

        // Reject IAT -> 422 UNSUPPORTED_SEC
        using HttpResponseMessage iatResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileHeader.Id, "220", "ACME CORP", null, "1234567890", "IAT", "PAYROLL", null, "02100002"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, iatResp.StatusCode);
        string iatBody = await iatResp.Content.ReadAsStringAsync();
        Assert.Contains("UNSUPPORTED_SEC", iatBody, StringComparison.Ordinal);

        // Create batch header template preserving leading zeroes
        using HttpResponseMessage createBatchResp = await alpha.PostAsJsonAsync(
            new Uri("/api/ach-batch-header-templates", UriKind.Relative),
            new CreateAchBatchHeaderTemplateRequest(
                fileHeader.Id, "200", "ACME CORP", "DISCRETIONARY", "0001234567", "PPD", "PAYROLL", "261224", "00123456"));
        Assert.Equal(HttpStatusCode.Created, createBatchResp.StatusCode);
        AchBatchHeaderTemplateResponse? batchHeader = await createBatchResp.Content.ReadFromJsonAsync<AchBatchHeaderTemplateResponse>();
        Assert.NotNull(batchHeader);
        Assert.Equal("0001234567", batchHeader.CompanyIdentification);
        Assert.Equal("00123456", batchHeader.OriginatingDfiIdentification);

        // PUT / PATCH on batch header -> 405
        using HttpResponseMessage putBatch = await alpha.PutAsJsonAsync(new Uri($"/api/ach-batch-header-templates/{batchHeader.Id}", UriKind.Relative), new { });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, putBatch.StatusCode);

        // List with filter
        using HttpResponseMessage listBatchResp = await alpha.GetAsync(
            new Uri($"/api/ach-batch-header-templates?achFileHeaderTemplateId={fileHeader.Id}&pageSize=10&direction=asc", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, listBatchResp.StatusCode);
        using JsonDocument listDoc = JsonDocument.Parse(await listBatchResp.Content.ReadAsStringAsync());
        Assert.True(listDoc.RootElement.GetProperty("items").GetArrayLength() >= 1);

        // Active child prevents deleting parent -> 409 Conflict
        using HttpResponseMessage deleteParentConflict = await alpha.DeleteAsync(
            new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Conflict, deleteParentConflict.StatusCode);

        // Soft delete child then parent -> 204
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.DeleteAsync(new Uri($"/api/ach-batch-header-templates/{batchHeader.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alpha.DeleteAsync(new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative))).StatusCode);

        // Subsequent GET -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await alpha.GetAsync(new Uri($"/api/ach-batch-header-templates/{batchHeader.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alpha.GetAsync(new Uri($"/api/ach-file-header-templates/{fileHeader.Id}", UriKind.Relative))).StatusCode);
    }
}
