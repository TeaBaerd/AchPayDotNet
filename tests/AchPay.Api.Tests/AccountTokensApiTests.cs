using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AchPay.Api.Dtos;

namespace AchPay.Api.Tests;

public sealed class AccountTokensApiTests : IClassFixture<AchPayWebApplicationFactory>
{
    private const string ValidRouting = "021000021";
    private readonly AchPayWebApplicationFactory _factory;

    public AccountTokensApiTests(AchPayWebApplicationFactory factory)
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
    public async Task AccountTokensLifecycle_EnforcesAuthOwnershipProjectionAndNoPiiLeak()
    {
        const string rawAccount = "0009876543210";
        _factory.LogCapture.Clear();

        // Unauthenticated -> 401
        using HttpClient anon = _factory.CreateClient();
        using HttpResponseMessage unauth = await anon.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(rawAccount, ValidRouting, "CHECKING", "Alice Example")]));
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        using HttpClient alpha = CreateClientFor("client-alpha");
        using HttpClient beta = CreateClientFor("client-beta");

        // Create -> 201 returning only GUIDs
        using HttpResponseMessage createResponse = await alpha.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(rawAccount, ValidRouting, "CHECKING", "Alice Example")]));
        string createBody = await createResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.DoesNotContain(rawAccount, createBody, StringComparison.Ordinal);

        using JsonDocument createDoc = JsonDocument.Parse(createBody);
        Guid tokenId = createDoc.RootElement.GetProperty("accountTokenIds")[0].GetGuid();
        Assert.Single(createDoc.RootElement.EnumerateObject());

        // Search (POST body) -> 200 with strictly 4 projected fields
        using HttpResponseMessage searchResponse = await alpha.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        string searchBody = await searchResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, searchResponse.StatusCode);
        Assert.DoesNotContain(rawAccount, searchBody, StringComparison.Ordinal);
        Assert.DoesNotContain("encrypted", searchBody, StringComparison.OrdinalIgnoreCase);

        using JsonDocument searchDoc = JsonDocument.Parse(searchBody);
        string[] propNames = searchDoc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["accountHolderName", "accountNumberLastFour", "accountType", "routingNumber"], propNames);
        Assert.Equal("3210", searchDoc.RootElement.GetProperty("accountNumberLastFour").GetString());
        Assert.Equal(ValidRouting, searchDoc.RootElement.GetProperty("routingNumber").GetString());
        Assert.Equal("CHECKING", searchDoc.RootElement.GetProperty("accountType").GetString());
        Assert.Equal("Alice Example", searchDoc.RootElement.GetProperty("accountHolderName").GetString());

        // Cross-client search and delete -> 404
        using HttpResponseMessage crossSearch = await beta.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        Assert.Equal(HttpStatusCode.NotFound, crossSearch.StatusCode);

        using HttpRequestMessage crossDeleteReq = new(HttpMethod.Delete, new Uri("/api/account-tokens", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountTokensRequest([tokenId]))
        };
        using HttpResponseMessage crossDelete = await beta.SendAsync(crossDeleteReq);
        Assert.Equal(HttpStatusCode.NotFound, crossDelete.StatusCode);

        // Disallowed HTTP methods -> 405 RFC 9457
        using HttpResponseMessage putResponse = await alpha.PutAsJsonAsync(new Uri("/api/account-tokens", UriKind.Relative), new { });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, putResponse.StatusCode);
        Assert.Equal("application/problem+json", putResponse.Content.Headers.ContentType?.MediaType);

        using HttpResponseMessage getResponse = await alpha.GetAsync(new Uri("/api/account-tokens", UriKind.Relative));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, getResponse.StatusCode);

        // Owner bulk delete -> 204, subsequent search -> 404
        using HttpRequestMessage deleteReq = new(HttpMethod.Delete, new Uri("/api/account-tokens", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountTokensRequest([tokenId]))
        };
        using HttpResponseMessage deleteResponse = await alpha.SendAsync(deleteReq);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using HttpResponseMessage afterDeleteSearch = await alpha.PostAsJsonAsync(
            new Uri("/api/account-tokens/search", UriKind.Relative),
            new SearchAccountTokenRequest(tokenId));
        Assert.Equal(HttpStatusCode.NotFound, afterDeleteSearch.StatusCode);

        Assert.All(_factory.LogCapture.Entries, entry =>
            Assert.DoesNotContain(rawAccount, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateAccountTokens_InvalidRoutingOrAccount_Returns422WithoutLeakingAccount()
    {
        const string sensitiveAccount = "9988776655443";
        _factory.LogCapture.Clear();

        using HttpClient client = CreateClientFor("client-alpha");
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            new Uri("/api/account-tokens", UriKind.Relative),
            new CreateAccountTokensRequest([new CreateAccountTokenItemRequest(sensitiveAccount, "000000000", "CHECKING", "Bad Routing")]));
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(sensitiveAccount, body, StringComparison.Ordinal);
        Assert.Contains("INVALID_ROUTING_NUMBER", body, StringComparison.Ordinal);
        Assert.All(_factory.LogCapture.Entries, entry =>
            Assert.DoesNotContain(sensitiveAccount, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateAccountTokens_MalformedJson_Returns400WithoutLeakingAccount()
    {
        const string sensitiveAccount = "1234500009999";
        _factory.LogCapture.Clear();

        using HttpClient client = CreateClientFor("client-alpha");
        using StringContent content = new(
            $$"""{"accounts":[{"accountNumber":"{{sensitiveAccount}}","routingNumber":12345}]}""",
            Encoding.UTF8,
            "application/json");
        using HttpResponseMessage response = await client.PostAsync(new Uri("/api/account-tokens", UriKind.Relative), content);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(sensitiveAccount, body, StringComparison.Ordinal);
        Assert.All(_factory.LogCapture.Entries, entry =>
            Assert.DoesNotContain(sensitiveAccount, entry.Message, StringComparison.Ordinal));
    }
}
