using System.Globalization;
using System.Text;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Payments;
using AchPay.Logic.Inbound;

namespace AchPay.Logic.Tests;

public sealed class NachaInboundFileParserTests
{
    private readonly NachaInboundFileParser _parser = new();

    [Fact]
    public void Parse_ValidReturnFile_WithLfCrlfAndUndelimited_Succeeds()
    {
        string[] lines = BuildReturnFileLines("R10", "021000020000101", "021000020009999", 12500, "26", null, "UNAUTHORIZED");

        foreach (string content in new[]
        {
            string.Join('\n', lines),
            string.Join("\r\n", lines) + "\r\n",
            string.Concat(lines)
        })
        {
            NachaInboundParseResult result = _parser.Parse(content);

            Assert.True(result.IsValid);
            Assert.Equal(AchInboundFileType.Return, result.FileType);
            Assert.Single(result.Returns);
            Assert.Empty(result.Nocs);
            Assert.Empty(result.Settlements);
            Assert.Equal("R10", result.Returns[0].ReturnReasonCode);
            Assert.Equal(AchReturnCategory.Unauthorized, result.Returns[0].ReturnCategory);
            Assert.Equal(AchPaymentDirection.Debit, result.Returns[0].PaymentDirection);
            Assert.Equal(12500L, result.Returns[0].AmountCents);
            Assert.Equal("021000020000101", result.Returns[0].OriginalTraceNumber);
            Assert.Equal("021000020009999", result.Returns[0].ReturnTraceNumber);
            Assert.Equal("UNAUTHORIZED", result.Returns[0].AddendaInformation);
        }
    }

    [Theory]
    [InlineData("R01", AchReturnCategory.Other)]
    [InlineData("R02", AchReturnCategory.Administrative)]
    [InlineData("R03", AchReturnCategory.Administrative)]
    [InlineData("R04", AchReturnCategory.Administrative)]
    [InlineData("R05", AchReturnCategory.Unauthorized)]
    [InlineData("R07", AchReturnCategory.Unauthorized)]
    [InlineData("R08", AchReturnCategory.Other)]
    [InlineData("R10", AchReturnCategory.Unauthorized)]
    [InlineData("R11", AchReturnCategory.Unauthorized)]
    [InlineData("R29", AchReturnCategory.Unauthorized)]
    [InlineData("R51", AchReturnCategory.Unauthorized)]
    [InlineData("R85", AchReturnCategory.Other)]
    public void Parse_ReturnCodes_CategorizesCorrectly(string reasonCode, AchReturnCategory expectedCategory)
    {
        string[] lines = BuildReturnFileLines(reasonCode, "021000020000101", "021000020009999", 5000, "26", "261220", "NOTE");
        NachaInboundParseResult result = _parser.Parse(string.Join('\n', lines));

        Assert.True(result.IsValid);
        Assert.Equal(reasonCode, result.Returns[0].ReturnReasonCode);
        Assert.Equal(expectedCategory, result.Returns[0].ReturnCategory);
        Assert.Equal(new DateOnly(2026, 12, 20), result.Returns[0].DateOfDeath);
    }

    [Fact]
    public void Parse_ValidNocCorFile_AllChangeCodesC01ToC13_Succeed()
    {
        (string Code, string Corrected)[] cases =
        [
            ("C01", "9876543210       ".PadRight(29)),
            ("C02", "021000021".PadRight(29)),
            ("C03", "021000021   9876543210       "),
            ("C04", "JANE DOE              ".PadRight(29)),
            ("C05", "32".PadRight(29)),
            ("C06", "9876543210          32".PadRight(29)),
            ("C07", "0210000219876543210       32 "),
            ("C08", "FOREIGN DFI 12345".PadRight(29)),
            ("C09", "NEW-INDIV-ID-99".PadRight(29)),
            ("C10", "NEW COMPANY NAME".PadRight(29)),
            ("C11", "1234567890".PadRight(29)),
            ("C12", "NEW CO AND ID".PadRight(29)),
            ("C13", " ".PadRight(29))
        ];

        foreach ((string code, string corrected) in cases)
        {
            string[] lines = BuildNocFileLines(code, corrected, 0L);
            NachaInboundParseResult result = _parser.Parse(string.Join('\n', lines));

            Assert.True(result.IsValid, $"Expected {code} to be valid, got: {string.Join(", ", result.Errors.Select(e => e.Code))}");
            Assert.Equal(AchInboundFileType.Noc, result.FileType);
            Assert.Single(result.Nocs);
            Assert.Equal(code, result.Nocs[0].ChangeCode);
        }
    }

