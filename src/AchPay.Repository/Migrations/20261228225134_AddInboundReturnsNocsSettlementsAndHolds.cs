using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddInboundReturnsNocsSettlementsAndHolds : Migration
    {
        private static readonly string[] CreatedByAccountTokenStatusColumns = ["CreatedBy", "AccountTokenId", "Status"];
        private static readonly string[] CreatedByCreatedAtIdColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] AccountTokenHoldTypeColumns = ["AccountTokenId", "HoldType"];
        private static readonly string[] CreatedByStatusFileTypeCreatedAtIdColumns = ["CreatedBy", "Status", "FileType", "CreatedAt", "Id"];
        private static readonly string[] CreatedByContentSha256Columns = ["CreatedBy", "ContentSha256"];
        private static readonly string[] AccountTokenStatusColumns = ["AccountTokenId", "Status"];
        private static readonly string[] CreatedByDirectionMatchCreatedAtColumns = ["CreatedBy", "PaymentDirection", "MatchStatus", "CreatedAt"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AchInboundFile",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ImmediateDestination = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    ImmediateOrigin = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    FileCreationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    FileCreationTime = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    FileIdModifier = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: true),
                    BatchCount = table.Column<int>(type: "int", nullable: false),
                    BlockCount = table.Column<int>(type: "int", nullable: false),
                    EntryAddendaCount = table.Column<int>(type: "int", nullable: false),
                    EntryHash = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    TotalDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    TotalCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    ReturnCount = table.Column<int>(type: "int", nullable: false),
                    NocCount = table.Column<int>(type: "int", nullable: false),
                    SettlementCount = table.Column<int>(type: "int", nullable: false),
                    MatchedEntryCount = table.Column<int>(type: "int", nullable: false),
                    UnmatchedEntryCount = table.Column<int>(type: "int", nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RemovedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchInboundFile", x => x.Id);
                    table.CheckConstraint("CK_AchInboundFile_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchInboundFile_ContentSha256", "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-f]%'");
                    table.CheckConstraint("CK_AchInboundFile_Counts", "[BatchCount] >= 0 AND [BlockCount] >= 0 AND [EntryAddendaCount] >= 0 AND [TotalDebitCents] >= 0 AND [TotalCreditCents] >= 0 AND [ReturnCount] >= 0 AND [NocCount] >= 0 AND [SettlementCount] >= 0 AND [MatchedEntryCount] >= 0 AND [UnmatchedEntryCount] >= 0");
                    table.CheckConstraint("CK_AchInboundFile_EntryHash", "[EntryHash] IS NULL OR (DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%')");
                    table.CheckConstraint("CK_AchInboundFile_FileCreationTime", "[FileCreationTime] IS NULL OR (DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%')");
                    table.CheckConstraint("CK_AchInboundFile_FileType", "[FileType] IN (N'RETURN', N'NOC', N'SETTLEMENT', N'MIXED', N'UNKNOWN')");
                    table.CheckConstraint("CK_AchInboundFile_ProcessedAtUtc", "DATEPART(TZOFFSET, [ProcessedAt]) = 0");
                    table.CheckConstraint("CK_AchInboundFile_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchInboundFile_Status", "[Status] IN (N'PROCESSED', N'FAILED')");
                });

            migrationBuilder.CreateTable(
                name: "AchNotificationOfChange",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchInboundFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AccountTokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OriginalTraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    NocTraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    ChangeCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    OriginalRdfiIdentification = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    CorrectedDataEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false),
                    EncryptionKeyVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MaskedCorrectedAccountNumber = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: true),
                    CorrectedRoutingNumber = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: true),
                    CorrectedAccountType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    CorrectedTransactionCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                    MaskedCorrectedDataSummary = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ComplianceDeadlineDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MatchStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    AppliedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DismissedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    DismissedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ResolutionNotes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RemovedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchNotificationOfChange", x => x.Id);
                    table.CheckConstraint("CK_AchNotificationOfChange_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchNotificationOfChange_ChangeCode", "DATALENGTH([ChangeCode]) = 6 AND [ChangeCode] LIKE N'C[0-9][0-9]'");
                    table.CheckConstraint("CK_AchNotificationOfChange_CorrectedAccountType", "[CorrectedAccountType] IS NULL OR [CorrectedAccountType] IN (N'CHECKING', N'SAVINGS')");
                    table.CheckConstraint("CK_AchNotificationOfChange_CorrectedRouting", "[CorrectedRoutingNumber] IS NULL OR (DATALENGTH([CorrectedRoutingNumber]) = 18 AND [CorrectedRoutingNumber] NOT LIKE N'%[^0-9]%')");
                    table.CheckConstraint("CK_AchNotificationOfChange_MatchStatus", "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");
                    table.CheckConstraint("CK_AchNotificationOfChange_OriginalRdfi", "DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchNotificationOfChange_RequiredEncryption", "LEN(LTRIM(RTRIM([CorrectedDataEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([MaskedCorrectedDataSummary]))) > 0");
                    table.CheckConstraint("CK_AchNotificationOfChange_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchNotificationOfChange_Status", "[Status] IN (N'PENDING', N'APPLIED', N'DISMISSED')");
                    table.CheckConstraint("CK_AchNotificationOfChange_StatusConsistency", "([Status] = N'PENDING' AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'APPLIED' AND [AppliedAt] IS NOT NULL AND [AppliedBy] IS NOT NULL AND DATEPART(TZOFFSET, [AppliedAt]) = 0 AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'DISMISSED' AND [DismissedAt] IS NOT NULL AND [DismissedBy] IS NOT NULL AND DATEPART(TZOFFSET, [DismissedAt]) = 0 AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL)");
                    table.CheckConstraint("CK_AchNotificationOfChange_TraceNumbers", "DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([NocTraceNumber]) = 30 AND [NocTraceNumber] NOT LIKE N'%[^0-9]%'");
                    table.ForeignKey(
                        name: "FK_AchNotificationOfChange_AchAccountToken",
                        column: x => x.AccountTokenId,
                        principalSchema: "dbo",
                        principalTable: "AchAccountToken",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchNotificationOfChange_AchInboundFile",
                        column: x => x.AchInboundFileId,
                        principalSchema: "dbo",
                        principalTable: "AchInboundFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchNotificationOfChange_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchReturn",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchInboundFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AccountTokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AchBatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OriginalTraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    ReturnTraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    ReturnReasonCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ReturnCategory = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TransactionCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    PaymentDirection = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    DateOfDeath = table.Column<DateOnly>(type: "date", nullable: true),
                    OriginalRdfiIdentification = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    AddendaInformation = table.Column<string>(type: "nvarchar(44)", maxLength: 44, nullable: true),
                    MatchStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ResolvedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ResolutionNotes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RemovedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchReturn", x => x.Id);
                    table.CheckConstraint("CK_AchReturn_AmountCents", "[AmountCents] BETWEEN 0 AND 9999999999");
                    table.CheckConstraint("CK_AchReturn_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchReturn_Category", "[ReturnCategory] IN (N'UNAUTHORIZED', N'ADMINISTRATIVE', N'OTHER')");
                    table.CheckConstraint("CK_AchReturn_MatchStatus", "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");
                    table.CheckConstraint("CK_AchReturn_OriginalRdfi", "DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchReturn_PaymentDirection", "[PaymentDirection] IN (N'DEBIT', N'CREDIT')");
                    table.CheckConstraint("CK_AchReturn_ReasonCode", "DATALENGTH([ReturnReasonCode]) = 6 AND [ReturnReasonCode] LIKE N'R[0-9][0-9]'");
                    table.CheckConstraint("CK_AchReturn_ResolvedConsistency", "([Status] = N'RESOLVED' AND [ResolvedAt] IS NOT NULL AND [ResolvedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ResolvedAt]) = 0) OR ([Status] = N'OPEN' AND [ResolvedAt] IS NULL AND [ResolvedBy] IS NULL)");
                    table.CheckConstraint("CK_AchReturn_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchReturn_Status", "[Status] IN (N'OPEN', N'RESOLVED')");
                    table.CheckConstraint("CK_AchReturn_TraceNumbers", "DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([ReturnTraceNumber]) = 30 AND [ReturnTraceNumber] NOT LIKE N'%[^0-9]%'");
                    table.ForeignKey(
                        name: "FK_AchReturn_AchAccountToken",
                        column: x => x.AccountTokenId,
                        principalSchema: "dbo",
                        principalTable: "AchAccountToken",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturn_AchBatch",
                        column: x => x.AchBatchId,
                        principalSchema: "dbo",
                        principalTable: "AchBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturn_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturn_AchInboundFile",
                        column: x => x.AchInboundFileId,
                        principalSchema: "dbo",
                        principalTable: "AchInboundFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchReturn_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchSettlement",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchInboundFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AchBatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    SettlementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OdfiReferenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    MatchStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RemovedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchSettlement", x => x.Id);
                    table.CheckConstraint("CK_AchSettlement_AmountCents", "[AmountCents] BETWEEN 0 AND 9999999999");
                    table.CheckConstraint("CK_AchSettlement_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchSettlement_MatchStatus", "[MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')");
                    table.CheckConstraint("CK_AchSettlement_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchSettlement_Source", "[Source] IN (N'INBOUND_FILE', N'MANUAL_CONFIRMATION')");
                    table.CheckConstraint("CK_AchSettlement_SourceConsistency", "([Source] <> N'INBOUND_FILE') OR ([AchInboundFileId] IS NOT NULL)");
                    table.CheckConstraint("CK_AchSettlement_TraceNumber", "DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'");
                    table.ForeignKey(
                        name: "FK_AchSettlement_AchBatch",
                        column: x => x.AchBatchId,
                        principalSchema: "dbo",
                        principalTable: "AchBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchSettlement_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchSettlement_AchInboundFile",
                        column: x => x.AchInboundFileId,
                        principalSchema: "dbo",
                        principalTable: "AchInboundFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchSettlement_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchComplianceHold",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountTokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HoldType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReasonCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    BlocksDebits = table.Column<bool>(type: "bit", nullable: false),
                    BlocksCredits = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceNocId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ReleasedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ReleaseReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    RemovedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchComplianceHold", x => x.Id);
                    table.CheckConstraint("CK_AchComplianceHold_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchComplianceHold_BlockFlags", "[BlocksDebits] = 1 OR [BlocksCredits] = 1");
                    table.CheckConstraint("CK_AchComplianceHold_HoldType", "[HoldType] IN (N'UNAUTHORIZED_RETURN', N'STOP_PAYMENT', N'REINITIATION_BLOCKED', N'NOC_CORRECTION_REQUIRED')");
                    table.CheckConstraint("CK_AchComplianceHold_ReleasedConsistency", "([Status] = N'RELEASED' AND [ReleasedAt] IS NOT NULL AND [ReleasedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ReleasedAt]) = 0 AND LEN(LTRIM(RTRIM([ReleaseReason]))) > 0) OR ([Status] = N'ACTIVE' AND [ReleasedAt] IS NULL AND [ReleasedBy] IS NULL AND [ReleaseReason] IS NULL)");
                    table.CheckConstraint("CK_AchComplianceHold_RequiredReasonCode", "LEN(LTRIM(RTRIM([ReasonCode]))) > 0");
                    table.CheckConstraint("CK_AchComplianceHold_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchComplianceHold_Status", "[Status] IN (N'ACTIVE', N'RELEASED')");
                    table.ForeignKey(
                        name: "FK_AchComplianceHold_AchAccountToken",
                        column: x => x.AccountTokenId,
                        principalSchema: "dbo",
                        principalTable: "AchAccountToken",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchComplianceHold_AchNotificationOfChange",
                        column: x => x.SourceNocId,
                        principalSchema: "dbo",
                        principalTable: "AchNotificationOfChange",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchComplianceHold_AchReturn",
                        column: x => x.SourceReturnId,
                        principalSchema: "dbo",
                        principalTable: "AchReturn",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchComplianceHold_CreatedBy_AccountTokenId_Status_Active",
                schema: "dbo",
                table: "AchComplianceHold",
                columns: CreatedByAccountTokenStatusColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchComplianceHold_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchComplianceHold",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchComplianceHold_SourceNocId",
                schema: "dbo",
                table: "AchComplianceHold",
                column: "SourceNocId");

            migrationBuilder.CreateIndex(
                name: "IX_AchComplianceHold_SourceReturnId",
                schema: "dbo",
                table: "AchComplianceHold",
                column: "SourceReturnId");

            migrationBuilder.CreateIndex(
                name: "UQ_AchComplianceHold_AccountTokenId_HoldType_Active",
                schema: "dbo",
                table: "AchComplianceHold",
                columns: AccountTokenHoldTypeColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL AND [Status] = N'ACTIVE'");

            migrationBuilder.CreateIndex(
                name: "IX_AchInboundFile_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchInboundFile",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchInboundFile_CreatedBy_Status_FileType_Active",
                schema: "dbo",
                table: "AchInboundFile",
                columns: CreatedByStatusFileTypeCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchInboundFile_CreatedBy_ContentSha256_Active",
                schema: "dbo",
                table: "AchInboundFile",
                columns: CreatedByContentSha256Columns,
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotificationOfChange_AccountTokenId_Status_Active",
                schema: "dbo",
                table: "AchNotificationOfChange",
                columns: AccountTokenStatusColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotificationOfChange_AchInboundFileId_Active",
                schema: "dbo",
                table: "AchNotificationOfChange",
                column: "AchInboundFileId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotificationOfChange_AchPaymentId_Active",
                schema: "dbo",
                table: "AchNotificationOfChange",
                column: "AchPaymentId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchNotificationOfChange_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchNotificationOfChange",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_AccountTokenId",
                schema: "dbo",
                table: "AchReturn",
                column: "AccountTokenId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_AchBatchId",
                schema: "dbo",
                table: "AchReturn",
                column: "AchBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_AchGeneratedFileId",
                schema: "dbo",
                table: "AchReturn",
                column: "AchGeneratedFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_AchInboundFileId_Active",
                schema: "dbo",
                table: "AchReturn",
                column: "AchInboundFileId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_AchPaymentId_Active",
                schema: "dbo",
                table: "AchReturn",
                column: "AchPaymentId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchReturn",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_CreatedBy_Direction_Match_CreatedAt_Active",
                schema: "dbo",
                table: "AchReturn",
                columns: CreatedByDirectionMatchCreatedAtColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchReturn_OriginalTraceNumber_Active",
                schema: "dbo",
                table: "AchReturn",
                column: "OriginalTraceNumber",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchSettlement_AchBatchId_Active",
                schema: "dbo",
                table: "AchSettlement",
                column: "AchBatchId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchSettlement_AchGeneratedFileId",
                schema: "dbo",
                table: "AchSettlement",
                column: "AchGeneratedFileId");

            migrationBuilder.CreateIndex(
                name: "IX_AchSettlement_AchInboundFileId_Active",
                schema: "dbo",
                table: "AchSettlement",
                column: "AchInboundFileId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchSettlement_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchSettlement",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchSettlement_AchPaymentId_Matched_Active",
                schema: "dbo",
                table: "AchSettlement",
                column: "AchPaymentId",
                unique: true,
                filter: "[RemovedAt] IS NULL AND [MatchStatus] = N'MATCHED' AND [AchPaymentId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchComplianceHold",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchSettlement",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchNotificationOfChange",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchReturn",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchInboundFile",
                schema: "dbo");
        }
    }
}
