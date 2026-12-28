using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddAchPaymentsAndStateHistory : Migration
    {
        private static readonly string[] PaymentCreatedByCreatedAtIdColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] PaymentCreatedByStatusDateCreatedAtIdColumns = ["CreatedBy", "Status", "EffectiveEntryDate", "CreatedAt", "Id"];
        private static readonly string[] PaymentCreatedByIdempotencyKeyColumns = ["CreatedBy", "IdempotencyKey"];
        private static readonly string[] PaymentAddendaPaymentIdSequenceColumns = ["AchPaymentId", "SequenceNumber"];
        private static readonly string[] PaymentHistoryPaymentIdSequenceColumns = ["AchPaymentId", "SequenceNumber"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AchPayment",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RequestHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AchBatchHeaderTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountTokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Direction = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    EntryType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    TransactionCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    SameDay = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveEntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IndividualIdentificationNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                    IndividualName = table.Column<string>(type: "nvarchar(22)", maxLength: 22, nullable: false),
                    DiscretionaryData = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                    AddendaCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StateSequence = table.Column<int>(type: "int", nullable: false),
                    CanceledAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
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
                    table.PrimaryKey("PK_AchPayment", x => x.Id);
                    table.CheckConstraint("CK_AchPayment_AddendaCount", "[AddendaCount] BETWEEN 0 AND 9999");
                    table.CheckConstraint("CK_AchPayment_AmountCents", "([EntryType] = N'PRENOTE' AND [AmountCents] = 0) OR ([EntryType] = N'LIVE' AND [AmountCents] BETWEEN 1 AND 9999999999)");
                    table.CheckConstraint("CK_AchPayment_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchPayment_CanceledConsistency", "([Status] = N'CANCELED' AND [CanceledAt] IS NOT NULL AND DATEPART(TZOFFSET, [CanceledAt]) = 0) OR ([Status] <> N'CANCELED' AND [CanceledAt] IS NULL)");
                    table.CheckConstraint("CK_AchPayment_Direction", "[Direction] IN (N'DEBIT', N'CREDIT')");
                    table.CheckConstraint("CK_AchPayment_EntryType", "[EntryType] IN (N'LIVE', N'PRENOTE')");
                    table.CheckConstraint("CK_AchPayment_RequiredText", "LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0 AND DATALENGTH([RequestHash]) = 128 AND LEN(LTRIM(RTRIM([IndividualName]))) > 0");
                    table.CheckConstraint("CK_AchPayment_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchPayment_StateSequence", "[StateSequence] >= 1");
                    table.CheckConstraint("CK_AchPayment_Status", "[Status] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");
                    table.CheckConstraint("CK_AchPayment_TransactionCode", "[TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')");
                    table.ForeignKey(
                        name: "FK_AchPayment_AchAccountToken",
                        column: x => x.AccountTokenId,
                        principalSchema: "dbo",
                        principalTable: "AchAccountToken",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchPayment_AchBatchHeaderTemplate",
                        column: x => x.AchBatchHeaderTemplateId,
                        principalSchema: "dbo",
                        principalTable: "AchBatchHeaderTemplate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchPaymentAddenda",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    AddendaTypeCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    PaymentRelatedInformation = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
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
                    table.PrimaryKey("PK_AchPaymentAddenda", x => x.Id);
                    table.CheckConstraint("CK_AchPaymentAddenda_AddendaTypeCode", "[AddendaTypeCode] = N'05'");
                    table.CheckConstraint("CK_AchPaymentAddenda_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchPaymentAddenda_PaymentRelatedInfo", "LEN(LTRIM(RTRIM([PaymentRelatedInformation]))) > 0");
                    table.CheckConstraint("CK_AchPaymentAddenda_SequenceNumber", "[SequenceNumber] BETWEEN 1 AND 9999");
                    table.CheckConstraint("CK_AchPaymentAddenda_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.ForeignKey(
                        name: "FK_AchPaymentAddenda_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchPaymentStateHistory",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    ToStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    Actor = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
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
                    table.PrimaryKey("PK_AchPaymentStateHistory", x => x.Id);
                    table.CheckConstraint("CK_AchPaymentStateHistory_Actor", "LEN(LTRIM(RTRIM([Actor]))) > 0");
                    table.CheckConstraint("CK_AchPaymentStateHistory_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchPaymentStateHistory_FromStatus", "[FromStatus] IS NULL OR [FromStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");
                    table.CheckConstraint("CK_AchPaymentStateHistory_OccurredAtUtc", "DATEPART(TZOFFSET, [OccurredAt]) = 0");
                    table.CheckConstraint("CK_AchPaymentStateHistory_SequenceNumber", "[SequenceNumber] >= 1");
                    table.CheckConstraint("CK_AchPaymentStateHistory_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchPaymentStateHistory_StatusChanged", "[FromStatus] IS NULL OR [FromStatus] <> [ToStatus]");
                    table.CheckConstraint("CK_AchPaymentStateHistory_ToStatus", "[ToStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')");
                    table.ForeignKey(
                        name: "FK_AchPaymentStateHistory_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_AccountTokenId_Active",
                schema: "dbo",
                table: "AchPayment",
                column: "AccountTokenId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_AchBatchHeaderTemplateId_Active",
                schema: "dbo",
                table: "AchPayment",
                column: "AchBatchHeaderTemplateId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchPayment",
                columns: PaymentCreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_CreatedBy_Status_EffectiveEntryDate_Active",
                schema: "dbo",
                table: "AchPayment",
                columns: PaymentCreatedByStatusDateCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchPayment_CreatedBy_IdempotencyKey_Active",
                schema: "dbo",
                table: "AchPayment",
                columns: PaymentCreatedByIdempotencyKeyColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchPaymentAddenda_AchPaymentId_SequenceNumber_Active",
                schema: "dbo",
                table: "AchPaymentAddenda",
                columns: PaymentAddendaPaymentIdSequenceColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchPaymentStateHistory_AchPaymentId_SequenceNumber_Active",
                schema: "dbo",
                table: "AchPaymentStateHistory",
                columns: PaymentHistoryPaymentIdSequenceColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchPaymentAddenda",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchPaymentStateHistory",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchPayment",
                schema: "dbo");
        }
    }
}
