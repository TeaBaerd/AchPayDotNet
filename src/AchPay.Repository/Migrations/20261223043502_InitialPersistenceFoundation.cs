using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AchPay.Repository.Migrations
{
    /// <inheritdoc />
    public partial class InitialPersistenceFoundation : Migration
    {
        private static readonly string[] LockCreatedAtIdColumns = ["CreatedAt", "Id"];
        private static readonly string[] OutboxClientCreatedAtIdColumns = ["ClientId", "CreatedAt", "Id"];
        private static readonly string[] OutboxStatusNextAttemptIdColumns = ["Status", "NextAttemptAt", "Id"];
        private static readonly string[] OutboxClientIdempotencyColumns = ["ClientId", "IdempotencyKey"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dbo");

            migrationBuilder.CreateSequence(
                name: "SeqAchTraceNumber",
                schema: "dbo",
                minValue: 1L,
                maxValue: 9999999L);

            migrationBuilder.CreateTable(
                name: "AchDistributedLock",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LockName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OwnerId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AcquiredAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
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
                    table.PrimaryKey("PK_AchDistributedLock", x => x.Id);
                    table.CheckConstraint("CK_AchDistributedLock_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchDistributedLock_LeaseUtcOffsets", "DATEPART(TZOFFSET, [AcquiredAt]) = 0 AND DATEPART(TZOFFSET, [ExpiresAt]) = 0");
                    table.CheckConstraint("CK_AchDistributedLock_LeaseWindow", "[ExpiresAt] >= [AcquiredAt]");
                    table.CheckConstraint("CK_AchDistributedLock_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                });

            migrationBuilder.CreateTable(
                name: "AchOutboxEvent",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AggregateType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AggregateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    LockedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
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
                    table.PrimaryKey("PK_AchOutboxEvent", x => x.Id);
                    table.CheckConstraint("CK_AchOutboxEvent_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_AchOutboxEvent_AuditUtcOffsets", "DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)");
                    table.CheckConstraint("CK_AchOutboxEvent_SoftDeleteConsistency", "([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)");
                    table.CheckConstraint("CK_AchOutboxEvent_Status", "[Status] IN (N'PENDING', N'IN_PROGRESS', N'PROCESSED', N'DEAD_LETTERED')");
                    table.CheckConstraint("CK_AchOutboxEvent_TimestampsUtc", "DATEPART(TZOFFSET, [NextAttemptAt]) = 0 AND ([LockedUntil] IS NULL OR DATEPART(TZOFFSET, [LockedUntil]) = 0) AND ([ProcessedAt] IS NULL OR DATEPART(TZOFFSET, [ProcessedAt]) = 0)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AchDistributedLock_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchDistributedLock",
                columns: LockCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchDistributedLock_LockName_Active",
                schema: "dbo",
                table: "AchDistributedLock",
                column: "LockName",
                unique: true,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchOutboxEvent_ClientId_CreatedAt_Id_Active",
                schema: "dbo",
                table: "AchOutboxEvent",
                columns: OutboxClientCreatedAtIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AchOutboxEvent_Status_NextAttemptAt_Active",
                schema: "dbo",
                table: "AchOutboxEvent",
                columns: OutboxStatusNextAttemptIdColumns,
                filter: "[RemovedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_AchOutboxEvent_ClientId_IdempotencyKey_Active",
                schema: "dbo",
                table: "AchOutboxEvent",
                columns: OutboxClientIdempotencyColumns,
                unique: true,
                filter: "[RemovedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchDistributedLock",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AchOutboxEvent",
                schema: "dbo");

            migrationBuilder.DropSequence(
                name: "SeqAchTraceNumber",
                schema: "dbo");
        }
    }
}