    [Fact]
    public void Parse_NonZeroDollarCorNoc_Rejected()
    {
        string[] lines = BuildNocFileLines("C03", "021000021   9876543210       ", 100L);
        NachaInboundParseResult result = _parser.Parse(string.Join('\n', lines));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, static e => e.Code == "NOC_MUST_BE_ZERO_DOLLAR");
    }

    [Fact]
    public void Parse_InvalidBlockingPadding_Hash_Totals_AndNonAscii_RejectedWithoutPiiLeak()
    {
        const string sensitiveAccount = "9988776655443322";
        string[] lines = BuildReturnFileLines("R01", "021000020000101", "021000020009999", 1000, "26", null, null, sensitiveAccount);

        // Corrupt padding line.
        string[] badPadding = (string[])lines.Clone();
        badPadding[^1] = "8".PadRight(94, '9');
        NachaInboundParseResult paddingResult = _parser.Parse(string.Join('\n', badPadding));
        Assert.False(paddingResult.IsValid);
        Assert.Contains(paddingResult.Errors, static e => e.Code == "INVALID_PADDING_RECORD");
        Assert.DoesNotContain(sensitiveAccount, string.Join(' ', paddingResult.Errors.Select(static e => e.Message)), StringComparison.Ordinal);

        // Corrupt entry hash in batch control.
        string[] badHash = (string[])lines.Clone();
        badHash[4] = ReplaceSlice(badHash[4], 10, "9999999999");
        NachaInboundParseResult hashResult = _parser.Parse(string.Join('\n', badHash));
        Assert.False(hashResult.IsValid);
        Assert.Contains(hashResult.Errors, static e => e.Code == "BATCH_ENTRY_HASH_MISMATCH");

        // Corrupt debit total in file control.
        string[] badTotal = (string[])lines.Clone();
        badTotal[5] = ReplaceSlice(badTotal[5], 31, "000000009999");
        NachaInboundParseResult totalResult = _parser.Parse(string.Join('\n', badTotal));
        Assert.False(totalResult.IsValid);
        Assert.Contains(totalResult.Errors, static e => e.Code == "FILE_DEBIT_TOTAL_MISMATCH");

        // Non-ASCII character rejected without echoing raw record.
        string[] nonAscii = (string[])lines.Clone();
        nonAscii[2] = ReplaceSlice(nonAscii[2], 54, "JANE\u00E9DOE              ");
        NachaInboundParseResult asciiResult = _parser.Parse(string.Join('\n', nonAscii));
        Assert.False(asciiResult.IsValid);
        Assert.Contains(asciiResult.Errors, static e => e.Code == "NON_ASCII_CHARACTER");
        Assert.DoesNotContain(sensitiveAccount, string.Join(' ', asciiResult.Errors.Select(static e => e.Message)), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_EntryHashMod10To10WrapAround_AndSettlementFile_Succeed()
    {
        // Two RDFI IDs whose sum exceeds 9,999,999,999 (mod 10^10 wrap).
        const string rdfi1 = "90000000";
        const string rdfi2 = "20000000";
        string wrappedHash = (((long.Parse(rdfi1, CultureInfo.InvariantCulture) + long.Parse(rdfi2, CultureInfo.InvariantCulture)) % 10_000_000_000L)).ToString("D10", CultureInfo.InvariantCulture);

        List<string> lines =
        [
            BuildFileHeader(" 021000021", "1234567890", "261228", "1200", "A"),
            BuildBatchHeader("200", "CCD", "1234567890", "261228", "02100002", 1),
            BuildEntryDetail("27", rdfi1, "0", "111222333", 5000, "ACME CORP", "0", "021000020000001"),
            BuildEntryDetail("22", rdfi2, "0", "444555666", 7000, "BETA CORP", "0", "021000020000002"),
            BuildBatchControl("200", 2, wrappedHash, 5000, 7000, "1234567890", "02100002", 1),
            BuildFileControl(1, 1, 2, wrappedHash, 5000, 7000)
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        NachaInboundParseResult result = _parser.Parse(string.Join('\n', lines));
        Assert.True(result.IsValid);
        Assert.Equal(AchInboundFileType.Settlement, result.FileType);
        Assert.Equal(2, result.Settlements.Count);
        Assert.Equal(wrappedHash, result.FileControl!.EntryHash);
    }

    internal static string[] BuildReturnFileLines(
        string reasonCode,
        string originalTraceNumber,
        string returnTraceNumber,
        long amountCents,
        string txCode,
        string? dateOfDeath,
        string? addendaInfo,
        string accountNumber = "1234567890")
    {
        const string rdfi = "02100002";
        string entryHash = "0002100002";
        bool isDebit = txCode is "26" or "36";
        long debit = isDebit ? amountCents : 0L;
        long credit = isDebit ? 0L : amountCents;
        string svc = isDebit ? "225" : "220";

        List<string> lines =
        [
            BuildFileHeader(" 021000021", "1234567890", "261228", "1200", "A"),
            BuildBatchHeader(svc, "PPD", "1234567890", "261228", rdfi, 1),
            BuildEntryDetail(txCode, rdfi, "1", accountNumber, amountCents, "TEST USER", "1", returnTraceNumber),
            BuildReturnAddenda(reasonCode, originalTraceNumber, dateOfDeath, rdfi, addendaInfo, returnTraceNumber),
            BuildBatchControl(svc, 2, entryHash, debit, credit, "1234567890", rdfi, 1),
            BuildFileControl(1, 1, 2, entryHash, debit, credit)
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return lines.ToArray();
    }

    internal static string[] BuildNocFileLines(string changeCode, string correctedData29, long amountCents)
    {
        const string rdfi = "02100002";
        string entryHash = "0002100002";
        List<string> lines =
        [
            BuildFileHeader(" 021000021", "1234567890", "261228", "1200", "A"),
            BuildBatchHeader("220", "COR", "1234567890", "261228", rdfi, 1),
            BuildEntryDetail("21", rdfi, "1", "1234567890", amountCents, "TEST USER", "1", "021000020008888"),
            BuildNocAddenda(changeCode, "021000020000101", rdfi, correctedData29, "021000020008888"),
            BuildBatchControl("220", 2, entryHash, 0, amountCents, "1234567890", rdfi, 1),
            BuildFileControl(1, 1, 2, entryHash, 0, amountCents)
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return lines.ToArray();
    }

    private static string BuildFileHeader(string dest, string origin, string date, string time, string mod)
    {
        return $"101{dest.PadRight(10)[..10]}{origin.PadRight(10)[..10]}{date}{time}{mod}094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}";
    }

    private static string BuildBatchHeader(string svc, string sec, string companyId, string effDate, string odfi, int batchNumber)
    {
        return $"5{svc}{"COMPANY".PadRight(16)}{"".PadRight(20)}{companyId.PadRight(10)[..10]}{sec}{"PAYROLL".PadRight(10)}{"".PadRight(6)}{effDate}   1{odfi}{batchNumber:D7}";
    }

    private static string BuildEntryDetail(string txCode, string rdfi, string checkDigit, string acct, long amountCents, string name, string addendaInd, string trace)
    {
        return $"6{txCode}{rdfi}{checkDigit}{acct.PadRight(17)[..17]}{amountCents:D10}{"".PadRight(15)}{name.PadRight(22)[..22]}  {addendaInd}{trace}";
    }

    private static string BuildReturnAddenda(string reason, string origTrace, string? dod, string origRdfi, string? info, string trace)
    {
        return $"799{reason}{origTrace}{(dod ?? "      ").PadRight(6)[..6]}{origRdfi}{(info ?? string.Empty).PadRight(44)[..44]}{trace}";
    }

    private static string BuildNocAddenda(string changeCode, string origTrace, string origRdfi, string corrected29, string trace)
    {
        return $"798{changeCode}{origTrace}      {origRdfi}{corrected29.PadRight(29)[..29]}{"".PadRight(15)}{trace}";
    }

    private static string BuildBatchControl(string svc, int count, string hash, long debit, long credit, string companyId, string odfi, int batchNumber)
    {
        return $"8{svc}{count:D6}{hash}{debit:D12}{credit:D12}{companyId.PadRight(10)[..10]}{"".PadRight(25)}{odfi}{batchNumber:D7}";
    }

    private static string BuildFileControl(int batches, int blocks, int entries, string hash, long debit, long credit)
    {
        return $"9{batches:D6}{blocks:D6}{entries:D8}{hash}{debit:D12}{credit:D12}{"".PadRight(39)}";
    }

    private static string ReplaceSlice(string input, int start, string replacement)
    {
        StringBuilder sb = new(input);
        for (int i = 0; i < replacement.Length; i++)
        {
            sb[start + i] = replacement[i];
        }

        return sb.ToString();
    }
}
