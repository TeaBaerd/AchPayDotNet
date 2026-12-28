using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddVelocityLimitsAndPaymentDuplicateFlags : Migration
    {
        private static readonly string[] PaymentDuplicateLookupColumns = ["CreatedBy", "AccountTokenId", "EffectiveEntryDate", "CreatedAt"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DuplicateFlag",
                schema: "dbo",
                table: "AchPayment",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DuplicateOfPaymentId",
                schema: "dbo",
                table: "AchPayment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AchVelocityLimit",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MaxSingleDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxBatchDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxDailyDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxSingleCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxBatchCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxDailyCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    MaxDailyPaymentCount = table.Column<int>(type: "int", nullable: false),
                    DuplicateWindowHours = table.Column<int>(type: "int", nullable: false),
                    DuplicateAction = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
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
                    table.PrimaryKey("PK_AchVelocityLimit", x => x.Id);
                    table.CheckConstraint("CK_AchVelocityLimit_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchVelocityLimit_ClientId", "LEN(LTRIM(RTRIM([ClientId]))) > 0");
                    table.CheckConstraint("CK_AchVelocityLimit_CreditHierarchy", "[MaxSingleCreditCents] > 0 AND [MaxSingleCreditCents] <= [MaxBatchCreditCents] AND [MaxBatchCreditCents] <= [MaxDailyCreditCents]");
                    table.CheckConstraint("CK_AchVelocityLimit_DailyCount", "[MaxDailyPaymentCount] > 0");
                    table.CheckConstraint("CK_AchVelocityLimit_DebitHierarchy", "[MaxSingleDebitCents] > 0 AND [MaxSingleDebitCents] <= [MaxBatchDebitCents] AND [MaxBatchDebitCents] <= [MaxDailyDebitCents]");
                    table.CheckConstraint("CK_AchVelocityLimit_DuplicateAction", "[DuplicateAction] IN (N'REJECT', N'FLAG')");
                    table.CheckConstraint("CK_AchVelocityLimit_DuplicateWindowHours", "[DuplicateWindowHours] BETWEEN 0 AND 720");
                    table.CheckConstraint("CK_AchVelocityLimit_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_CreatedBy_AccountTokenId_EffectiveEntryDate_Active",
                schema: "dbo",
                table: "AchPayment",
                columns: PaymentDuplicateLookupColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AchPayment_DuplicateConsistency",
                schema: "dbo",
                table: "AchPayment",
                sql: "([DuplicateFlag] IS NULL AND [DuplicateOfPaymentId] IS NULL) OR ([DuplicateFlag] = N'FLAGGED_DUPLICATE' AND [DuplicateOfPaymentId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "UQ_AchVelocityLimit_ClientId_Active",
                schema: "dbo",
                table: "AchVelocityLimit",
                column: "ClientId",
                unique: true,
                filter: "[RemovedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchVelocityLimit",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "IX_AchPayment_CreatedBy_AccountTokenId_EffectiveEntryDate_Active",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AchPayment_DuplicateConsistency",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropColumn(
                name: "DuplicateFlag",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropColumn(
                name: "DuplicateOfPaymentId",
                schema: "dbo",
                table: "AchPayment");
        }
    }
}
