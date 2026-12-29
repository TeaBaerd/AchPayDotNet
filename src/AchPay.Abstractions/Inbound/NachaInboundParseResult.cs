using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Inbound;

public sealed record NachaInboundParseResult(
    bool IsValid,
    AchInboundFileType FileType,
    NachaInboundFileHeaderInfo? FileHeader,
    NachaInboundFileControlInfo? FileControl,
    IReadOnlyList<ParsedInboundReturnEntry> Returns,
    IReadOnlyList<ParsedInboundNocEntry> Nocs,
    IReadOnlyList<ParsedInboundSettlementEntry> Settlements,
    IReadOnlyList<BusinessRuleViolation> Errors);
