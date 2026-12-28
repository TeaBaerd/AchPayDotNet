using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Security;
using AchPay.Api.Dtos;
using AchPay.Api.Pagination;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-inbound")]
public sealed class AchInboundController : ControllerBase
{
    private readonly IAchInboundService _inboundService;
    private readonly ICurrentClientAccessor _currentClientAccessor;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly TimeProvider _timeProvider;

    public AchInboundController(
        IAchInboundService inboundService,
        ICurrentClientAccessor currentClientAccessor,
        IFederalReserveBankingCalendar bankingCalendar,
        TimeProvider timeProvider)
    {
        _inboundService = inboundService ?? throw new ArgumentNullException(nameof(inboundService));
        _currentClientAccessor = currentClientAccessor ?? throw new ArgumentNullException(nameof(currentClientAccessor));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    [HttpPost("files")]
    [ProducesResponseType<IngestAchInboundFileResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<IngestAchInboundFileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IngestAchInboundFileResponse>> IngestFile(
        [FromBody] IngestAchInboundFileRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        IngestAchInboundFileResult result = await _inboundService.IngestFileAsync(
            new IngestAchInboundFileInput(request.FileName, request.RawContent),
            clientId,
            cancellationToken);

        DateOnly currentEasternDate = GetCurrentEasternDate();
        IngestAchInboundFileResponse response = new(
            MapFileResponse(result.File),
            result.IsReplay,
            result.Returns.Select(MapReturnResponse).ToArray(),
            result.Nocs.Select(n => MapNocResponse(n, currentEasternDate)).ToArray(),
            result.Settlements.Select(MapSettlementResponse).ToArray(),
            result.HoldsCreatedCount,
            result.SettledBatchIds);

        return result.IsReplay
            ? Ok(response)
            : CreatedAtAction(nameof(GetFileById), new { inboundFileId = response.File.Id }, response);
    }

    [HttpGet("files")]
    [ProducesResponseType<PagedResponse<AchInboundFileResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchInboundFileResponse>>> ListFiles(
        [FromQuery] string? status,
        [FromQuery] string? fileType,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchInboundFileListFilter filter = new(
            ParseOptionalFileStatus(status),
            ParseOptionalFileType(fileType));

        PagedResult<AchInboundFileRecord> page = await _inboundService.ListFilesAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchInboundFileResponse>(
            page.Items.Select(MapFileResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("files/{inboundFileId:guid}")]
    [ProducesResponseType<AchInboundFileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchInboundFileResponse>> GetFileById(
        Guid inboundFileId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchInboundFileRecord file = await _inboundService.GetFileByIdAsync(inboundFileId, clientId, cancellationToken);
        return Ok(MapFileResponse(file));
    }

    [HttpPost("settlements/confirm")]
    [ProducesResponseType<ConfirmAchSettlementsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ConfirmAchSettlementsResponse>> ConfirmSettlements(
        [FromBody] ConfirmAchSettlementsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        ConfirmAchSettlementsResult result = await _inboundService.ConfirmSettlementsAsync(
            new ConfirmAchSettlementsInput(
                request.AchGeneratedFileId,
                request.AchBatchId,
                request.PaymentIds,
                request.TraceNumbers,
                request.SettlementDate,
                request.OdfiReferenceId),
            clientId,
            cancellationToken);

        return Ok(new ConfirmAchSettlementsResponse(
            result.SettledCount,
            result.AlreadySettledCount,
            result.SkippedCount,
            result.SettledBatchIds,
            result.Settlements.Select(MapSettlementResponse).ToArray()));
    }

    [HttpGet("settlements")]
    [ProducesResponseType<PagedResponse<AchSettlementResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchSettlementResponse>>> ListSettlements(
        [FromQuery] Guid? achInboundFileId,
        [FromQuery] Guid? achGeneratedFileId,
        [FromQuery] Guid? achBatchId,
        [FromQuery] Guid? achPaymentId,
        [FromQuery] string? matchStatus,
        [FromQuery] DateOnly? settlementDateFrom,
        [FromQuery] DateOnly? settlementDateTo,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        RejectAccountTokenIdInQuery();

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchSettlementListFilter filter = new(
            achInboundFileId,
            achGeneratedFileId,
            achBatchId,
            achPaymentId,
            ParseOptionalMatchStatus(matchStatus),
            settlementDateFrom,
            settlementDateTo);

        PagedResult<AchSettlementRecord> page = await _inboundService.ListSettlementsAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchSettlementResponse>(
            page.Items.Select(MapSettlementResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("settlements/{settlementId:guid}")]
    [ProducesResponseType<AchSettlementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchSettlementResponse>> GetSettlementById(
        Guid settlementId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchSettlementRecord settlement = await _inboundService.GetSettlementByIdAsync(settlementId, clientId, cancellationToken);
        return Ok(MapSettlementResponse(settlement));
    }

    [HttpGet("returns")]
    [ProducesResponseType<PagedResponse<AchReturnResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchReturnResponse>>> ListReturns(
        [FromQuery] Guid? achInboundFileId,
        [FromQuery] Guid? achPaymentId,
        [FromQuery] string? returnReasonCode,
        [FromQuery] string? returnCategory,
        [FromQuery] string? status,
        [FromQuery] string? matchStatus,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        RejectAccountTokenIdInQuery();

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchReturnListFilter filter = new(
            achInboundFileId,
            achPaymentId,
            returnReasonCode,
            ParseOptionalReturnCategory(returnCategory),
            ParseOptionalReturnStatus(status),
            ParseOptionalMatchStatus(matchStatus));

        PagedResult<AchReturnRecord> page = await _inboundService.ListReturnsAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchReturnResponse>(
            page.Items.Select(MapReturnResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("returns/{returnId:guid}")]
    [ProducesResponseType<AchReturnResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchReturnResponse>> GetReturnById(
        Guid returnId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchReturnRecord record = await _inboundService.GetReturnByIdAsync(returnId, clientId, cancellationToken);
        return Ok(MapReturnResponse(record));
    }

    [HttpPost("returns/{returnId:guid}/resolve")]
    [ProducesResponseType<AchReturnResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchReturnResponse>> ResolveReturn(
        Guid returnId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ResolveAchReturnRequest? request,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchReturnRecord resolved = await _inboundService.ResolveReturnAsync(
            returnId,
            request?.ResolutionNotes,
            clientId,
            cancellationToken);

        return Ok(MapReturnResponse(resolved));
    }

    [HttpGet("nocs")]
    [ProducesResponseType<PagedResponse<AchNotificationOfChangeResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchNotificationOfChangeResponse>>> ListNocs(
        [FromQuery] Guid? achInboundFileId,
        [FromQuery] Guid? achPaymentId,
        [FromQuery] string? changeCode,
        [FromQuery] string? status,
        [FromQuery] string? matchStatus,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        RejectAccountTokenIdInQuery();

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchNocListFilter filter = new(
            achInboundFileId,
            achPaymentId,
            changeCode,
            ParseOptionalNocStatus(status),
            ParseOptionalMatchStatus(matchStatus));

        PagedResult<AchNotificationOfChangeRecord> page = await _inboundService.ListNocsAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        DateOnly currentEasternDate = GetCurrentEasternDate();
        return Ok(new PagedResponse<AchNotificationOfChangeResponse>(
            page.Items.Select(n => MapNocResponse(n, currentEasternDate)).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("nocs/{nocId:guid}")]
    [ProducesResponseType<AchNotificationOfChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchNotificationOfChangeResponse>> GetNocById(
        Guid nocId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchNotificationOfChangeRecord noc = await _inboundService.GetNocByIdAsync(nocId, clientId, cancellationToken);
        return Ok(MapNocResponse(noc, GetCurrentEasternDate()));
    }

    [HttpPost("nocs/{nocId:guid}/apply")]
    [ProducesResponseType<ApplyAchNocResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApplyAchNocResponse>> ApplyNoc(
        Guid nocId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplyAchNocRequest? request,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        ApplyAchNocResult result = await _inboundService.ApplyNocAsync(
            nocId,
            request?.ResolutionNotes,
            clientId,
            cancellationToken);

        return Ok(new ApplyAchNocResponse(
            MapNocResponse(result.Noc, GetCurrentEasternDate()),
            result.AccountTokenUpdated,
            result.ReleasedHoldIds));
    }

    [HttpPost("nocs/{nocId:guid}/dismiss")]
    [ProducesResponseType<AchNotificationOfChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchNotificationOfChangeResponse>> DismissNoc(
        Guid nocId,
        [FromBody] DismissAchNocRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchNotificationOfChangeRecord dismissed = await _inboundService.DismissNocAsync(
            nocId,
            request.Reason,
            clientId,
            cancellationToken);

        return Ok(MapNocResponse(dismissed, GetCurrentEasternDate()));
    }

    [HttpGet("holds")]
    [ProducesResponseType<PagedResponse<AchComplianceHoldResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchComplianceHoldResponse>>> ListHolds(
        [FromQuery] string? holdType,
        [FromQuery] string? status,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromQuery] string? direction,
        CancellationToken cancellationToken)
    {
        RejectAccountTokenIdInQuery();

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(pageSize, cursor, direction);

        AchComplianceHoldListFilter filter = new(
            ParseOptionalHoldType(holdType),
            ParseOptionalHoldStatus(status));

        PagedResult<AchComplianceHoldRecord> page = await _inboundService.ListHoldsAsync(
            clientId,
            filter,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchComplianceHoldResponse>(
            page.Items.Select(MapHoldResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpGet("holds/{holdId:guid}")]
    [ProducesResponseType<AchComplianceHoldResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AchComplianceHoldResponse>> GetHoldById(
        Guid holdId,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchComplianceHoldRecord hold = await _inboundService.GetHoldByIdAsync(holdId, clientId, cancellationToken);
        return Ok(MapHoldResponse(hold));
    }

    [HttpPost("holds/search")]
    [ProducesResponseType<PagedResponse<AchComplianceHoldResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResponse<AchComplianceHoldResponse>>> SearchHolds(
        [FromBody] SearchAchComplianceHoldsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        PageRequest pageRequest = PaginationQueryParser.Parse(request.PageSize, request.Cursor, request.Direction);

        SearchAchComplianceHoldsInput input = new(
            request.AccountTokenId,
            ParseOptionalHoldType(request.HoldType),
            ParseOptionalHoldStatus(request.Status));

        PagedResult<AchComplianceHoldRecord> page = await _inboundService.SearchHoldsAsync(
            input,
            clientId,
            pageRequest,
            cancellationToken);

        return Ok(new PagedResponse<AchComplianceHoldResponse>(
            page.Items.Select(MapHoldResponse).ToArray(),
            page.NextCursor,
            page.HasMore,
            page.PageSize));
    }

    [HttpPost("holds/{holdId:guid}/release")]
    [ProducesResponseType<AchComplianceHoldResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchComplianceHoldResponse>> ReleaseHold(
        Guid holdId,
        [FromBody] ReleaseAchComplianceHoldRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchComplianceHoldRecord released = await _inboundService.ReleaseHoldAsync(
            holdId,
            request.ReleaseReason,
            clientId,
            cancellationToken);

        return Ok(MapHoldResponse(released));
    }

    [HttpGet("return-rates")]
    [ProducesResponseType<AchReturnRatesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AchReturnRatesResponse>> GetReturnRates(
        [FromQuery] int? windowDays,
        CancellationToken cancellationToken)
    {
        string clientId = _currentClientAccessor.GetRequiredClientId();
        AchReturnRatesRecord rates = await _inboundService.GetReturnRatesAsync(clientId, windowDays, cancellationToken);

        return Ok(new AchReturnRatesResponse(
            rates.ClientId,
            rates.WindowDays,
            rates.WindowStartUtc,
            rates.WindowEndUtc,
            rates.EvaluatedAtUtc,
            rates.TotalDebitEntryCount,
            rates.TotalDebitAmountCents,
            rates.UnauthorizedReturnCount,
            rates.UnauthorizedReturnAmountCents,
            rates.UnauthorizedReturnRatePercent,
            rates.UnauthorizedThresholdPercent,
            rates.UnauthorizedThresholdExceeded,
            rates.AdministrativeReturnCount,
            rates.AdministrativeReturnAmountCents,
            rates.AdministrativeReturnRatePercent,
            rates.AdministrativeThresholdPercent,
            rates.AdministrativeThresholdExceeded,
            rates.OverallReturnCount,
            rates.OverallReturnAmountCents,
            rates.OverallReturnRatePercent,
            rates.OverallThresholdPercent,
            rates.OverallThresholdExceeded,
            rates.AnyThresholdExceeded));
    }

    private void RejectAccountTokenIdInQuery()
    {
        if (Request.Query.Keys.Any(static key =>
                string.Equals(key, "accountTokenId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "account_token_id", StringComparison.OrdinalIgnoreCase)))
        {
            throw new BusinessRuleViolationException(
                "Invalid query filter.",
                [
                    new BusinessRuleViolation(
                        "accountTokenId",
                        "ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED",
                        "accountTokenId must never be passed in query strings.")
                ]);
        }
    }

    private DateOnly GetCurrentEasternDate()
    {
        return _bankingCalendar.GetSchedule(_timeProvider.GetUtcNow()).CurrentEasternDate;
    }

    private static AchInboundFileResponse MapFileResponse(AchInboundFileRecord file)
    {
        return new AchInboundFileResponse(
            file.Id,
            file.FileName,
            file.ContentSha256,
            file.FileType switch
            {
                AchInboundFileType.Return => "RETURN",
                AchInboundFileType.Noc => "NOC",
                AchInboundFileType.Settlement => "SETTLEMENT",
                AchInboundFileType.Mixed => "MIXED",
                _ => "UNKNOWN"
            },
            file.Status == AchInboundFileStatus.Processed ? "PROCESSED" : "FAILED",
            file.ImmediateDestination,
            file.ImmediateOrigin,
            file.FileCreationDate,
            file.FileCreationTime,
            file.FileIdModifier,
            file.BatchCount,
            file.BlockCount,
            file.EntryAddendaCount,
            file.EntryHash,
            file.TotalDebitCents,
            file.TotalCreditCents,
            file.ReturnCount,
            file.NocCount,
            file.SettlementCount,
            file.MatchedEntryCount,
            file.UnmatchedEntryCount,
            file.ErrorCode,
            file.ErrorMessage,
            file.ProcessedAtUtc,
            file.CreatedAtUtc,
            file.CreatedBy,
            file.UpdatedAtUtc,
            file.UpdatedBy);
    }

    private static AchReturnResponse MapReturnResponse(AchReturnRecord ret)
    {
        return new AchReturnResponse(
            ret.Id,
            ret.AchInboundFileId,
            ret.AchPaymentId,
            ret.AccountTokenId,
            ret.AchBatchId,
            ret.AchGeneratedFileId,
            ret.OriginalTraceNumber,
            ret.ReturnTraceNumber,
            ret.ReturnReasonCode,
            ret.ReturnCategory switch
            {
                AchReturnCategory.Unauthorized => "UNAUTHORIZED",
                AchReturnCategory.Administrative => "ADMINISTRATIVE",
                _ => "OTHER"
            },
            ret.TransactionCode,
            ret.PaymentDirection == AchPaymentDirection.Debit ? "DEBIT" : "CREDIT",
            ret.AmountCents,
            ret.DateOfDeath,
            ret.OriginalRdfiIdentification,
            ret.AddendaInformation,
            FormatMatchStatus(ret.MatchStatus),
            ret.Status == AchReturnStatus.Open ? "OPEN" : "RESOLVED",
            ret.ResolvedAtUtc,
            ret.ResolvedBy,
            ret.ResolutionNotes,
            ret.CreatedAtUtc,
            ret.CreatedBy,
            ret.UpdatedAtUtc,
            ret.UpdatedBy);
    }

    private static AchNotificationOfChangeResponse MapNocResponse(
        AchNotificationOfChangeRecord noc,
        DateOnly currentEasternDate)
    {
        bool isOverdue = noc.Status == AchNocStatus.Pending && currentEasternDate > noc.ComplianceDeadlineDate;
        return new AchNotificationOfChangeResponse(
            noc.Id,
            noc.AchInboundFileId,
            noc.AchPaymentId,
            noc.AccountTokenId,
            noc.OriginalTraceNumber,
            noc.NocTraceNumber,
            noc.ChangeCode,
            noc.OriginalRdfiIdentification,
            noc.MaskedCorrectedAccountNumber,
            noc.CorrectedRoutingNumber,
            noc.CorrectedAccountType switch
            {
                AccountType.Checking => "CHECKING",
                AccountType.Savings => "SAVINGS",
                _ => null
            },
            noc.CorrectedTransactionCode,
            noc.MaskedCorrectedDataSummary,
            noc.ComplianceDeadlineDate,
            isOverdue,
            FormatMatchStatus(noc.MatchStatus),
            noc.Status switch
            {
                AchNocStatus.Pending => "PENDING",
                AchNocStatus.Applied => "APPLIED",
                _ => "DISMISSED"
            },
            noc.AppliedAtUtc,
            noc.AppliedBy,
            noc.DismissedAtUtc,
            noc.DismissedBy,
            noc.ResolutionNotes,
            noc.CreatedAtUtc,
            noc.CreatedBy,
            noc.UpdatedAtUtc,
            noc.UpdatedBy);
    }

    private static AchSettlementResponse MapSettlementResponse(AchSettlementRecord settlement)
    {
        return new AchSettlementResponse(
            settlement.Id,
            settlement.AchInboundFileId,
            settlement.AchPaymentId,
            settlement.AchBatchId,
            settlement.AchGeneratedFileId,
            settlement.TraceNumber,
            settlement.AmountCents,
            settlement.SettlementDate,
            settlement.Source == AchSettlementSource.InboundFile ? "INBOUND_FILE" : "MANUAL_CONFIRMATION",
            settlement.OdfiReferenceId,
            FormatMatchStatus(settlement.MatchStatus),
            settlement.CreatedAtUtc,
            settlement.CreatedBy,
            settlement.UpdatedAtUtc,
            settlement.UpdatedBy);
    }

    private static AchComplianceHoldResponse MapHoldResponse(AchComplianceHoldRecord hold)
    {
        return new AchComplianceHoldResponse(
            hold.Id,
            hold.AccountTokenId,
            hold.HoldType switch
            {
                AchComplianceHoldType.UnauthorizedReturn => AchInboundConstants.HoldTypeUnauthorizedReturn,
                AchComplianceHoldType.StopPayment => AchInboundConstants.HoldTypeStopPayment,
                AchComplianceHoldType.ReinitiationBlocked => AchInboundConstants.HoldTypeReinitiationBlocked,
                _ => AchInboundConstants.HoldTypeNocCorrectionRequired
            },
            hold.ReasonCode,
            hold.BlocksDebits,
            hold.BlocksCredits,
            hold.Status == AchComplianceHoldStatus.Active ? "ACTIVE" : "RELEASED",
            hold.SourceReturnId,
            hold.SourceNocId,
            hold.ReleasedAtUtc,
            hold.ReleasedBy,
            hold.ReleaseReason,
            hold.CreatedAtUtc,
            hold.CreatedBy,
            hold.UpdatedAtUtc,
            hold.UpdatedBy);
    }

    private static string FormatMatchStatus(AchInboundMatchStatus status)
    {
        return status switch
        {
            AchInboundMatchStatus.Matched => "MATCHED",
            AchInboundMatchStatus.Unmatched => "UNMATCHED",
            AchInboundMatchStatus.InvalidPaymentState => "INVALID_PAYMENT_STATE",
            _ => "ALREADY_PROCESSED"
        };
    }

    private static AchInboundFileStatus? ParseOptionalFileStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "PROCESSED" => AchInboundFileStatus.Processed,
            "FAILED" => AchInboundFileStatus.Failed,
            _ => throw InvalidFilter("status", "INVALID_INBOUND_FILE_STATUS", "Status must be PROCESSED or FAILED.")
        };
    }

    private static AchInboundFileType? ParseOptionalFileType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "RETURN" => AchInboundFileType.Return,
            "NOC" => AchInboundFileType.Noc,
            "SETTLEMENT" => AchInboundFileType.Settlement,
            "MIXED" => AchInboundFileType.Mixed,
            "UNKNOWN" => AchInboundFileType.Unknown,
            _ => throw InvalidFilter("fileType", "INVALID_INBOUND_FILE_TYPE", "File type must be RETURN, NOC, SETTLEMENT, MIXED, or UNKNOWN.")
        };
    }

    private static AchInboundMatchStatus? ParseOptionalMatchStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "MATCHED" => AchInboundMatchStatus.Matched,
            "UNMATCHED" => AchInboundMatchStatus.Unmatched,
            "INVALID_PAYMENT_STATE" => AchInboundMatchStatus.InvalidPaymentState,
            "ALREADY_PROCESSED" => AchInboundMatchStatus.AlreadyProcessed,
            _ => throw InvalidFilter("matchStatus", "INVALID_MATCH_STATUS", "Match status must be MATCHED, UNMATCHED, INVALID_PAYMENT_STATE, or ALREADY_PROCESSED.")
        };
    }

    private static AchReturnCategory? ParseOptionalReturnCategory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "UNAUTHORIZED" => AchReturnCategory.Unauthorized,
            "ADMINISTRATIVE" => AchReturnCategory.Administrative,
            "OTHER" => AchReturnCategory.Other,
            _ => throw InvalidFilter("returnCategory", "INVALID_RETURN_CATEGORY", "Return category must be UNAUTHORIZED, ADMINISTRATIVE, or OTHER.")
        };
    }

    private static AchReturnStatus? ParseOptionalReturnStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "OPEN" => AchReturnStatus.Open,
            "RESOLVED" => AchReturnStatus.Resolved,
            _ => throw InvalidFilter("status", "INVALID_RETURN_STATUS", "Return status must be OPEN or RESOLVED.")
        };
    }

    private static AchNocStatus? ParseOptionalNocStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "PENDING" => AchNocStatus.Pending,
            "APPLIED" => AchNocStatus.Applied,
            "DISMISSED" => AchNocStatus.Dismissed,
            _ => throw InvalidFilter("status", "INVALID_NOC_STATUS", "NOC status must be PENDING, APPLIED, or DISMISSED.")
        };
    }

    private static AchComplianceHoldType? ParseOptionalHoldType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            AchInboundConstants.HoldTypeUnauthorizedReturn => AchComplianceHoldType.UnauthorizedReturn,
            AchInboundConstants.HoldTypeStopPayment => AchComplianceHoldType.StopPayment,
            AchInboundConstants.HoldTypeReinitiationBlocked => AchComplianceHoldType.ReinitiationBlocked,
            AchInboundConstants.HoldTypeNocCorrectionRequired => AchComplianceHoldType.NocCorrectionRequired,
            _ => throw InvalidFilter("holdType", "INVALID_HOLD_TYPE", "Hold type must be UNAUTHORIZED_RETURN, STOP_PAYMENT, REINITIATION_BLOCKED, or NOC_CORRECTION_REQUIRED.")
        };
    }

    private static AchComplianceHoldStatus? ParseOptionalHoldStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "ACTIVE" => AchComplianceHoldStatus.Active,
            "RELEASED" => AchComplianceHoldStatus.Released,
            _ => throw InvalidFilter("status", "INVALID_HOLD_STATUS", "Hold status must be ACTIVE or RELEASED.")
        };
    }

    private static BusinessRuleViolationException InvalidFilter(string field, string code, string message)
    {
        return new BusinessRuleViolationException(
            "Invalid filter parameter.",
            [new BusinessRuleViolation(field, code, message)]);
    }
}
