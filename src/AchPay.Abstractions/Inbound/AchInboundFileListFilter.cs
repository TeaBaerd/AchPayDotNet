namespace AchPay.Abstractions.Inbound;

public sealed record AchInboundFileListFilter(
    AchInboundFileStatus? Status,
    AchInboundFileType? FileType);
