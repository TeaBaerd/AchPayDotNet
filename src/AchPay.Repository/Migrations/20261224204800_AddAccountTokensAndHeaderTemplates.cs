using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountTokensAndHeaderTemplates : Migration
    {
        private static readonly string[] AccountTokenCreatedByIdColumns = ["CreatedBy", "Id"];
        private static readonly string[] AccountTokenKeyVersionIdColumns = ["EncryptionKeyVersion", "Id"];
        private static readonly string[] BatchHeaderCreatedByCreatedAtIdColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] FileHeaderCreatedByCreatedAtIdColumns = ["CreatedBy", "CreatedAt", "Id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AchAccountToken",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountNumberEncrypted = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    EncryptionKeyVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    AccountNumberLastFour = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    RoutingNumber = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    AccountType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AccountHolderName = table.Column<string>(type: "nvarchar(22)", maxLength: 22, nullable: false),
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
                    table.PrimaryKey("PK_AchAccountToken", x => x.Id);
                    table.CheckConstraint("CK_AchAccountToken_AccountType", "[AccountType] IN (N'CHECKING', N'SAVINGS')");
                    table.CheckConstraint("CK_AchAccountToken_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchAccountToken_LastFour", "DATALENGTH([AccountNumberLastFour]) BETWEEN 2 AND 8");
                    table.CheckConstraint("CK_AchAccountToken_RequiredText", "LEN(LTRIM(RTRIM([AccountNumberEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([AccountHolderName]))) > 0");
                    table.CheckConstraint("CK_AchAccountToken_RoutingNumber", "DATALENGTH([RoutingNumber]) = 18 AND [RoutingNumber] NOT LIKE N'%[^0-9]%' AND [RoutingNumber] <> N'000000000'");
                    table.CheckConstraint("CK_AchAccountToken_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                });

            migrationBuilder.CreateTable(
                name: "AchFileHeaderTemplate",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImmediateDestination = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ImmediateOrigin = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ImmediateDestinationName = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: false),
                    ImmediateOriginName = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: false),
                    ReferenceCode = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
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
                    table.PrimaryKey("PK_AchFileHeaderTemplate", x => x.Id);
                    table.CheckConstraint("CK_AchFileHeaderTemplate_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchFileHeaderTemplate_ImmediateDestination", "DATALENGTH([ImmediateDestination]) = 20 AND LEFT([ImmediateDestination], 1) = N' ' AND SUBSTRING([ImmediateDestination], 2, 9) NOT LIKE N'%[^0-9]%' AND SUBSTRING([ImmediateDestination], 2, 9) <> N'000000000'");
                    table.CheckConstraint("CK_AchFileHeaderTemplate_ImmediateOrigin", "DATALENGTH([ImmediateOrigin]) = 20 AND (LEFT([ImmediateOrigin], 1) = N' ' OR LEFT([ImmediateOrigin], 1) LIKE N'[0-9]') AND SUBSTRING([ImmediateOrigin], 2, 9) NOT LIKE N'%[^0-9]%' AND [ImmediateOrigin] NOT IN (N' 000000000', N'0000000000')");
                    table.CheckConstraint("CK_AchFileHeaderTemplate_Names", "LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0");
                    table.CheckConstraint("CK_AchFileHeaderTemplate_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                });

            migrationBuilder.CreateTable(
                name: "AchBatchHeaderTemplate",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchFileHeaderTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ServiceClassCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CompanyDiscretionaryData = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    CompanyIdentification = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    StandardEntryClassCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CompanyEntryDescription = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CompanyDescriptiveDate = table.Column<string>(type: "nvarchar(6)", maxLength: 6, nullable: true),
                    OriginatingDfiIdentification = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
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
                    table.PrimaryKey("PK_AchBatchHeaderTemplate", x => x.Id);
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_OriginatingDfi", "DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'");
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_RequiredText", "LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0");
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_ServiceClassCode", "[ServiceClassCode] IN (N'200', N'220', N'225')");
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchBatchHeaderTemplate_StandardEntryClassCode", "[StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')");
                    table.ForeignKey(
                        name: "FK_AchBatchHeaderTemplate_AchFileHeaderTemplate",
                        column: x => x.AchFileHeaderTemplateId,
                        principalSchema: "dbo",
                        principalTable: "AchFileHeaderTemplate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchAccountToken_CreatedBy_Id_Active",
                schema: "dbo",
                table: "AchAccountToken",
                columns: AccountTokenCreatedByIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchAccountToken_EncryptionKeyVersion_Id_Active",
                schema: "dbo",
                table: "AchAccountToken",
                columns: AccountTokenKeyVersionIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchBatchHeaderTemplate_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchBatchHeaderTemplate",
                columns: BatchHeaderCreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchBatchHeaderTemplate_FileHeaderTemplateId_Active",
                schema: "dbo",
                table: "AchBatchHeaderTemplate",
                column: "AchFileHeaderTemplateId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileHeaderTemplate_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchFileHeaderTemplate",
                columns: FileHeaderCreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchAccountToken",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchBatchHeaderTemplate",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchFileHeaderTemplate",
                schema: "dbo");
        }
    }
}
