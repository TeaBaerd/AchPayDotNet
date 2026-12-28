using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddAchFilesBatchesTraceMappingsAndContentStore : Migration
    {
        private static readonly string[] BatchCreatedAtColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] BatchStatusColumns = ["CreatedBy", "Status", "EffectiveEntryDate", "CreatedAt", "Id"];
        private static readonly string[] BatchFileNumberColumns = ["AchGeneratedFileId", "BatchNumber"];
        private static readonly string[] TraceFileCreatedAtColumns = ["AchGeneratedFileId", "CreatedAt", "Id"];
        private static readonly string[] FileCreatedAtColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] FileStatusColumns = ["CreatedBy", "Status", "CreatedAt", "Id"];
        private static readonly string[] FileTemplateDateColumns = ["AchFileHeaderTemplateId", "FileCreationDate"];
        private static readonly string[] FileModifierColumns = ["AchFileHeaderTemplateId", "FileCreationDate", "FileIdModifier"];
        private static readonly string[] FileContentKeyVersionColumns = ["EncryptionKeyVersion", "Id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AchBatchId",
                schema: "dbo",
                table: "AchPayment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AchGeneratedFileId",
                schema: "dbo",
                table: "AchPayment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TraceNumber",
                schema: "dbo",
                table: "AchPayment",
                type: "nvarchar(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AchGeneratedFile",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchFileHeaderTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ImmediateDestination = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ImmediateOrigin = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ImmediateDestinationName = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: false),
                    ImmediateOriginName = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: false),
                    ReferenceCode = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                    FileCreationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FileCreationTime = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    FileIdModifier = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: false),
                    BatchCount = table.Column<int>(type: "int", nullable: false),
                    BlockCount = table.Column<int>(type: "int", nullable: false),
                    EntryAddendaCount = table.Column<int>(type: "int", nullable: false),
                    EntryHash = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    TotalDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    TotalCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    TotalLineCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StorageProvider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StorageReference = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    EncryptionKeyVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ContentByteLength = table.Column<long>(type: "bigint", nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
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
                    table.PrimaryKey("PK_AchGeneratedFile", x => x.Id);
                    table.CheckConstraint("CK_AchGeneratedFile_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchGeneratedFile_ContentSha256", "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");
                    table.CheckConstraint("CK_AchGeneratedFile_Counts", "[BatchCount] BETWEEN 1 AND 999999 AND [BlockCount] BETWEEN 1 AND 999999 AND [EntryAddendaCount] BETWEEN 1 AND 99999999");
                    table.CheckConstraint("CK_AchGeneratedFile_EntryHash", "DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchGeneratedFile_FileCreationTime", "DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchGeneratedFile_FileIdModifier", "DATALENGTH([FileIdModifier]) = 2 AND ((UNICODE([FileIdModifier]) BETWEEN 65 AND 90) OR (UNICODE([FileIdModifier]) BETWEEN 48 AND 57))");
                    table.CheckConstraint("CK_AchGeneratedFile_GeneratedAtUtc", "DATEPART(TZOFFSET, [GeneratedAt]) = 0");
                    table.CheckConstraint("CK_AchGeneratedFile_RequiredText", "LEN(LTRIM(RTRIM([FileName]))) > 0 AND DATALENGTH([ImmediateDestination]) = 20 AND DATALENGTH([ImmediateOrigin]) = 20 AND LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0");
                    table.CheckConstraint("CK_AchGeneratedFile_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchGeneratedFile_Status", "[Status] IN (N'GENERATED', N'TRANSMITTING', N'TRANSMITTED', N'ACKNOWLEDGED', N'FAILED')");
                    table.CheckConstraint("CK_AchGeneratedFile_Storage", "[StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0");
                    table.CheckConstraint("CK_AchGeneratedFile_TotalLineCount", "[TotalLineCount] >= 10 AND [TotalLineCount] % 10 = 0 AND [TotalLineCount] = [BlockCount] * 10");
                    table.CheckConstraint("CK_AchGeneratedFile_Totals", "[TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999");
                    table.ForeignKey(
                        name: "FK_AchGeneratedFile_AchFileHeaderTemplate",
                        column: x => x.AchFileHeaderTemplateId,
                        principalSchema: "dbo",
                        principalTable: "AchFileHeaderTemplate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchGeneratedFileContent",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Ciphertext = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EncryptionKeyVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PlaintextByteLength = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_AchGeneratedFileContent", x => x.Id);
                    table.CheckConstraint("CK_AchGeneratedFileContent_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchGeneratedFileContent_Ciphertext", "LEN(LTRIM(RTRIM([Ciphertext]))) > 0");
                    table.CheckConstraint("CK_AchGeneratedFileContent_ContentSha256", "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");
                    table.CheckConstraint("CK_AchGeneratedFileContent_EncryptionKeyVersion", "LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0");
                    table.CheckConstraint("CK_AchGeneratedFileContent_PlaintextByteLength", "[PlaintextByteLength] > 0");
                    table.CheckConstraint("CK_AchGeneratedFileContent_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                });

            migrationBuilder.CreateTable(
                name: "AchBatch",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchBatchHeaderTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchNumber = table.Column<int>(type: "int", nullable: false),
                    ServiceClassCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CompanyDiscretionaryData = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    CompanyIdentification = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    StandardEntryClassCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CompanyEntryDescription = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CompanyDescriptiveDate = table.Column<string>(type: "nvarchar(6)", maxLength: 6, nullable: true),
                    EffectiveEntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OriginatingDfiIdentification = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    PaymentCount = table.Column<int>(type: "int", nullable: false),
                    EntryAddendaCount = table.Column<int>(type: "int", nullable: false),
                    EntryHash = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    TotalDebitCents = table.Column<long>(type: "bigint", nullable: false),
                    TotalCreditCents = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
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
                    table.PrimaryKey("PK_AchBatch", x => x.Id);
                    table.CheckConstraint("CK_AchBatch_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchBatch_BatchNumber", "[BatchNumber] BETWEEN 1 AND 9999999");
                    table.CheckConstraint("CK_AchBatch_Counts", "[PaymentCount] >= 1 AND [EntryAddendaCount] BETWEEN 1 AND 999999");
                    table.CheckConstraint("CK_AchBatch_EntryHash", "DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchBatch_OriginatingDfi", "DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'");
                    table.CheckConstraint("CK_AchBatch_RequiredText", "LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0");
                    table.CheckConstraint("CK_AchBatch_ServiceClassCode", "[ServiceClassCode] IN (N'200', N'220', N'225')");
                    table.CheckConstraint("CK_AchBatch_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchBatch_StandardEntryClassCode", "[StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')");
                    table.CheckConstraint("CK_AchBatch_Status", "[Status] IN (N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'FAILED')");
                    table.CheckConstraint("CK_AchBatch_Totals", "[TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999");
                    table.ForeignKey(
                        name: "FK_AchBatch_AchBatchHeaderTemplate",
                        column: x => x.AchBatchHeaderTemplateId,
                        principalSchema: "dbo",
                        principalTable: "AchBatchHeaderTemplate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchBatch_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchFileTraceMapping",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchBatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TraceNumber = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    BatchNumber = table.Column<int>(type: "int", nullable: false),
                    EntrySequenceNumber = table.Column<int>(type: "int", nullable: false),
                    TransactionCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    Direction = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    EffectiveEntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AddendaCount = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_AchFileTraceMapping", x => x.Id);
                    table.CheckConstraint("CK_AchFileTraceMapping_AddendaCount", "[AddendaCount] BETWEEN 0 AND 9999");
                    table.CheckConstraint("CK_AchFileTraceMapping_AmountCents", "[AmountCents] BETWEEN 0 AND 9999999999");
                    table.CheckConstraint("CK_AchFileTraceMapping_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchFileTraceMapping_BatchNumber", "[BatchNumber] BETWEEN 1 AND 9999999");
                    table.CheckConstraint("CK_AchFileTraceMapping_Direction", "[Direction] IN (N'DEBIT', N'CREDIT')");
                    table.CheckConstraint("CK_AchFileTraceMapping_EntrySequenceNumber", "[EntrySequenceNumber] >= 1");
                    table.CheckConstraint("CK_AchFileTraceMapping_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchFileTraceMapping_TraceNumber", "DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'");
                    table.CheckConstraint("CK_AchFileTraceMapping_TransactionCode", "[TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')");
                    table.ForeignKey(
                        name: "FK_AchFileTraceMapping_AchBatch",
                        column: x => x.AchBatchId,
                        principalSchema: "dbo",
                        principalTable: "AchBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchFileTraceMapping_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchFileTraceMapping_AchPayment",
                        column: x => x.AchPaymentId,
                        principalSchema: "dbo",
                        principalTable: "AchPayment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_AchBatchId_Active",
                schema: "dbo",
                table: "AchPayment",
                column: "AchBatchId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchPayment_AchGeneratedFileId_Active",
                schema: "dbo",
                table: "AchPayment",
                column: "AchGeneratedFileId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchPayment_TraceNumber",
                schema: "dbo",
                table: "AchPayment",
                column: "TraceNumber",
                unique: true,
                filter: "[TraceNumber] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AchPayment_BatchLinkConsistency",
                schema: "dbo",
                table: "AchPayment",
                sql: "([Status] IN (N'PENDING', N'CANCELED') AND [AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([Status] IN (N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED') AND [AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%') OR ([Status] = N'FAILED' AND (([AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%')))");

            migrationBuilder.CreateIndex(
                name: "IX_AchBatch_BatchHeaderTemplateId_Active",
                schema: "dbo",
                table: "AchBatch",
                column: "AchBatchHeaderTemplateId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchBatch_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchBatch",
                columns: BatchCreatedAtColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchBatch_CreatedBy_Status_EffectiveEntryDate_Active",
                schema: "dbo",
                table: "AchBatch",
                columns: BatchStatusColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchBatch_FileId_BatchNumber_Active",
                schema: "dbo",
                table: "AchBatch",
                columns: BatchFileNumberColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTraceMapping_AchBatchId_Active",
                schema: "dbo",
                table: "AchFileTraceMapping",
                column: "AchBatchId",
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTraceMapping_FileId_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchFileTraceMapping",
                columns: TraceFileCreatedAtColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchFileTraceMapping_AchPaymentId_Active",
                schema: "dbo",
                table: "AchFileTraceMapping",
                column: "AchPaymentId",
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchFileTraceMapping_TraceNumber",
                schema: "dbo",
                table: "AchFileTraceMapping",
                column: "TraceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchGeneratedFile_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchGeneratedFile",
                columns: FileCreatedAtColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchGeneratedFile_CreatedBy_Status_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchGeneratedFile",
                columns: FileStatusColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchGeneratedFile_Template_CreationDate_Active",
                schema: "dbo",
                table: "AchGeneratedFile",
                columns: FileTemplateDateColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchGeneratedFile_Template_CreationDate_Modifier",
                schema: "dbo",
                table: "AchGeneratedFile",
                columns: FileModifierColumns,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AchGeneratedFileContent_KeyVersion_Id_Active",
                schema: "dbo",
                table: "AchGeneratedFileContent",
                columns: FileContentKeyVersionColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchGeneratedFileContent_FileId_Active",
                schema: "dbo",
                table: "AchGeneratedFileContent",
                column: "FileId",
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_AchPayment_AchBatch",
                schema: "dbo",
                table: "AchPayment",
                column: "AchBatchId",
                principalSchema: "dbo",
                principalTable: "AchBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AchPayment_AchGeneratedFile",
                schema: "dbo",
                table: "AchPayment",
                column: "AchGeneratedFileId",
                principalSchema: "dbo",
                principalTable: "AchGeneratedFile",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AchPayment_AchBatch",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropForeignKey(
                name: "FK_AchPayment_AchGeneratedFile",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropTable(
                name: "AchFileTraceMapping",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchGeneratedFileContent",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchBatch",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchGeneratedFile",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "IX_AchPayment_AchBatchId_Active",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropIndex(
                name: "IX_AchPayment_AchGeneratedFileId_Active",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropIndex(
                name: "UQ_AchPayment_TraceNumber",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AchPayment_BatchLinkConsistency",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropColumn(
                name: "AchBatchId",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropColumn(
                name: "AchGeneratedFileId",
                schema: "dbo",
                table: "AchPayment");

            migrationBuilder.DropColumn(
                name: "TraceNumber",
                schema: "dbo",
                table: "AchPayment");
        }
    }
}
