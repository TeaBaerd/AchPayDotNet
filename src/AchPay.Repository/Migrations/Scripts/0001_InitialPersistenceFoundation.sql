IF OBJECT_ID(N'[dbo].[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [dbo].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    CREATE SEQUENCE [dbo].[SeqAchTraceNumber] START WITH 1 INCREMENT BY 1 MINVALUE 1 MAXVALUE 9999999 NO CYCLE;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    CREATE TABLE [dbo].[AchDistributedLock] (
        [Id] uniqueidentifier NOT NULL,
        [LockName] nvarchar(100) NOT NULL,
        [OwnerId] nvarchar(100) NOT NULL,
        [AcquiredAt] datetimeoffset(7) NOT NULL,
        [ExpiresAt] datetimeoffset(7) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchDistributedLock] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchDistributedLock_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchDistributedLock_LeaseUtcOffsets] CHECK (DATEPART(TZOFFSET, [AcquiredAt]) = 0 AND DATEPART(TZOFFSET, [ExpiresAt]) = 0),
        CONSTRAINT [CK_AchDistributedLock_LeaseWindow] CHECK ([ExpiresAt] >= [AcquiredAt]),
        CONSTRAINT [CK_AchDistributedLock_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    CREATE TABLE [dbo].[AchOutboxEvent] (
        [Id] uniqueidentifier NOT NULL,
        [ClientId] nvarchar(50) NOT NULL,
        [EventType] nvarchar(64) NOT NULL,
        [AggregateType] nvarchar(64) NOT NULL,
        [AggregateId] uniqueidentifier NOT NULL,
        [IdempotencyKey] nvarchar(128) NOT NULL,
        [PayloadJson] nvarchar(max) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [AttemptCount] int NOT NULL,
        [NextAttemptAt] datetimeoffset(7) NOT NULL,
        [LockedUntil] datetimeoffset(7) NULL,
        [ProcessedAt] datetimeoffset(7) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchOutboxEvent] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchOutboxEvent_AttemptCount] CHECK ([AttemptCount] >= 0),
        CONSTRAINT [CK_AchOutboxEvent_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchOutboxEvent_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchOutboxEvent_Status] CHECK ([Status] IN (N'PENDING', N'IN_PROGRESS', N'PROCESSED', N'DEAD_LETTERED')),
        CONSTRAINT [CK_AchOutboxEvent_TimestampsUtc] CHECK (DATEPART(TZOFFSET, [NextAttemptAt]) = 0 AND ([LockedUntil] IS NULL OR DATEPART(TZOFFSET, [LockedUntil]) = 0) AND ([ProcessedAt] IS NULL OR DATEPART(TZOFFSET, [ProcessedAt]) = 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchDistributedLock_CreatedAt_Id_Active] ON [dbo].[AchDistributedLock] ([CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchDistributedLock_LockName_Active] ON [dbo].[AchDistributedLock] ([LockName]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchOutboxEvent_ClientId_CreatedAt_Id_Active] ON [dbo].[AchOutboxEvent] ([ClientId], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchOutboxEvent_Status_NextAttemptAt_Active] ON [dbo].[AchOutboxEvent] ([Status], [NextAttemptAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchOutboxEvent_ClientId_IdempotencyKey_Active] ON [dbo].[AchOutboxEvent] ([ClientId], [IdempotencyKey]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223043502_InitialPersistenceFoundation'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223043502_InitialPersistenceFoundation', N'10.0.16');
END;

COMMIT;
GO

