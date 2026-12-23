using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Abstractions.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.ErrorHandling;

public sealed partial class AchPayExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<AchPayExceptionHandler> _logger;

    public AchPayExceptionHandler(
        IProblemDetailsService problemDetailsService,
        ILogger<AchPayExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService ?? throw new ArgumentNullException(nameof(problemDetailsService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        ProblemDetails problem = CreateProblemDetails(httpContext, exception);
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        httpContext.Response.ContentType = "application/problem+json";

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem
        }).ConfigureAwait(false);
    }

    private ProblemDetails CreateProblemDetails(HttpContext httpContext, Exception exception)
    {
        string traceId = httpContext.TraceIdentifier;

        switch (exception)
        {
            case ClientIdentityException or UnauthorizedAccessException:
                LogClientIdentityFailure(_logger, traceId, exception.GetType().Name);
                return BuildProblem(
                    StatusCodes.Status403Forbidden,
                    "Forbidden",
                    "Access denied.",
                    traceId);

            case ResourceNotFoundException:
                LogResourceNotFound(_logger, traceId);
                return BuildProblem(
                    StatusCodes.Status404NotFound,
                    "Not Found",
                    "The requested resource was not found.",
                    traceId);

            case DomainConflictException conflictEx:
                LogDomainConflict(_logger, traceId);
                return BuildProblem(
                    StatusCodes.Status409Conflict,
                    "Conflict",
                    string.IsNullOrWhiteSpace(conflictEx.Message)
                        ? "The request conflicts with the current resource state."
                        : conflictEx.Message,
                    traceId);

            case BusinessRuleViolationException ruleEx:
                string[] codes = ruleEx.Violations.Select(static v => v.Code).ToArray();
                LogBusinessRuleViolation(_logger, traceId, codes);
                ProblemDetails problem = BuildProblem(
                    StatusCodes.Status422UnprocessableEntity,
                    "Unprocessable Entity",
                    "One or more business rules were violated.",
                    traceId);
                problem.Extensions["violations"] = ruleEx.Violations
                    .Select(static v => new { field = v.Field, code = v.Code, message = v.Message })
                    .ToArray();
                return problem;

            case BadHttpRequestException badHttpEx when badHttpEx.StatusCode == StatusCodes.Status413PayloadTooLarge:
                LogPayloadTooLarge(_logger, traceId);
                return BuildProblem(
                    StatusCodes.Status413PayloadTooLarge,
                    "Payload Too Large",
                    "Request body exceeds the maximum allowed size.",
                    traceId);

            case BadHttpRequestException or JsonException:
                LogMalformedRequest(_logger, traceId, exception.GetType().Name);
                return BuildProblem(
                    StatusCodes.Status400BadRequest,
                    "Bad Request",
                    "Malformed request body or invalid field value.",
                    traceId);

            case AeadEncryptionException or CryptographicException:
                LogCryptographicFailure(_logger, traceId, exception.GetType().Name);
                return BuildProblem(
                    StatusCodes.Status500InternalServerError,
                    "Internal Server Error",
                    "Unable to process cryptographic operation.",
                    traceId);

            default:
                LogUnhandledException(_logger, traceId, exception.GetType().Name);
                return BuildProblem(
                    StatusCodes.Status500InternalServerError,
                    "Internal Server Error",
                    "An unexpected error occurred.",
                    traceId);
        }
    }

    private static ProblemDetails BuildProblem(int status, string title, string detail, string traceId)
    {
        ProblemDetails problem = new()
        {
            Status = status,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.io/{status}"
        };
        problem.Extensions["traceId"] = traceId;
        return problem;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Access denied (traceId={TraceId}, exceptionType={ExceptionType}).")]
    private static partial void LogClientIdentityFailure(ILogger logger, string traceId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Requested resource was not found (traceId={TraceId}).")]
    private static partial void LogResourceNotFound(ILogger logger, string traceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Domain conflict encountered (traceId={TraceId}).")]
    private static partial void LogDomainConflict(ILogger logger, string traceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Business rule validation failed (traceId={TraceId}, codes={Codes}).")]
    private static partial void LogBusinessRuleViolation(ILogger logger, string traceId, string[] codes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request body exceeded configured size limit (traceId={TraceId}).")]
    private static partial void LogPayloadTooLarge(ILogger logger, string traceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Malformed request body or invalid field value (traceId={TraceId}, exceptionType={ExceptionType}).")]
    private static partial void LogMalformedRequest(ILogger logger, string traceId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Cryptographic operation failed (traceId={TraceId}, exceptionType={ExceptionType}).")]
    private static partial void LogCryptographicFailure(ILogger logger, string traceId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception occurred (traceId={TraceId}, exceptionType={ExceptionType}).")]
    private static partial void LogUnhandledException(ILogger logger, string traceId, string exceptionType);
}
