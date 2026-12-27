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

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    CREATE TABLE [dbo].[AchAccountToken] (
        [Id] uniqueidentifier NOT NULL,
        [AccountNumberEncrypted] nvarchar(512) NOT NULL,
        [EncryptionKeyVersion] nvarchar(50) NOT NULL,
        [AccountNumberLastFour] nvarchar(4) NOT NULL,
        [RoutingNumber] nvarchar(9) NOT NULL,
        [AccountType] nvarchar(16) NOT NULL,
        [AccountHolderName] nvarchar(22) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchAccountToken] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchAccountToken_AccountType] CHECK ([AccountType] IN (N'CHECKING', N'SAVINGS')),
        CONSTRAINT [CK_AchAccountToken_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchAccountToken_LastFour] CHECK (DATALENGTH([AccountNumberLastFour]) BETWEEN 2 AND 8),
        CONSTRAINT [CK_AchAccountToken_RequiredText] CHECK (LEN(LTRIM(RTRIM([AccountNumberEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([AccountHolderName]))) > 0),
        CONSTRAINT [CK_AchAccountToken_RoutingNumber] CHECK (DATALENGTH([RoutingNumber]) = 18 AND [RoutingNumber] NOT LIKE N'%[^0-9]%' AND [RoutingNumber] <> N'000000000'),
        CONSTRAINT [CK_AchAccountToken_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    CREATE TABLE [dbo].[AchFileHeaderTemplate] (
        [Id] uniqueidentifier NOT NULL,
        [ImmediateDestination] nvarchar(10) NOT NULL,
        [ImmediateOrigin] nvarchar(10) NOT NULL,
        [ImmediateDestinationName] nvarchar(23) NOT NULL,
        [ImmediateOriginName] nvarchar(23) NOT NULL,
        [ReferenceCode] nvarchar(8) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchFileHeaderTemplate] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchFileHeaderTemplate_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchFileHeaderTemplate_ImmediateDestination] CHECK (DATALENGTH([ImmediateDestination]) = 20 AND LEFT([ImmediateDestination], 1) = N' ' AND SUBSTRING([ImmediateDestination], 2, 9) NOT LIKE N'%[^0-9]%' AND SUBSTRING([ImmediateDestination], 2, 9) <> N'000000000'),
        CONSTRAINT [CK_AchFileHeaderTemplate_ImmediateOrigin] CHECK (DATALENGTH([ImmediateOrigin]) = 20 AND (LEFT([ImmediateOrigin], 1) = N' ' OR LEFT([ImmediateOrigin], 1) LIKE N'[0-9]') AND SUBSTRING([ImmediateOrigin], 2, 9) NOT LIKE N'%[^0-9]%' AND [ImmediateOrigin] NOT IN (N' 000000000', N'0000000000')),
        CONSTRAINT [CK_AchFileHeaderTemplate_Names] CHECK (LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0),
        CONSTRAINT [CK_AchFileHeaderTemplate_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    CREATE TABLE [dbo].[AchBatchHeaderTemplate] (
        [Id] uniqueidentifier NOT NULL,
        [AchFileHeaderTemplateId] uniqueidentifier NOT NULL,
        [ServiceClassCode] nvarchar(3) NOT NULL,
        [CompanyName] nvarchar(16) NOT NULL,
        [CompanyDiscretionaryData] nvarchar(20) NULL,
        [CompanyIdentification] nvarchar(10) NOT NULL,
        [StandardEntryClassCode] nvarchar(3) NOT NULL,
        [CompanyEntryDescription] nvarchar(10) NOT NULL,
        [CompanyDescriptiveDate] nvarchar(6) NULL,
        [OriginatingDfiIdentification] nvarchar(8) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchBatchHeaderTemplate] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchBatchHeaderTemplate_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchBatchHeaderTemplate_OriginatingDfi] CHECK (DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'),
        CONSTRAINT [CK_AchBatchHeaderTemplate_RequiredText] CHECK (LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0),
        CONSTRAINT [CK_AchBatchHeaderTemplate_ServiceClassCode] CHECK ([ServiceClassCode] IN (N'200', N'220', N'225')),
        CONSTRAINT [CK_AchBatchHeaderTemplate_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchBatchHeaderTemplate_StandardEntryClassCode] CHECK ([StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')),
        CONSTRAINT [FK_AchBatchHeaderTemplate_AchFileHeaderTemplate] FOREIGN KEY ([AchFileHeaderTemplateId]) REFERENCES [dbo].[AchFileHeaderTemplate] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchAccountToken_CreatedBy_Id_Active] ON [dbo].[AchAccountToken] ([CreatedBy], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchAccountToken_EncryptionKeyVersion_Id_Active] ON [dbo].[AchAccountToken] ([EncryptionKeyVersion], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchBatchHeaderTemplate_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchBatchHeaderTemplate] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchBatchHeaderTemplate_FileHeaderTemplateId_Active] ON [dbo].[AchBatchHeaderTemplate] ([AchFileHeaderTemplateId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileHeaderTemplate_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchFileHeaderTemplate] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224204800_AddAccountTokensAndHeaderTemplates'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224204800_AddAccountTokensAndHeaderTemplates', N'10.0.16');
END;

COMMIT;
GO

