using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AchPay.Api.Middleware;

public sealed class RequestBodySizeLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly RequestLimitsOptions _options;

    public RequestBodySizeLimitMiddleware(
        RequestDelegate next,
        IOptions<RequestLimitsOptions> options)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        long maxBytes = _options.MaxRequestBodySizeBytes;
        if (maxBytes <= 0)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        IHttpMaxRequestBodySizeFeature? maxBodyFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxBodyFeature is { IsReadOnly: false })
        {
            maxBodyFeature.MaxRequestBodySize = maxBytes;
        }

        if (context.Request.ContentLength is { } contentLength && contentLength > maxBytes)
        {
            await WritePayloadTooLargeAsync(context).ConfigureAwait(false);
            return;
        }

        if (context.Request.Body.CanRead)
        {
            context.Request.Body = new SizeLimitingReadStream(context.Request.Body, maxBytes);
        }

        await _next(context).ConfigureAwait(false);
    }

    private static async Task WritePayloadTooLargeAsync(HttpContext context)
    {
        IProblemDetailsService? problemDetailsService = context.RequestServices.GetService<IProblemDetailsService>();
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        context.Response.ContentType = "application/problem+json";

        ProblemDetails problem = new()
        {
            Status = StatusCodes.Status413PayloadTooLarge,
            Title = "Payload Too Large",
            Detail = "Request body exceeds the maximum allowed size.",
            Type = "https://httpstatuses.io/413"
        };
        problem.Extensions["traceId"] = context.TraceIdentifier;

        if (problemDetailsService is not null)
        {
            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = problem
            }).ConfigureAwait(false);
            return;
        }

        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", context.RequestAborted).ConfigureAwait(false);
    }

    private sealed class SizeLimitingReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maxBytes;
        private long _bytesRead;

        public SizeLimitingReadStream(Stream inner, long maxBytes)
        {
            _inner = inner;
            _maxBytes = maxBytes;
        }

        public override bool CanRead => _inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _bytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            TrackBytes(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = _inner.Read(buffer);
            TrackBytes(read);
            return read;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            int read = await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
            TrackBytes(read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            TrackBytes(read);
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void TrackBytes(int read)
        {
            if (read <= 0)
            {
                return;
            }

            _bytesRead += read;
            if (_bytesRead > _maxBytes)
            {
                throw new BadHttpRequestException(
                    "Request body exceeds the maximum allowed size.",
                    StatusCodes.Status413PayloadTooLarge);
            }
        }
    }
}
