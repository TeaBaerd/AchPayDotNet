using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddOdfiTransmissionArchivesAndDispatchRuns : Migration
    {
        private static readonly string[] CreatedAtIdColumns = ["CreatedAt", "Id"];
        private static readonly string[] CreatedByCreatedAtIdColumns = ["CreatedBy", "CreatedAt", "Id"];
        private static readonly string[] StatusUpdatedAtColumns = ["Status", "UpdatedAt"];
        private static readonly string[] StatusLastAckPolledAtIdColumns = ["Status", "LastAckPolledAt", "Id"];
        private static readonly string[] StatusNextRetryAtIdColumns = ["Status", "NextRetryAt", "Id"];
        private static readonly string[] StatusStartedAtIdColumns = ["Status", "StartedAt", "Id"];
        private static readonly string[] FileIdAttemptNumberColumns = ["AchGeneratedFileId", "AttemptNumber"];
        private static readonly string[] FileIdCreatedAtIdColumns = ["AchGeneratedFileId", "CreatedAt", "Id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AchDispatchRun",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RunType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Scope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TargetClientId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CutoffWindowKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LockOwnerId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    FilesAttempted = table.Column<int>(type: "int", nullable: false),
                    FilesTransmitted = table.Column<int>(type: "int", nullable: false),
                    FilesAcknowledged = table.Column<int>(type: "int", nullable: false),
                    FilesRetryScheduled = table.Column<int>(type: "int", nullable: false),
                    FilesFailed = table.Column<int>(type: "int", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_AchDispatchRun", x => x.Id);
                    table.CheckConstraint("CK_AchDispatchRun_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchDispatchRun_Counts", "[FilesAttempted] >= 0 AND [FilesTransmitted] >= 0 AND [FilesAcknowledged] >= 0 AND [FilesRetryScheduled] >= 0 AND [FilesFailed] >= 0");
                    table.CheckConstraint("CK_AchDispatchRun_RunType", "[RunType] IN (N'MANUAL', N'SCHEDULED_SAME_DAY', N'SCHEDULED_STANDARD', N'RETRY_SWEEP', N'ACK_POLL_SWEEP', N'RECOVERY_SWEEP')");
                    table.CheckConstraint("CK_AchDispatchRun_Scope", "([Scope] = N'CLIENT' AND [TargetClientId] IS NOT NULL AND LEN(LTRIM(RTRIM([TargetClientId]))) > 0) OR ([Scope] = N'ALL_CLIENTS' AND [TargetClientId] IS NULL)");
                    table.CheckConstraint("CK_AchDispatchRun_SkippedCutoffKey", "[Status] <> N'SKIPPED_LOCK_UNAVAILABLE' OR [CutoffWindowKey] IS NULL");
                    table.CheckConstraint("CK_AchDispatchRun_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchDispatchRun_Status", "[Status] IN (N'IN_PROGRESS', N'COMPLETED', N'COMPLETED_WITH_ERRORS', N'SKIPPED_LOCK_UNAVAILABLE', N'FAILED')");
                    table.CheckConstraint("CK_AchDispatchRun_TimestampsUtc", "DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt]))");
                });

            migrationBuilder.CreateTable(
                name: "AchFileTransmission",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchDispatchRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    TransportType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OdfiReferenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    AcknowledgmentCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    HttpStatusCode = table.Column<int>(type: "int", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    NextRetryAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    LastAckPolledAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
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
                    table.PrimaryKey("PK_AchFileTransmission", x => x.Id);
                    table.CheckConstraint("CK_AchFileTransmission_Attempts", "[AttemptNumber] >= 1 AND [MaxAttempts] >= 1 AND [AttemptNumber] <= [MaxAttempts]");
                    table.CheckConstraint("CK_AchFileTransmission_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchFileTransmission_HttpStatusCode", "[HttpStatusCode] IS NULL OR [HttpStatusCode] BETWEEN 100 AND 599");
                    table.CheckConstraint("CK_AchFileTransmission_NextRetryConsistency", "([Status] = N'RETRY_SCHEDULED' AND [NextRetryAt] IS NOT NULL) OR ([Status] <> N'RETRY_SCHEDULED' AND [NextRetryAt] IS NULL)");
                    table.CheckConstraint("CK_AchFileTransmission_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchFileTransmission_Status", "[Status] IN (N'IN_PROGRESS', N'PENDING_ACK', N'ACKNOWLEDGED', N'REJECTED', N'RETRY_SCHEDULED', N'FAILED')");
                    table.CheckConstraint("CK_AchFileTransmission_TimestampsUtc", "DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt])) AND ([AcknowledgedAt] IS NULL OR DATEPART(TZOFFSET, [AcknowledgedAt]) = 0) AND ([NextRetryAt] IS NULL OR DATEPART(TZOFFSET, [NextRetryAt]) = 0) AND ([LastAckPolledAt] IS NULL OR DATEPART(TZOFFSET, [LastAckPolledAt]) = 0)");
                    table.CheckConstraint("CK_AchFileTransmission_TransportType", "[TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')");
                    table.ForeignKey(
                        name: "FK_AchFileTransmission_AchDispatchRun",
                        column: x => x.AchDispatchRunId,
                        principalSchema: "dbo",
                        principalTable: "AchDispatchRun",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchFileTransmission_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AchTransmittedFileArchive",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchGeneratedFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AchFileTransmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TransportType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StorageProvider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StorageReference = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    EncryptionKeyVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ContentByteLength = table.Column<long>(type: "bigint", nullable: false),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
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
                    table.PrimaryKey("PK_AchTransmittedFileArchive", x => x.Id);
                    table.CheckConstraint("CK_AchTransmittedFileArchive_ArchivedAtUtc", "DATEPART(TZOFFSET, [ArchivedAt]) = 0");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_ContentSha256", "DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_FileName", "LEN(LTRIM(RTRIM([FileName]))) > 0");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_Storage", "[StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0");
                    table.CheckConstraint("CK_AchTransmittedFileArchive_TransportType", "[TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')");
                    table.ForeignKey(
                        name: "FK_AchTransmittedFileArchive_AchFileTransmission",
                        column: x => x.AchFileTransmissionId,
                        principalSchema: "dbo",
                        principalTable: "AchFileTransmission",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AchTransmittedFileArchive_AchGeneratedFile",
                        column: x => x.AchGeneratedFileId,
                        principalSchema: "dbo",
                        principalTable: "AchGeneratedFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchDispatchRun_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchDispatchRun",
                columns: CreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchDispatchRun_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchDispatchRun",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchDispatchRun_Status_UpdatedAt_Active",
                schema: "dbo",
                table: "AchDispatchRun",
                columns: StatusUpdatedAtColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchDispatchRun_CutoffWindowKey_Active",
                schema: "dbo",
                table: "AchDispatchRun",
                column: "CutoffWindowKey",
                unique: true,
                filter: "[RemovedAt] IS NULL AND [CutoffWindowKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTransmission_AchDispatchRunId",
                schema: "dbo",
                table: "AchFileTransmission",
                column: "AchDispatchRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTransmission_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTransmission_Status_LastAckPolledAt_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                columns: StatusLastAckPolledAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTransmission_Status_NextRetryAt_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                columns: StatusNextRetryAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchFileTransmission_Status_StartedAt_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                columns: StatusStartedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchFileTransmission_FileId_AttemptNumber_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                columns: FileIdAttemptNumberColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchFileTransmission_FileId_InProgress_Active",
                schema: "dbo",
                table: "AchFileTransmission",
                column: "AchGeneratedFileId",
                unique: true,
                filter: "[RemovedAt] IS NULL AND [Status] = N'IN_PROGRESS'");

            migrationBuilder.CreateIndex(
                name: "IX_AchTransmittedFileArchive_CreatedBy_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchTransmittedFileArchive",
                columns: CreatedByCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchTransmittedFileArchive_FileId_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchTransmittedFileArchive",
                columns: FileIdCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchTransmittedFileArchive_TransmissionId_Active",
                schema: "dbo",
                table: "AchTransmittedFileArchive",
                column: "AchFileTransmissionId",
                unique: true,
                filter: "[RemovedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchTransmittedFileArchive",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchFileTransmission",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchDispatchRun",
                schema: "dbo");
        }
    }
}
