namespace AchPay.Abstractions.Inbound;

public interface INachaInboundFileParser
{
    NachaInboundParseResult Parse(string rawContent);
}
