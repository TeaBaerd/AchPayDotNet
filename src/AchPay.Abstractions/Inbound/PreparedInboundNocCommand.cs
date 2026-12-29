using AchPay.Abstractions.AccountTokens;

namespace AchPay.Abstractions.Inbound;

public sealed record PreparedInboundNocCommand(
    Guid Id,
    string OriginalTraceNumber,
    string NocTraceNumber,
    string ChangeCode,
    string OriginalRdfiIdentification,
    string CorrectedDataEncrypted,
    string EncryptionKeyVersion,
    string? MaskedCorrectedAccountNumber,
    string? CorrectedRoutingNumber,
    AccountType? CorrectedAccountType,
    string? CorrectedTransactionCode,
    string MaskedCorrectedDataSummary,
    DateOnly ComplianceDeadlineDate,
    bool TriggersComplianceHold);
