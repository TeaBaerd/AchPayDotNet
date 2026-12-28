using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Security;
using AchPay.Abstractions.Validation;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Primitives;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-payments")]
public sealed class AchPaymentsController : ControllerBase
{
    private const string IdempotencyKeyHeaderName = "Idempotency-Key";

    private readonly IAchPaymentService _paymentService;
    private readonly IPreBatchValidationService _validationService;
    private readonly ICurrentClientAccessor _currentClientAccessor;

    public AchPaymentsController(
        IAchPaymentService paymentService,
        IPreBatchValidationService validationService,
        ICurrentClientAccessor currentClientAccessor)
    {
        _paymentService = paymentService ?? throw new ArgumentNullException(nameof(paymentService));
        _validationService = validationService ?? throw new ArgumentNullException(nameof(validationService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
    }

    [HttpPost]
    [ProducesResponseType<AchPaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<AchPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchPaymentResponse>> Create(
        [FromBody] CreateAchPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        string idempotencyKey = ResolveIdempotencyKey(request.IdempotencyKey);

        IReadOnlyList<CreateAchPaymentAddendaInput>? addenda = request.Addenda?
            .Select(static a => new CreateAchPaymentAddendaInput(
                a.SequenceNumber,
                a.AddendaTypeCode,
                a.PaymentRelatedInformation))
            .ToArray();

        CreateAchPaymentResult result = await _paymentService.CreateAsync(
            new CreateAchPaymentInput(
                idempotencyKey,
                request.AchBatchHeaderTemplateId,
                request.AccountTokenId,
                request.Direction,
                request.EntryType,
                request.AmountCents,
                request.SameDay,
                request.EffectiveEntryDate,
                request.IndividualIdentificationNumber,
                request.IndividualName,
                request.DiscretionaryData,
                addenda),
            clientId,
            cancellationToken);

        AchPaymentResponse response = MapResponse(result.Payment);
        return result.Outcome == CreateAchPaymentOutcome.Created
            ? CreatedAtAction(nameof(GetById), new { paymentId = response.Id }, response)
            : Ok(response);
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<AchPaymentSummaryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchPaymentSummaryResponse>>> List(
        [FromQuery] string? status,
        [FromQuery] string? paymentDirection,
        [FromQuery] string? entryType,
        [FromQuery] Guid? achBatchHeaderTemplateId,
        [FromQuery] bool? sameDay,
        [FromQuery] DateOnly? effectiveEntryDateFrom,
        [FromQuery] DateOnly? effectiveEntryDateTo,
        [FromQuery] bool? flaggedDuplicate,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        if (Request.Query.Keys.Any(static key =>
                string.Equals(key, "accountTokenId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "account_token_id", StringComparison.OrdinalIgnoreCase)))
        {
            throw new BusinessRuleViolationException(
                "Invalid payment filter.",
                [
                    new BusinessRuleViolation(
                        "accountTokenId",
                        "ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED",
                        "accountTokenId must never be passed in query strings.")
                ]);
        }

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchPaymentListFilter filter = new(
            ParseOptionalStatus(status),
            ParseOptionalDirection(paymentDirection),
            ParseOptionalEntryType(entryType),
            achBatchHeaderTemplateId,
            sameDay,
            effectiveEntryDateFrom,
            effectiveEntryDateTo,
            flaggedDuplicate);

        PagedResult<AchPaymentSummaryRecord> page = await _paymentService.ListAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        IReadOnlyList<AchPaymentSummaryResponse> items = page.Items.Select(MapSummaryResponse).ToArray();
        return Ok(new PagedResponse<AchPaymentSummaryResponse>(items, page.NextCursor, page.HasMore, page.PageSize));
    }

    [HttpGet("{paymentId:guid}")]
    [ProducesResponseType<AchPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchPaymentResponse>> GetById(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchPaymentRecord payment = await _paymentService.GetByIdAsync(paymentId, clientId, cancellationToken);
        return Ok(MapResponse(payment));
    }

    [HttpGet("{paymentId:guid}/history")]
    [ProducesResponseType<AchPaymentHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchPaymentHistoryResponse>> GetHistory(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        IReadOnlyList<AchPaymentStateHistoryRecord> history = await _paymentService.GetHistoryAsync(
            paymentId,
            clientId,
            cancellationToken);

        IReadOnlyList<AchPaymentStateHistoryItemResponse> items = history
            .Select(static h => new AchPaymentStateHistoryItemResponse(
                h.Id,
                h.SequenceNumber,
                h.FromStatus.HasValue ? FormatStatus(h.FromStatus.Value) : null,
                FormatStatus(h.ToStatus),
                h.Reason,
                h.OccurredAtUtc,
                h.Actor))
            .ToArray();

        return Ok(new AchPaymentHistoryResponse(paymentId, items));
    }

    [HttpPost("{paymentId:guid}/cancel")]
    [ProducesResponseType<AchPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchPaymentResponse>> Cancel(
        Guid paymentId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelAchPaymentRequest? request,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchPaymentRecord canceled = await _paymentService.CancelAsync(
            paymentId,
            request?.Reason,
            clientId,
            cancellationToken);

        return Ok(MapResponse(canceled));
    }

    [HttpPost("{paymentId:guid}/validate")]
    [ProducesResponseType<AchPaymentValidationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchPaymentValidationResponse>> Validate(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchPaymentValidationResult result = await _validationService.ValidatePaymentAsync(
            paymentId,
            clientId,
            cancellationToken);

        AchValidationIssueResponse[] violations = result.Violations
            .Select(static v => new AchValidationIssueResponse(v.Field, v.Code, v.Message))
            .ToArray();
        AchValidationIssueResponse[] warnings = result.Warnings
            .Select(static w => new AchValidationIssueResponse(w.Field, w.Code, w.Message))
            .ToArray();

        return Ok(new AchPaymentValidationResponse(
            result.PaymentId,
            FormatStatus(result.Status),
            result.Valid,
            result.EvaluatedAtUtc,
            violations,
            warnings));
    }

    private string ResolveIdempotencyKey(string? bodyKey)
    {
        string? headerKey = null;
        if (Request.Headers.TryGetValue(IdempotencyKeyHeaderName, out StringValues headerValues))
        {
            if (headerValues.Count > 1)
            {
                throw new BusinessRuleViolationException(
                    "Invalid idempotency key.",
                    [
                        new BusinessRuleViolation(
                            "idempotencyKey",
                            "INVALID_IDEMPOTENCY_KEY",
                            "Multiple Idempotency-Key headers are not allowed.")
                    ]);
            }

            string? candidate = headerValues.Count == 1 ? headerValues[0]?.Trim() : null;
            headerKey = string.IsNullOrEmpty(candidate) ? null : candidate;
        }

        string? trimmedBodyKey = string.IsNullOrWhiteSpace(bodyKey) ? null : bodyKey.Trim();

        if (headerKey is not null
            && trimmedBodyKey is not null
            && !string.Equals(headerKey, trimmedBodyKey, StringComparison.Ordinal))
        {
            throw new BusinessRuleViolationException(
                "Invalid idempotency key.",
                [
                    new BusinessRuleViolation(
                        "idempotencyKey",
                        "IDEMPOTENCY_KEY_MISMATCH",
                        "Idempotency-Key header and request body idempotencyKey must match when both are provided.")
                ]);
        }

        return headerKey ?? trimmedBodyKey ?? string.Empty;
    }

    private static AchPaymentStatus? ParseOptionalStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "PENDING" => AchPaymentStatus.Pending,
            "BATCHED" => AchPaymentStatus.Batched,
            "FILE_GENERATED" => AchPaymentStatus.FileGenerated,
            "TRANSMITTED" => AchPaymentStatus.Transmitted,
            "SETTLED" => AchPaymentStatus.Settled,
            "RETURNED" => AchPaymentStatus.Returned,
            "CANCELED" => AchPaymentStatus.Canceled,
            "FAILED" => AchPaymentStatus.Failed,
            _ => throw new BusinessRuleViolationException(
                "Invalid payment filter.",
                [
                    new BusinessRuleViolation(
                        "status",
                        "INVALID_PAYMENT_STATUS",
                        "Status must be one of: PENDING, BATCHED, FILE_GENERATED, TRANSMITTED, SETTLED, RETURNED, CANCELED, FAILED.")
                ])
        };
    }

    private static AchPaymentDirection? ParseOptionalDirection(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "DEBIT" => AchPaymentDirection.Debit,
            "CREDIT" => AchPaymentDirection.Credit,
            _ => throw new BusinessRuleViolationException(
                "Invalid payment filter.",
                [
                    new BusinessRuleViolation(
                        "paymentDirection",
                        "INVALID_PAYMENT_DIRECTION",
                        "paymentDirection must be DEBIT or CREDIT.")
                ])
        };
    }

    private static AchEntryType? ParseOptionalEntryType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "LIVE" => AchEntryType.Live,
            "PRENOTE" => AchEntryType.Prenote,
            _ => throw new BusinessRuleViolationException(
                "Invalid payment filter.",
                [
                    new BusinessRuleViolation(
                        "entryType",
                        "INVALID_ENTRY_TYPE",
                        "entryType must be LIVE or PRENOTE.")
                ])
        };
    }

    private static AchPaymentSummaryResponse MapSummaryResponse(AchPaymentSummaryRecord record)
    {
        return new AchPaymentSummaryResponse(
            record.Id,
            record.IdempotencyKey,
            record.AchBatchHeaderTemplateId,
            record.AccountTokenId,
            FormatDirection(record.Direction),
            FormatEntryType(record.EntryType),
            record.TransactionCode,
            record.AmountCents,
            record.SameDay,
            record.EffectiveEntryDate,
            record.IndividualIdentificationNumber,
            record.IndividualName,
            record.DiscretionaryData,
            record.AddendaCount,
            FormatStatus(record.Status),
            record.CanceledAtUtc,
            record.CancellationReason,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy,
            record.DuplicateFlag,
            record.DuplicateOfPaymentId,
            record.AchBatchId,
            record.AchGeneratedFileId,
            record.TraceNumber);
    }

    private static AchPaymentResponse MapResponse(AchPaymentRecord record)
    {
        IReadOnlyList<AchPaymentAddendaResponse> addenda = record.Addenda
            .Select(static a => new AchPaymentAddendaResponse(
                a.Id,
                a.SequenceNumber,
                a.AddendaTypeCode,
                a.PaymentRelatedInformation))
            .ToArray();

        return new AchPaymentResponse(
            record.Id,
            record.IdempotencyKey,
            record.AchBatchHeaderTemplateId,
            record.AccountTokenId,
            FormatDirection(record.Direction),
            FormatEntryType(record.EntryType),
            record.TransactionCode,
            record.AmountCents,
            record.SameDay,
            record.EffectiveEntryDate,
            record.IndividualIdentificationNumber,
            record.IndividualName,
            record.DiscretionaryData,
            record.AddendaCount,
            FormatStatus(record.Status),
            record.CanceledAtUtc,
            record.CancellationReason,
            record.CreatedAtUtc,
            record.CreatedBy,
            record.UpdatedAtUtc,
            record.UpdatedBy,
            addenda,
            record.DuplicateFlag,
            record.DuplicateOfPaymentId,
            record.AchBatchId,
            record.AchGeneratedFileId,
            record.TraceNumber);
    }

    private static string FormatDirection(AchPaymentDirection direction)
    {
        return direction switch
        {
            AchPaymentDirection.Debit => "DEBIT",
            AchPaymentDirection.Credit => "CREDIT",
            _ => throw new InvalidOperationException("Unsupported payment direction.")
        };
    }

    private static string FormatEntryType(AchEntryType entryType)
    {
        return entryType switch
        {
            AchEntryType.Live => "LIVE",
            AchEntryType.Prenote => "PRENOTE",
            _ => throw new InvalidOperationException("Unsupported entry type.")
        };
    }

    private static string FormatStatus(AchPaymentStatus status)
    {
        return status switch
        {
            AchPaymentStatus.Pending => "PENDING",
            AchPaymentStatus.Batched => "BATCHED",
            AchPaymentStatus.FileGenerated => "FILE_GENERATED",
            AchPaymentStatus.Transmitted => "TRANSMITTED",
            AchPaymentStatus.Settled => "SETTLED",
            AchPaymentStatus.Returned => "RETURNED",
            AchPaymentStatus.Canceled => "CANCELED",
            AchPaymentStatus.Failed => "FAILED",
            _ => throw new InvalidOperationException("Unsupported payment status.")
        };
    }
}
