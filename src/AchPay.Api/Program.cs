using System.Globalization;
using System.Threading.RateLimiting;
using AchPay.Abstractions.Security;
using AchPay.Api.BackgroundServices;
using AchPay.Api.ErrorHandling;
using AchPay.Api.Middleware;
using AchPay.Api.Security;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

RequestLimitsOptions requestLimits = builder.Configuration
    .GetSection(RequestLimitsOptions.SectionName)
    .Get<RequestLimitsOptions>() ?? new RequestLimitsOptions();

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = requestLimits.MaxRequestBodySizeBytes > 0
        ? requestLimits.MaxRequestBodySizeBytes
        : null;
});

builder.Services.Configure<RequestLimitsOptions>(
    builder.Configuration.GetSection(RequestLimitsOptions.SectionName));
builder.Services.Configure<RateLimitingOptions>(
    builder.Configuration.GetSection(RateLimitingOptions.SectionName));
builder.Services.Configure<JwtBearerSettings>(
    builder.Configuration.GetSection(JwtBearerSettings.SectionName));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AchPayExceptionHandler>();
builder.Services.AddHttpContextAccessor();

builder.Services.AddAchPayLogic(builder.Configuration);
builder.Services.AddAchPayRepository(builder.Configuration);

builder.Services.AddScoped<ICurrentClientAccessor, HttpContextCurrentClientAccessor>();
builder.Services.AddSingleton<IAuthorizationHandler, ValidClientIdAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, AdminPrivilegeAuthorizationHandler>();
builder.Services.AddHostedService<JwtAuthStartupValidator>();
builder.Services.AddHostedService<AchCutoffDispatchBackgroundService>();
builder.Services.AddHostedService<AchRetryProcessingBackgroundService>();
builder.Services.AddHostedService<AchAcknowledgmentPollBackgroundService>();
builder.Services.AddHostedService<AchStaleRecoveryBackgroundService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        JwtBearerSettings settings = builder.Configuration
            .GetSection(JwtBearerSettings.SectionName)
            .Get<JwtBearerSettings>() ?? new JwtBearerSettings();

        if (!string.IsNullOrWhiteSpace(settings.Authority))
        {
            options.Authority = settings.Authority;
        }

        if (!string.IsNullOrWhiteSpace(settings.Audience))
        {
            options.Audience = settings.Audience;
        }
        else
        {
            options.TokenValidationParameters.ValidateAudience = false;
        }

        options.RequireHttpsMetadata = settings.RequireHttpsMetadata;
        options.MapInboundClaims = false;
    });

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .AddRequirements(new ValidClientIdRequirement())
        .Build())
    .AddPolicy(SecurityConstants.AdminPolicy, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new ValidClientIdRequirement(), new AdminPrivilegeRequirement());
    });

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (rejectedContext, cancellationToken) =>
    {
        HttpContext httpContext = rejectedContext.HttpContext;
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        httpContext.Response.ContentType = "application/problem+json";

        if (rejectedContext.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        ProblemDetails problem = new()
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = "Rate limit exceeded. Retry later.",
            Type = "https://httpstatuses.io/429"
        };
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;

        IProblemDetailsService? problemDetailsService = httpContext.RequestServices.GetService<IProblemDetailsService>();
        if (problemDetailsService is not null)
        {
            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem
            }).ConfigureAwait(false);
            return;
        }

        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken).ConfigureAwait(false);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        RateLimitingOptions rateOptions = httpContext.RequestServices
            .GetRequiredService<IOptions<RateLimitingOptions>>().Value;

        string partitionKey = ClientClaimsHelper.TryExtractValidClientId(httpContext.User, out string clientId)
            ? $"client:{clientId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        int permitLimit = Math.Max(1, rateOptions.PermitLimit);
        int windowSeconds = Math.Max(1, rateOptions.WindowSeconds);
        int queueLimit = Math.Max(0, rateOptions.QueueLimit);

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                QueueLimit = queueLimit,
                AutoReplenishment = true
            });
    });
});

builder.Services
    .AddHealthChecks()
    .AddCheck("self", static () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddAchPayRepositoryHealthChecks();

builder.Services
    .AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = actionContext =>
        {
            HttpContext httpContext = actionContext.HttpContext;
            ILogger logger = httpContext.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("AchPay.Api.ModelValidation");

            string[] invalidFields = actionContext.ModelState
                .Where(static entry => entry.Value?.Errors.Count > 0)
                .Select(static entry => entry.Key)
                .ToArray();

            LogModelValidationFailed(logger, invalidFields);

            bool hasJsonDeserializationError = actionContext.ModelState.Values
                .SelectMany(static v => v.Errors)
                .Any(static e => e.Exception is not null || string.Equals(e.ErrorMessage, "The input was not valid.", StringComparison.Ordinal));

            ProblemDetails problem = new()
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = hasJsonDeserializationError
                    ? "Malformed request body or invalid field value."
                    : "Validation failed.",
                Type = "https://httpstatuses.io/400"
            };
            problem.Extensions["traceId"] = httpContext.TraceIdentifier;
            if (!hasJsonDeserializationError && invalidFields.Length > 0)
            {
                problem.Extensions["errors"] = invalidFields.Select(static f => new { field = f, message = "Invalid value." }).ToArray();
            }

            ObjectResult result = new(problem)
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
            result.ContentTypes.Add("application/problem+json");
            return result;
        };
    });

WebApplication app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(async statusCodeContext =>
{
    HttpContext httpContext = statusCodeContext.HttpContext;
    int statusCode = httpContext.Response.StatusCode;
    if (statusCode < 400 || httpContext.Response.HasStarted)
    {
        return;
    }

    httpContext.Response.ContentType = "application/problem+json";
    ProblemDetails problem = new()
    {
        Status = statusCode,
        Title = ReasonPhrases.GetReasonPhrase(statusCode),
        Detail = statusCode switch
        {
            StatusCodes.Status401Unauthorized => "Authentication is required.",
            StatusCodes.Status403Forbidden => "Access denied.",
            StatusCodes.Status404NotFound => "The requested resource was not found.",
            StatusCodes.Status405MethodNotAllowed => "HTTP method is not allowed for this resource.",
            _ => ReasonPhrases.GetReasonPhrase(statusCode)
        },
        Type = $"https://httpstatuses.io/{statusCode}"
    };
    problem.Extensions["traceId"] = httpContext.TraceIdentifier;

    IProblemDetailsService? problemDetailsService = httpContext.RequestServices.GetService<IProblemDetailsService>();
    if (problemDetailsService is not null)
    {
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem
        }).ConfigureAwait(false);
        return;
    }

    await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", httpContext.RequestAborted).ConfigureAwait(false);
});

app.UseMiddleware<RequestBodySizeLimitMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = static check => check.Tags.Contains("live")
}).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

app.MapControllers();

app.Run();

public partial class Program
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Request model validation failed on field(s): {Fields}")]
    private static partial void LogModelValidationFailed(ILogger logger, string[] fields);
}
