using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace AchPay.Api.Tests;

public sealed class RateLimitingAndRequestLimitsTests
{
    [Fact]
    public async Task ExceedingPermitLimit_Returns429ProblemDetails_WhileHealthRemains200()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["RateLimiting:PermitLimit"] = "2",
            ["RateLimiting:WindowSeconds"] = "60",
            ["RateLimiting:QueueLimit"] = "0"
        });

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.TokenIssuer.CreateToken(clientId: "client-rate-test"));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative))).StatusCode);

        using HttpResponseMessage limited = await client.GetAsync(new Uri("/api/_test/protected", UriKind.Relative));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(limited.Headers.RetryAfter);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/live", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task RequestBodyExceedingConfiguredLimit_Returns413ProblemDetails()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["RequestLimits:MaxRequestBodySizeBytes"] = "64"
        });

        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.TokenIssuer.CreateToken(clientId: "client-size-test"));

        string oversized = $"{{\"accountNumber\":\"{new string('1', 200)}\",\"amount\":10}}";
        using StringContent content = new(oversized, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await client.PostAsync(new Uri("/api/_test/echo", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
