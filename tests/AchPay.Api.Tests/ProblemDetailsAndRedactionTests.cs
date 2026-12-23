using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AchPay.Api.Tests;

public sealed class ProblemDetailsAndRedactionTests : IClassFixture<AchPayWebApplicationFactory>
{
    private readonly AchPayWebApplicationFactory _factory;

    public ProblemDetailsAndRedactionTests(AchPayWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateAuthenticatedClient()
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            _factory.TokenIssuer.CreateToken(clientId: "client-alpha"));
        return client;
    }

    [Fact]
    public async Task MalformedJsonWithSensitiveValue_Returns400AndDoesNotLeakToResponseOrLogs()
    {
        const string fakeAccountNumber = "9876543210123456";
        _factory.LogCapture.Clear();

        using HttpClient client = CreateAuthenticatedClient();
        using StringContent content = new(
            $$"""{"accountNumber":"{{fakeAccountNumber}}","amount":"not-a-number"}""",
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri("/api/_test/echo", UriKind.Relative), content);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(fakeAccountNumber, body, StringComparison.Ordinal);
        Assert.DoesNotContain("not-a-number", body, StringComparison.Ordinal);
        Assert.All(_factory.LogCapture.Entries, entry =>
        {
            Assert.DoesNotContain(fakeAccountNumber, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("not-a-number", entry.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task BusinessRuleViolation_Returns422WithStructuredViolations()
    {
        using HttpClient client = CreateAuthenticatedClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/_test/error/rule", UriKind.Relative));
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement violations = doc.RootElement.GetProperty("violations");
        Assert.Single(violations.EnumerateArray());
        Assert.Equal("UNSUPPORTED_SEC", violations[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task ConflictAndNotFound_ReturnExpectedRfc9457Responses()
    {
        using HttpClient client = CreateAuthenticatedClient();

        using HttpResponseMessage conflict = await client.GetAsync(new Uri("/api/_test/error/conflict", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("application/problem+json", conflict.Content.Headers.ContentType?.MediaType);

        using HttpResponseMessage notFound = await client.GetAsync(new Uri("/api/_test/error/not-found", UriKind.Relative));
        string notFoundBody = await notFound.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal("application/problem+json", notFound.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("Hidden internal id", notFoundBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/_test/error/crypto", "SUPER_SECRET_KEY_MATERIAL")]
    [InlineData("/api/_test/error/unhandled", "RAW_ACCOUNT_9876543210123456")]
    public async Task InternalErrors_Return500WithoutLeakingSecretsToResponseOrLogs(string path, string sensitiveValue)
    {
        _factory.LogCapture.Clear();

        using HttpClient client = CreateAuthenticatedClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(sensitiveValue, body, StringComparison.Ordinal);
        Assert.All(_factory.LogCapture.Entries, entry =>
            Assert.DoesNotContain(sensitiveValue, entry.Message, StringComparison.Ordinal));
    }
}
