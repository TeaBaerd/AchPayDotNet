namespace AchPay.Abstractions.Inbound;

public sealed record AchNotificationOfChangeEncryptedRecord(
    Guid Id,
    Guid AchInboundFileId,
    Guid? AchPaymentId,
    Guid? AccountTokenId,
    string ChangeCode,
    string CorrectedDataEncrypted,
    string EncryptionKeyVersion,
    AchInboundMatchStatus MatchStatus,
    AchNocStatus Status,
    string CreatedBy);
