using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Transmissions;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed partial class AchInboundSqlServerIntegrationTests
{
    private readonly SqlServerTestFixture _fixture;

    public AchInboundSqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static ServiceProvider BuildFullServiceProvider(string connectionString)
    {
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Persistence:ConnectionString"] = connectionString,
                ["Persistence:EnableRetryOnFailure"] = "false",
                ["Encryption:ActiveKeyVersion"] = "v1",
                ["Encryption:Keys"] = $"v1:{keyV1}",
                ["FileStorage:Provider"] = "SqlServer",
                ["AchTransmission:Transport"] = "LocalMock",
                ["AchTransmission:LocalMock:Mode"] = "Accept",
                ["AchTransmission:EnableBackgroundSchedulers"] = "false"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAchPayRepository(configuration);
        services.AddAchPayLogic(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Migration0007AndIdempotentSqlScript_ApplyCleanlyTwice()
    {
        string migratedConnection = await _fixture.CreateMigratedDatabaseAsync();
        await using (ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(migratedConnection))
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            AchPayDbContext dbContext = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        }

        string scriptedConnection = await _fixture.CreateIsolatedDatabaseAsync();
        string scriptPath = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "AchPay.Repository", "Migrations", "Scripts", "0007_AddInboundReturnsNocsSettlementsAndHolds.sql");
        string fullScript = await File.ReadAllTextAsync(Path.GetFullPath(scriptPath));
        string[] batches = GoBatchSplitter().Split(fullScript)
            .Where(static b => !string.IsNullOrWhiteSpace(b))
            .ToArray();

        await using SqlConnection connection = new(scriptedConnection);
        await connection.OpenAsync();
        for (int run = 0; run < 2; run++)
        {
            foreach (string batch in batches)
            {
                await using SqlCommand cmd = connection.CreateCommand();
#pragma warning disable CA2100
                cmd.CommandText = batch;
#pragma warning restore CA2100
                await cmd.ExecuteNonQueryAsync();
            }
        }

        await using SqlCommand verifyCmd = connection.CreateCommand();
        verifyCmd.CommandText = """
            SELECT COUNT(*) FROM sys.tables
            WHERE schema_id = SCHEMA_ID(N'dbo')
              AND name IN (N'AchInboundFile', N'AchReturn', N'AchNotificationOfChange', N'AchSettlement', N'AchComplianceHold');
            """;
        Assert.Equal(5, Convert.ToInt32(await verifyCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task InboundReconciliation_ConcurrentSha256Race_LateReturn_BatchRollup_AndConditionalHoldRelease()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = BuildFullServiceProvider(connectionString);

        const string clientAlpha = "client-inb-alpha";
        const string clientBeta = "client-inb-beta";
        Guid tokenId;
        Guid batchTplId;
        Guid batchId;
        DateOnly effDate;
        string trace1;
        string trace2;
        Guid payment1Id;
        Guid payment2Id;

        await using (AsyncServiceScope setup = provider.CreateAsyncScope())
        {
            IFederalReserveBankingCalendar calendar = setup.ServiceProvider.GetRequiredService<IFederalReserveBankingCalendar>();
            IAccountTokenService tokenService = setup.ServiceProvider.GetRequiredService<IAccountTokenService>();
            IAchFileHeaderTemplateService fileTplService = setup.ServiceProvider.GetRequiredService<IAchFileHeaderTemplateService>();
            IAchBatchHeaderTemplateService batchTplService = setup.ServiceProvider.GetRequiredService<IAchBatchHeaderTemplateService>();
            IAchPaymentService paymentService = setup.ServiceProvider.GetRequiredService<IAchPaymentService>();
            IAchFileGenerationService fileGenService = setup.ServiceProvider.GetRequiredService<IAchFileGenerationService>();
            IAchTransmissionService txService = setup.ServiceProvider.GetRequiredService<IAchTransmissionService>();

            effDate = calendar.GetSchedule().EarliestStandardEffectiveDate;
            IReadOnlyList<Guid> tokens = await tokenService.CreateBulkAsync(
                [new CreateAccountTokenInput("1122334455", "021000021", "CHECKING", "Hold Test")],
                clientAlpha);
            tokenId = tokens[0];

            AchFileHeaderTemplateRecord fileTpl = await fileTplService.CreateAsync(
                new CreateAchFileHeaderTemplateInput(" 021000021", "0123456789", "DEST BANK", "ORIG CO", "INB"),
                clientAlpha);
            AchBatchHeaderTemplateRecord batchTpl = await batchTplService.CreateAsync(
                new CreateAchBatchHeaderTemplateInput(fileTpl.Id, "200", "ORIG CO", null, "1234567890", "PPD", "PAYROLL", null, "00123456"),
                clientAlpha);
            batchTplId = batchTpl.Id;

            CreateAchPaymentResult p1 = await paymentService.CreateAsync(
                new CreateAchPaymentInput($"p1-{Guid.NewGuid():N}", batchTpl.Id, tokenId, "DEBIT", "LIVE", 5000L, false, effDate, null, "Alice One", null, null),
                clientAlpha);
            CreateAchPaymentResult p2 = await paymentService.CreateAsync(
                new CreateAchPaymentInput($"p2-{Guid.NewGuid():N}", batchTpl.Id, tokenId, "DEBIT", "LIVE", 7500L, false, effDate, null, "Alice Two", null, null),
                clientAlpha);
            payment1Id = p1.Payment.Id;
            payment2Id = p2.Payment.Id;

            GenerateAchFilesResult generated = await fileGenService.GenerateAsync(new GenerateAchFilesInput(fileTpl.Id), clientAlpha);
            AchGeneratedFileDetailRecord detail = Assert.Single(generated.GeneratedFiles);
            batchId = detail.Batches[0].Id;

            await txService.TransmitFileAsync(detail.File.Id, clientAlpha);

            trace1 = (await paymentService.GetByIdAsync(payment1Id, clientAlpha)).TraceNumber!;
            trace2 = (await paymentService.GetByIdAsync(payment2Id, clientAlpha)).TraceNumber!;
        }

        // 1. Confirm settlement on payment 1 & 2 -> batch rolls up to SETTLED.
        await using (AsyncServiceScope settleScope = provider.CreateAsyncScope())
        {
            IAchInboundService inbound = settleScope.ServiceProvider.GetRequiredService<IAchInboundService>();
            ConfirmAchSettlementsResult settled = await inbound.ConfirmSettlementsAsync(
                new ConfirmAchSettlementsInput(null, batchId, null, null, effDate, "ODFI-SET-1"),
                clientAlpha);
            Assert.Equal(2, settled.SettledCount);
            Assert.Contains(batchId, settled.SettledBatchIds);

            IAchFileRepository fileRepo = settleScope.ServiceProvider.GetRequiredService<IAchFileRepository>();
            Assert.Equal(AchBatchStatus.Settled, (await fileRepo.FindBatchByIdAsync(batchId, clientAlpha))!.Status);
        }

        // 2. Race two concurrent uploads of the exact same R10 late return file on settled payment 1.
        string returnRaw = BuildSingleReturnNacha("R10", trace1, "021000020009001", 5000L, "26");
        Task<IngestAchInboundFileResult> raceA = Task.Run(async () =>
        {
            await using AsyncServiceScope s = provider.CreateAsyncScope();
            return await s.ServiceProvider.GetRequiredService<IAchInboundService>()
                .IngestFileAsync(new IngestAchInboundFileInput("ret-race-a.ach", returnRaw), clientAlpha);
        });
        Task<IngestAchInboundFileResult> raceB = Task.Run(async () =>
        {
            await using AsyncServiceScope s = provider.CreateAsyncScope();
            return await s.ServiceProvider.GetRequiredService<IAchInboundService>()
                .IngestFileAsync(new IngestAchInboundFileInput("ret-race-b.ach", returnRaw), clientAlpha);
        });

        IngestAchInboundFileResult[] raceResults = await Task.WhenAll(raceA, raceB);
        Assert.Single(raceResults, static r => !r.IsReplay);
        Assert.Single(raceResults, static r => r.IsReplay);
        Assert.Equal(raceResults[0].File.Id, raceResults[1].File.Id);

        // Verify payment 1 transitioned SETTLED -> RETURNED, hold blocks new debit, and beta cannot see alpha's return.
        await using (AsyncServiceScope checkScope = provider.CreateAsyncScope())
        {
            IAchPaymentService payments = checkScope.ServiceProvider.GetRequiredService<IAchPaymentService>();
            IAchInboundService inbound = checkScope.ServiceProvider.GetRequiredService<IAchInboundService>();
            IAccountComplianceHoldChecker holdChecker = checkScope.ServiceProvider.GetRequiredService<IAccountComplianceHoldChecker>();

            Assert.Equal(AchPaymentStatus.Returned, (await payments.GetByIdAsync(payment1Id, clientAlpha)).Status);
            Assert.NotEmpty(await holdChecker.GetActiveHoldsAsync(tokenId, clientAlpha));

            Guid returnId = raceResults[0].Returns[0].Id;
            await Assert.ThrowsAsync<ResourceNotFoundException>(() => inbound.GetReturnByIdAsync(returnId, clientBeta));

            BusinessRuleViolationException blocked = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
                payments.CreateAsync(
                    new CreateAchPaymentInput($"blk-{Guid.NewGuid():N}", batchTplId, tokenId, "DEBIT", "LIVE", 1000L, false, effDate, null, "Blocked", null, null),
                    clientAlpha));
            Assert.Contains(blocked.Violations, static v => v.Code == "ACCOUNT_COMPLIANCE_HOLD");
        }

        // 3. Ingest TWO pending C01-C07 NOCs on the same token; applying the first MUST keep hold ACTIVE, applying the second MUST release it.
        string noc1Raw = BuildSingleNocNacha("C02", trace2, "021000020008001", "021000021".PadRight(29));
        string noc2Raw = BuildSingleNocNacha("C01", trace2, "021000020008002", "9988776655".PadRight(29));
        Guid noc1Id;
        Guid noc2Id;
        await using (AsyncServiceScope nocScope = provider.CreateAsyncScope())
        {
            IAchInboundService inbound = nocScope.ServiceProvider.GetRequiredService<IAchInboundService>();
            IngestAchInboundFileResult r1 = await inbound.IngestFileAsync(new IngestAchInboundFileInput("noc1.ach", noc1Raw), clientAlpha);
            IngestAchInboundFileResult r2 = await inbound.IngestFileAsync(new IngestAchInboundFileInput("noc2.ach", noc2Raw), clientAlpha);
            noc1Id = r1.Nocs[0].Id;
            noc2Id = r2.Nocs[0].Id;

            ApplyAchNocResult applied1 = await inbound.ApplyNocAsync(noc1Id, "First NOC", clientAlpha);
            Assert.True(applied1.AccountTokenUpdated);
            Assert.Empty(applied1.ReleasedHoldIds); // Second C01 NOC still pending!

            ApplyAchNocResult applied2 = await inbound.ApplyNocAsync(noc2Id, "Second NOC", clientAlpha);
            Assert.True(applied2.AccountTokenUpdated);
            Assert.Single(applied2.ReleasedHoldIds); // Hold automatically released!

            IAccountTokenService tokenService = nocScope.ServiceProvider.GetRequiredService<IAccountTokenService>();
            AccountTokenSummary updatedSummary = await tokenService.SearchAsync(tokenId, clientAlpha);
            Assert.Equal("6655", updatedSummary.AccountNumberLastFour);
            Assert.Equal("021000021", updatedSummary.RoutingNumber);
        }

        // Verify direct SQL outbox rows contain PAYMENT_SETTLED, PAYMENT_RETURNED, ACCOUNT_NOC_RECEIVED.
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using SqlCommand outboxCmd = conn.CreateCommand();
        outboxCmd.CommandText = """
            SELECT [EventType], COUNT(*) FROM [dbo].[AchOutboxEvent]
            WHERE [EventType] IN (N'PAYMENT_SETTLED', N'PAYMENT_RETURNED', N'ACCOUNT_NOC_RECEIVED')
            GROUP BY [EventType];
            """;
        Dictionary<string, int> counts = [];
        await using SqlDataReader reader = await outboxCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            counts[reader.GetString(0)] = reader.GetInt32(1);
        }

        Assert.Equal(2, counts["PAYMENT_SETTLED"]);
        Assert.Equal(1, counts["PAYMENT_RETURNED"]);
        Assert.Equal(2, counts["ACCOUNT_NOC_RECEIVED"]);
    }

    private static string BuildSingleReturnNacha(string reasonCode, string origTrace, string retTrace, long amountCents, string txCode)
    {
        const string rdfi = "02100002";
        const string hash = "0002100002";
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5225{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890PPD{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"6{txCode}{rdfi}1{"1122334455".PadRight(17)}{amountCents:D10}{"".PadRight(15)}{"TEST USER".PadRight(22)}  1{retTrace}",
            $"799{reasonCode}{origTrace}      {rdfi}{"".PadRight(44)}{retTrace}",
            $"8225000002{hash}{amountCents:D12}0000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000002{hash}{amountCents:D12}000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    private static string BuildSingleNocNacha(string changeCode, string origTrace, string nocTrace, string corrected29)
    {
        const string rdfi = "02100002";
        const string hash = "0002100002";
        List<string> lines =
        [
            $"101 02100002112345678902612281200A094101{"DEST BANK".PadRight(23)}{"ORIGIN CO".PadRight(23)}{"".PadRight(8)}",
            $"5220{"COMPANY".PadRight(16)}{"".PadRight(20)}1234567890COR{"PAYROLL".PadRight(10)}{"".PadRight(6)}261228   1{rdfi}0000001",
            $"621{rdfi}1{"1122334455".PadRight(17)}0000000000{"".PadRight(15)}{"TEST USER".PadRight(22)}  1{nocTrace}",
            $"798{changeCode}{origTrace}      {rdfi}{corrected29.PadRight(29)[..29]}{"".PadRight(15)}{nocTrace}",
            $"8220000002{hash}0000000000000000000000001234567890{"".PadRight(25)}{rdfi}0000001",
            $"900000100000100000002{hash}000000000000000000000000{"".PadRight(39)}"
        ];
        while (lines.Count % 10 != 0)
        {
            lines.Add(new string('9', 94));
        }

        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoBatchSplitter();
}
