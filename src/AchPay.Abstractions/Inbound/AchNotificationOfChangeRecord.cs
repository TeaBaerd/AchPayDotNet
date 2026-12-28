using AchPay.Abstractions.AccountTokens;

namespace AchPay.Abstractions.Inbound;

public sealed record AchNotificationOfChangeRecord(
    Guid Id,
    Guid AchInboundFileId,
    Guid? AchPaymentId,
    Guid? AccountTokenId,
    string OriginalTraceNumber,
    string NocTraceNumber,
    string ChangeCode,
    string OriginalRdfiIdentification,
    string? MaskedCorrectedAccountNumber,
    string? CorrectedRoutingNumber,
    AccountType? CorrectedAccountType,
    string? CorrectedTransactionCode,
    string MaskedCorrectedDataSummary,
    DateOnly ComplianceDeadlineDate,
    AchInboundMatchStatus MatchStatus,
    AchNocStatus Status,
    DateTimeOffset? AppliedAtUtc,
    string? AppliedBy,
    DateTimeOffset? DismissedAtUtc,
    string? DismissedBy,
    string? ResolutionNotes,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
