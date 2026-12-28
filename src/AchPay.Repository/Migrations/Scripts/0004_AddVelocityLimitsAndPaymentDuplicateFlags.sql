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

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    CREATE TABLE [dbo].[AchPayment] (
        [Id] uniqueidentifier NOT NULL,
        [IdempotencyKey] nvarchar(128) NOT NULL,
        [RequestHash] nvarchar(64) NOT NULL,
        [AchBatchHeaderTemplateId] uniqueidentifier NOT NULL,
        [AccountTokenId] uniqueidentifier NOT NULL,
        [Direction] nvarchar(16) NOT NULL,
        [EntryType] nvarchar(16) NOT NULL,
        [TransactionCode] nvarchar(2) NOT NULL,
        [AmountCents] bigint NOT NULL,
        [SameDay] bit NOT NULL,
        [EffectiveEntryDate] date NOT NULL,
        [IndividualIdentificationNumber] nvarchar(15) NULL,
        [IndividualName] nvarchar(22) NOT NULL,
        [DiscretionaryData] nvarchar(2) NULL,
        [AddendaCount] int NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [StateSequence] int NOT NULL,
        [CanceledAt] datetimeoffset(7) NULL,
        [CancellationReason] nvarchar(256) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchPayment] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchPayment_AddendaCount] CHECK ([AddendaCount] BETWEEN 0 AND 9999),
        CONSTRAINT [CK_AchPayment_AmountCents] CHECK (([EntryType] = N'PRENOTE' AND [AmountCents] = 0) OR ([EntryType] = N'LIVE' AND [AmountCents] BETWEEN 1 AND 9999999999)),
        CONSTRAINT [CK_AchPayment_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchPayment_CanceledConsistency] CHECK (([Status] = N'CANCELED' AND [CanceledAt] IS NOT NULL AND DATEPART(TZOFFSET, [CanceledAt]) = 0) OR ([Status] <> N'CANCELED' AND [CanceledAt] IS NULL)),
        CONSTRAINT [CK_AchPayment_Direction] CHECK ([Direction] IN (N'DEBIT', N'CREDIT')),
        CONSTRAINT [CK_AchPayment_EntryType] CHECK ([EntryType] IN (N'LIVE', N'PRENOTE')),
        CONSTRAINT [CK_AchPayment_RequiredText] CHECK (LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0 AND DATALENGTH([RequestHash]) = 128 AND LEN(LTRIM(RTRIM([IndividualName]))) > 0),
        CONSTRAINT [CK_AchPayment_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchPayment_StateSequence] CHECK ([StateSequence] >= 1),
        CONSTRAINT [CK_AchPayment_Status] CHECK ([Status] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')),
        CONSTRAINT [CK_AchPayment_TransactionCode] CHECK ([TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')),
        CONSTRAINT [FK_AchPayment_AchAccountToken] FOREIGN KEY ([AccountTokenId]) REFERENCES [dbo].[AchAccountToken] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchPayment_AchBatchHeaderTemplate] FOREIGN KEY ([AchBatchHeaderTemplateId]) REFERENCES [dbo].[AchBatchHeaderTemplate] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    CREATE TABLE [dbo].[AchPaymentAddenda] (
        [Id] uniqueidentifier NOT NULL,
        [AchPaymentId] uniqueidentifier NOT NULL,
        [SequenceNumber] int NOT NULL,
        [AddendaTypeCode] nvarchar(2) NOT NULL,
        [PaymentRelatedInformation] nvarchar(80) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchPaymentAddenda] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchPaymentAddenda_AddendaTypeCode] CHECK ([AddendaTypeCode] = N'05'),
        CONSTRAINT [CK_AchPaymentAddenda_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchPaymentAddenda_PaymentRelatedInfo] CHECK (LEN(LTRIM(RTRIM([PaymentRelatedInformation]))) > 0),
        CONSTRAINT [CK_AchPaymentAddenda_SequenceNumber] CHECK ([SequenceNumber] BETWEEN 1 AND 9999),
        CONSTRAINT [CK_AchPaymentAddenda_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [FK_AchPaymentAddenda_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    CREATE TABLE [dbo].[AchPaymentStateHistory] (
        [Id] uniqueidentifier NOT NULL,
        [AchPaymentId] uniqueidentifier NOT NULL,
        [SequenceNumber] int NOT NULL,
        [FromStatus] nvarchar(32) NULL,
        [ToStatus] nvarchar(32) NOT NULL,
        [Reason] nvarchar(256) NULL,
        [OccurredAt] datetimeoffset(7) NOT NULL,
        [Actor] nvarchar(50) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchPaymentStateHistory] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchPaymentStateHistory_Actor] CHECK (LEN(LTRIM(RTRIM([Actor]))) > 0),
        CONSTRAINT [CK_AchPaymentStateHistory_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchPaymentStateHistory_FromStatus] CHECK ([FromStatus] IS NULL OR [FromStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')),
        CONSTRAINT [CK_AchPaymentStateHistory_OccurredAtUtc] CHECK (DATEPART(TZOFFSET, [OccurredAt]) = 0),
        CONSTRAINT [CK_AchPaymentStateHistory_SequenceNumber] CHECK ([SequenceNumber] >= 1),
        CONSTRAINT [CK_AchPaymentStateHistory_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchPaymentStateHistory_StatusChanged] CHECK ([FromStatus] IS NULL OR [FromStatus] <> [ToStatus]),
        CONSTRAINT [CK_AchPaymentStateHistory_ToStatus] CHECK ([ToStatus] IN (N'PENDING', N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'RETURNED', N'CANCELED', N'FAILED')),
        CONSTRAINT [FK_AchPaymentStateHistory_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_AccountTokenId_Active] ON [dbo].[AchPayment] ([AccountTokenId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_AchBatchHeaderTemplateId_Active] ON [dbo].[AchPayment] ([AchBatchHeaderTemplateId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchPayment] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_CreatedBy_Status_EffectiveEntryDate_Active] ON [dbo].[AchPayment] ([CreatedBy], [Status], [EffectiveEntryDate], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchPayment_CreatedBy_IdempotencyKey_Active] ON [dbo].[AchPayment] ([CreatedBy], [IdempotencyKey]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchPaymentAddenda_AchPaymentId_SequenceNumber_Active] ON [dbo].[AchPaymentAddenda] ([AchPaymentId], [SequenceNumber]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchPaymentStateHistory_AchPaymentId_SequenceNumber_Active] ON [dbo].[AchPaymentStateHistory] ([AchPaymentId], [SequenceNumber]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227235404_AddAchPaymentsAndStateHistory'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261227235404_AddAchPaymentsAndStateHistory', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD [DuplicateFlag] nvarchar(32) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD [DuplicateOfPaymentId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    CREATE TABLE [dbo].[AchVelocityLimit] (
        [Id] uniqueidentifier NOT NULL,
        [ClientId] nvarchar(50) NOT NULL,
        [MaxSingleDebitCents] bigint NOT NULL,
        [MaxBatchDebitCents] bigint NOT NULL,
        [MaxDailyDebitCents] bigint NOT NULL,
        [MaxSingleCreditCents] bigint NOT NULL,
        [MaxBatchCreditCents] bigint NOT NULL,
        [MaxDailyCreditCents] bigint NOT NULL,
        [MaxDailyPaymentCount] int NOT NULL,
        [DuplicateWindowHours] int NOT NULL,
        [DuplicateAction] nvarchar(16) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchVelocityLimit] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchVelocityLimit_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchVelocityLimit_ClientId] CHECK (LEN(LTRIM(RTRIM([ClientId]))) > 0),
        CONSTRAINT [CK_AchVelocityLimit_CreditHierarchy] CHECK ([MaxSingleCreditCents] > 0 AND [MaxSingleCreditCents] <= [MaxBatchCreditCents] AND [MaxBatchCreditCents] <= [MaxDailyCreditCents]),
        CONSTRAINT [CK_AchVelocityLimit_DailyCount] CHECK ([MaxDailyPaymentCount] > 0),
        CONSTRAINT [CK_AchVelocityLimit_DebitHierarchy] CHECK ([MaxSingleDebitCents] > 0 AND [MaxSingleDebitCents] <= [MaxBatchDebitCents] AND [MaxBatchDebitCents] <= [MaxDailyDebitCents]),
        CONSTRAINT [CK_AchVelocityLimit_DuplicateAction] CHECK ([DuplicateAction] IN (N'REJECT', N'FLAG')),
        CONSTRAINT [CK_AchVelocityLimit_DuplicateWindowHours] CHECK ([DuplicateWindowHours] BETWEEN 0 AND 720),
        CONSTRAINT [CK_AchVelocityLimit_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_CreatedBy_AccountTokenId_EffectiveEntryDate_Active] ON [dbo].[AchPayment] ([CreatedBy], [AccountTokenId], [EffectiveEntryDate], [CreatedAt]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    EXEC(N'ALTER TABLE [dbo].[AchPayment] ADD CONSTRAINT [CK_AchPayment_DuplicateConsistency] CHECK (([DuplicateFlag] IS NULL AND [DuplicateOfPaymentId] IS NULL) OR ([DuplicateFlag] = N''FLAGGED_DUPLICATE'' AND [DuplicateOfPaymentId] IS NOT NULL))');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchVelocityLimit_ClientId_Active] ON [dbo].[AchVelocityLimit] ([ClientId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228001418_AddVelocityLimitsAndPaymentDuplicateFlags', N'10.0.16');
END;

COMMIT;
GO

