using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class NachaFileGeneratorTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 28, 14, 15, 0, TimeSpan.Zero);

    private static AesGcmAeadEncryptionService CreateEncryptionService()
    {
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        IOptions<AeadEncryptionOptions> options = Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{key}"
        });
        return new AesGcmAeadEncryptionService(new EnvironmentKeyRingProvider(options));
    }

    private static async Task<AccountTokenEncryptedRecord> CreateEncryptedTokenAsync(
        AesGcmAeadEncryptionService encryption,
        string accountNumber,
        string routingNumber,
        AccountType accountType = AccountType.Checking,
        string holderName = "Alice Example",
        string clientId = "client-a")
    {
        Guid tokenId = Guid.NewGuid();
        EncryptedPayload encrypted = await encryption.EncryptStringAsync(
            accountNumber,
            new AeadContext(AeadDomains.AchAccountToken, tokenId.ToString("D")));

        string lastFour = accountNumber.Length <= 4 ? accountNumber : accountNumber[^4..];
        return new AccountTokenEncryptedRecord(
            tokenId,
            encrypted.Ciphertext,
            encrypted.KeyVersion,
            lastFour,
            routingNumber,
            accountType,
            holderName,
            BaseUtc,
            clientId);
    }

    [Fact]
    public async Task GenerateAsync_ProducesExact94CharPpdAndCtxRecordsWithBlockingPadding()
    {
        AesGcmAeadEncryptionService encryption = CreateEncryptionService();
        NachaFileGenerator generator = new(encryption);

        AccountTokenEncryptedRecord tok1 = await CreateEncryptedTokenAsync(encryption, "000123456789", "021000021");
        AccountTokenEncryptedRecord tok2 = await CreateEncryptedTokenAsync(encryption, "987654-321", "011000015", AccountType.Savings, "ACME LLC");

        AchFileHeaderTemplateRecord fileTpl = new(
            Guid.NewGuid(),
            " 021000021",
            "0123456789",
            "DEST BANK NAME",
            "ORIG CORP NAME",
            "REF001",
            BaseUtc,
            "client-a");

        AchBatchHeaderTemplateRecord ppdBatchTpl = new(
            Guid.NewGuid(),
            fileTpl.Id,
            "200",
            "ACME CORP",
            "DISC DATA",
            "0001234567",
            "PPD",
            "PAYROLL",
            "122826",
            "00123456",
            BaseUtc,
            "client-a");

        AchBatchHeaderTemplateRecord ctxBatchTpl = new(
            Guid.NewGuid(),
            fileTpl.Id,
            "220",
            "ACME VENDORS",
            null,
            "0001234567",
            "CTX",
            "INVOICES",
            null,
            "00123456",
            BaseUtc,
            "client-a");

        DateOnly effDate = new(2026, 12, 29);
        AchPaymentRecord ppdDebit = new(
            Guid.NewGuid(), "k1", new string('a', 64), ppdBatchTpl.Id, tok1.Id,
            AchPaymentDirection.Debit, AchEntryType.Live, "27", 12345L, false, effDate,
            "INV-1", "Alice Example", "D1", 0, AchPaymentStatus.Pending, 1, null, null,
            BaseUtc, "client-a", BaseUtc, "client-a", []);

        AchPaymentRecord ppdPrenote = new(
            Guid.NewGuid(), "k2", new string('b', 64), ppdBatchTpl.Id, tok1.Id,
            AchPaymentDirection.Credit, AchEntryType.Prenote, "23", 0L, false, effDate,
            null, "Alice Example", null, 0, AchPaymentStatus.Pending, 1, null, null,
            BaseUtc, "client-a", BaseUtc, "client-a", []);

        AchPaymentRecord ctxCredit = new(
            Guid.NewGuid(), "k3", new string('c', 64), ctxBatchTpl.Id, tok2.Id,
            AchPaymentDirection.Credit, AchEntryType.Live, "32", 50000L, false, effDate,
            "VEND-99", "ACME LLC", "01", 2, AchPaymentStatus.Pending, 1, null, null,
            BaseUtc, "client-a", BaseUtc, "client-a",
            [
                new AchPaymentAddendaRecord(Guid.NewGuid(), 2, "05", "LINE TWO"),
                new AchPaymentAddendaRecord(Guid.NewGuid(), 1, "05", "LINE ONE")
            ]);

        NachaFileGenerationRequest request = new(
            fileTpl,
            new DateOnly(2026, 12, 28),
            "0915",
            "A",
            [
                new NachaBatchGenerationInput(Guid.NewGuid(), 1, ppdBatchTpl, effDate,
                [
                    new NachaEntryGenerationInput(ppdDebit, "001234560000001"),
                    new NachaEntryGenerationInput(ppdPrenote, "001234560000002")
                ]),
                new NachaBatchGenerationInput(Guid.NewGuid(), 2, ctxBatchTpl, effDate,
                [
                    new NachaEntryGenerationInput(ctxCredit, "001234560000003")
                ])
            ],
            new Dictionary<Guid, AccountTokenEncryptedRecord>
            {
                [tok1.Id] = tok1,
                [tok2.Id] = tok2
            });

        NachaGeneratedFileOutput output = await generator.GenerateAsync(request);
        string text = Encoding.ASCII.GetString(output.ContentBytes);
        string[] lines = text.Split('\n');

        // Unpadded: 1 + (5 + 6 + 6 + 8) + (5 + 6 + 7 + 7 + 8) + 9 = 11 lines -> padded to 20 lines (2 blocks)
        Assert.Equal(11, 2 + (2 + 2) + (2 + 3));
        Assert.Equal(20, lines.Length);
        Assert.Equal(20, output.TotalLineCount);
        Assert.Equal(2, output.BlockCount);
        Assert.Equal(2, output.BatchCount);
        Assert.Equal(5, output.EntryAddendaCount);
        Assert.All(lines, static line => Assert.Equal(94, line.Length));

        // Record 1: File Header
        Assert.Equal("1", lines[0][..1]);
        Assert.Equal("01", lines[0][1..3]);
        Assert.Equal(" 021000021", lines[0][3..13]);
        Assert.Equal("0123456789", lines[0][13..23]);
        Assert.Equal("261228", lines[0][23..29]);
        Assert.Equal("0915", lines[0][29..33]);
        Assert.Equal("A", lines[0][33..34]);
        Assert.Equal("094", lines[0][34..37]);
        Assert.Equal("10", lines[0][37..39]);
        Assert.Equal("1", lines[0][39..40]);
        Assert.Equal("DEST BANK NAME".PadRight(23), lines[0][40..63]);
        Assert.Equal("ORIG CORP NAME".PadRight(23), lines[0][63..86]);
        Assert.Equal("REF001".PadRight(8), lines[0][86..94]);

        // Record 5: PPD Batch Header
        Assert.Equal("5200", lines[1][..4]);
        Assert.Equal("ACME CORP".PadRight(16), lines[1][4..20]);
        Assert.Equal("DISC DATA".PadRight(20), lines[1][20..40]);
        Assert.Equal("0001234567", lines[1][40..50]);
        Assert.Equal("PPD", lines[1][50..53]);
        Assert.Equal("PAYROLL".PadRight(10), lines[1][53..63]);
        Assert.Equal("122826", lines[1][63..69]);
        Assert.Equal("261229", lines[1][69..75]);
        Assert.Equal("   ", lines[1][75..78]);
        Assert.Equal("1001234560000001", lines[1][78..94]);

        // Record 6: PPD live debit
        Assert.Equal("627021000021", lines[2][..12]);
        Assert.Equal("000123456789".PadRight(17), lines[2][12..29]);
        Assert.Equal("0000012345", lines[2][29..39]);
        Assert.Equal("INV-1".PadRight(15), lines[2][39..54]);
        Assert.Equal("Alice Example".PadRight(22), lines[2][54..76]);
        Assert.Equal("D1", lines[2][76..78]);
        Assert.Equal("0", lines[2][78..79]);
        Assert.Equal("001234560000001", lines[2][79..94]);

        // Record 6: PPD prenote zero-dollar credit
        Assert.Equal("623021000021", lines[3][..12]);
        Assert.Equal("0000000000", lines[3][29..39]);
        Assert.Equal("001234560000002", lines[3][79..94]);

        // Record 8: PPD Batch Control
        long expectedPpdHash = (2100002L + 2100002L) % 10_000_000_000L;
        Assert.Equal("8200", lines[4][..4]);
        Assert.Equal("000002", lines[4][4..10]);
        Assert.Equal(expectedPpdHash.ToString("D10", System.Globalization.CultureInfo.InvariantCulture), lines[4][10..20]);
        Assert.Equal("000000012345", lines[4][20..32]);
        Assert.Equal("000000000000", lines[4][32..44]);
        Assert.Equal("0001234567", lines[4][44..54]);
        Assert.Equal(new string(' ', 25), lines[4][54..79]);
        Assert.Equal("001234560000001", lines[4][79..94]);

        // Record 6: CTX layout (4-digit addenda count + 16-char receiving company name + 2 reserved spaces)
        Assert.Equal("632011000015", lines[6][..12]);
        Assert.Equal("987654-321".PadRight(17), lines[6][12..29]);
        Assert.Equal("0000050000", lines[6][29..39]);
        Assert.Equal("VEND-99".PadRight(15), lines[6][39..54]);
        Assert.Equal("0002", lines[6][54..58]);
        Assert.Equal("ACME LLC".PadRight(16), lines[6][58..74]);
        Assert.Equal("  ", lines[6][74..76]);
        Assert.Equal("01", lines[6][76..78]);
        Assert.Equal("1", lines[6][78..79]);
        Assert.Equal("001234560000003", lines[6][79..94]);

        // Record 7: Addenda ordered by SequenceNumber ASC
        Assert.Equal("705" + "LINE ONE".PadRight(80) + "0001" + "0000003", lines[7]);
        Assert.Equal("705" + "LINE TWO".PadRight(80) + "0002" + "0000003", lines[8]);

        // Record 8: CTX Batch Control (debit-only/credit-only service class 220)
        Assert.Equal("8220", lines[9][..4]);
        Assert.Equal("000003", lines[9][4..10]);
        Assert.Equal("0001100001", lines[9][10..20]);
        Assert.Equal("000000000000", lines[9][20..32]);
        Assert.Equal("000000050000", lines[9][32..44]);
        Assert.Equal("001234560000002", lines[9][79..94]);

        // Record 9: File Control
        long expectedFileHash = (expectedPpdHash + 1100001L) % 10_000_000_000L;
        Assert.Equal("9", lines[10][..1]);
        Assert.Equal("000002", lines[10][1..7]);
        Assert.Equal("000002", lines[10][7..13]);
        Assert.Equal("00000005", lines[10][13..21]);
        Assert.Equal(expectedFileHash.ToString("D10", System.Globalization.CultureInfo.InvariantCulture), lines[10][21..31]);
        Assert.Equal("000000012345", lines[10][31..43]);
        Assert.Equal("000000050000", lines[10][43..55]);
        Assert.Equal(new string(' ', 39), lines[10][55..94]);

        // Blocking padding lines 11..19
        string expectedPad = new('9', 94);
        for (int i = 11; i < 20; i++)
        {
            Assert.Equal(expectedPad, lines[i]);
        }
    }

    [Fact]
    public async Task GenerateAsync_ExactlyTenUnpaddedLines_AddsZeroPaddingLines()
    {
        AesGcmAeadEncryptionService encryption = CreateEncryptionService();
        NachaFileGenerator generator = new(encryption);
        AccountTokenEncryptedRecord token = await CreateEncryptedTokenAsync(encryption, "123456", "021000021");

        AchFileHeaderTemplateRecord fileTpl = new(
            Guid.NewGuid(), " 021000021", "0123456789", "DEST", "ORIG", null, BaseUtc, "client-a");
        AchBatchHeaderTemplateRecord batchTpl = new(
            Guid.NewGuid(), fileTpl.Id, "225", "CORP", null, "0001234567", "PPD", "DEBIT", null, "00123456", BaseUtc, "client-a");

        // 1 (file hdr) + 5 (batch hdr) + 6 entries + 8 (batch ctl) + 9 (file ctl) = 10 lines -> 0 padding lines
        List<NachaEntryGenerationInput> entries = Enumerable.Range(1, 6)
            .Select(i => new NachaEntryGenerationInput(
                new AchPaymentRecord(
                    Guid.NewGuid(), $"k-{i}", new string('d', 64), batchTpl.Id, token.Id,
                    AchPaymentDirection.Debit, AchEntryType.Live, "27", 100L, false, new DateOnly(2026, 12, 29),
                    null, "User", null, 0, AchPaymentStatus.Pending, 1, null, null,
                    BaseUtc, "client-a", BaseUtc, "client-a", []),
                $"00123456000000{i}"))
            .ToList();

        NachaGeneratedFileOutput output = await generator.GenerateAsync(
            new NachaFileGenerationRequest(
                fileTpl,
                new DateOnly(2026, 12, 28),
                "1000",
                "Z",
                [new NachaBatchGenerationInput(Guid.NewGuid(), 1, batchTpl, new DateOnly(2026, 12, 29), entries)],
                new Dictionary<Guid, AccountTokenEncryptedRecord> { [token.Id] = token }));

        string[] lines = Encoding.ASCII.GetString(output.ContentBytes).Split('\n');
        Assert.Equal(10, lines.Length);
        Assert.Equal(1, output.BlockCount);
        Assert.StartsWith("9", lines[9], StringComparison.Ordinal);
        Assert.DoesNotContain(lines, l => l == new string('9', 94));
    }

    [Fact]
    public async Task GenerateAsync_EntryHashWrapsModTenToTheTen()
    {
        AesGcmAeadEncryptionService encryption = CreateEncryptionService();
        NachaFileGenerator generator = new(encryption);
        AccountTokenEncryptedRecord token = await CreateEncryptedTokenAsync(encryption, "55555", "999999991");
        Assert.Equal(9, token.RoutingNumber.Length);

        AchFileHeaderTemplateRecord fileTpl = new(
            Guid.NewGuid(), " 021000021", "0123456789", "DEST", "ORIG", null, BaseUtc, "client-a");
        AchBatchHeaderTemplateRecord batchTpl = new(
            Guid.NewGuid(), fileTpl.Id, "225", "CORP", null, "0001234567", "PPD", "DEBIT", null, "00123456", BaseUtc, "client-a");

        // 101 * 99_999_999 = 10_099_999_899 -> mod 10^10 = 0099999899
        List<NachaEntryGenerationInput> entries = Enumerable.Range(1, 101)
            .Select(i => new NachaEntryGenerationInput(
                new AchPaymentRecord(
                    Guid.NewGuid(), $"h-{i}", new string('e', 64), batchTpl.Id, token.Id,
                    AchPaymentDirection.Debit, AchEntryType.Live, "27", 1L, false, new DateOnly(2026, 12, 29),
                    null, "User", null, 0, AchPaymentStatus.Pending, 1, null, null,
                    BaseUtc, "client-a", BaseUtc, "client-a", []),
                $"00123456{i:D7}"))
            .ToList();

        NachaGeneratedFileOutput output = await generator.GenerateAsync(
            new NachaFileGenerationRequest(
                fileTpl,
                new DateOnly(2026, 12, 28),
                "1030",
                "0",
                [new NachaBatchGenerationInput(Guid.NewGuid(), 1, batchTpl, new DateOnly(2026, 12, 29), entries)],
                new Dictionary<Guid, AccountTokenEncryptedRecord> { [token.Id] = token }));

        Assert.Equal("0099999899", output.EntryHash);
        Assert.Equal("0099999899", output.BatchSummaries[0].EntryHash);
        Assert.Equal(110, output.TotalLineCount); // 105 unpadded -> 110 padded
        Assert.Equal(11, output.BlockCount);
    }

    [Fact]
    public async Task GenerateAsync_RejectsIatDefensively()
    {
        AesGcmAeadEncryptionService encryption = CreateEncryptionService();
        NachaFileGenerator generator = new(encryption);
        AccountTokenEncryptedRecord token = await CreateEncryptedTokenAsync(encryption, "12345", "021000021");

        AchFileHeaderTemplateRecord fileTpl = new(
            Guid.NewGuid(), " 021000021", "0123456789", "DEST", "ORIG", null, BaseUtc, "client-a");
        AchBatchHeaderTemplateRecord iatTpl = new(
            Guid.NewGuid(), fileTpl.Id, "220", "CORP", null, "0001234567", "IAT", "INTL", null, "00123456", BaseUtc, "client-a");

        AchPaymentRecord payment = new(
            Guid.NewGuid(), "iat-1", new string('f', 64), iatTpl.Id, token.Id,
            AchPaymentDirection.Credit, AchEntryType.Live, "22", 100L, false, new DateOnly(2026, 12, 29),
            null, "User", null, 0, AchPaymentStatus.Pending, 1, null, null,
            BaseUtc, "client-a", BaseUtc, "client-a", []);

        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            generator.GenerateAsync(new NachaFileGenerationRequest(
                fileTpl,
                new DateOnly(2026, 12, 28),
                "1200",
                "A",
                [new NachaBatchGenerationInput(Guid.NewGuid(), 1, iatTpl, new DateOnly(2026, 12, 29), [new NachaEntryGenerationInput(payment, "001234560000001")])],
                new Dictionary<Guid, AccountTokenEncryptedRecord> { [token.Id] = token })));

        Assert.Contains(ex.Violations, static v => v.Code == "UNSUPPORTED_SEC");
    }
}
