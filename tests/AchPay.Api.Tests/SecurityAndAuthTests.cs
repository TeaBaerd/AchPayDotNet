using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AchPay.Api.Tests;

public sealed class SecurityAndAuthTests : IClassFixture<AchPayWebApplicationFactory>
{
    private readonly AchPayWebApplicationFactory _factory;

    public SecurityAndAuthTests(AchPayWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("/api/status")]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task AnonymousEndpoints_ReturnOk(string path)
    {
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithoutJwt_Returns401ProblemDetails()
    {
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithMissingClientId_Returns403ProblemDetails()
    {
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(includeClientIdClaim: false));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProtectedEndpoint_WithBlankClientId_Returns403(string clientId)
    {
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: clientId));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_With51CharClientId_Returns403()
    {
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: new string('a', 51)));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_With50CharClientId_Returns200()
    {
        string clientId = new('b', 50);
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: clientId));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(clientId, body.GetProperty("clientId").GetString());
        Assert.False(body.GetProperty("isAdmin").GetBoolean());
    }

    [Fact]
    public async Task AdminEndpoint_WithoutAdminScopeOrRole_Returns403()
    {
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: "client-user", scope: "achpay.read ach.write"));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/admin", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("achpay.read achpay.admin", null)]
    [InlineData(null, "achpay.admin")]
    public async Task AdminEndpoint_WithAdminScopeOrRole_Returns200(string? scope, string? role)
    {
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: "client-admin", scope: scope, role: role));

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/admin", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("isAdmin").GetBoolean());
    }
}
