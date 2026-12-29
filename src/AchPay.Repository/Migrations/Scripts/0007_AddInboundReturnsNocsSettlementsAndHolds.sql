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

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD [AchBatchId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD [AchGeneratedFileId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD [TraceNumber] nvarchar(15) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE TABLE [dbo].[AchGeneratedFile] (
        [Id] uniqueidentifier NOT NULL,
        [AchFileHeaderTemplateId] uniqueidentifier NOT NULL,
        [FileName] nvarchar(128) NOT NULL,
        [ImmediateDestination] nvarchar(10) NOT NULL,
        [ImmediateOrigin] nvarchar(10) NOT NULL,
        [ImmediateDestinationName] nvarchar(23) NOT NULL,
        [ImmediateOriginName] nvarchar(23) NOT NULL,
        [ReferenceCode] nvarchar(8) NULL,
        [FileCreationDate] date NOT NULL,
        [FileCreationTime] nvarchar(4) NOT NULL,
        [FileIdModifier] nvarchar(1) NOT NULL,
        [BatchCount] int NOT NULL,
        [BlockCount] int NOT NULL,
        [EntryAddendaCount] int NOT NULL,
        [EntryHash] nvarchar(10) NOT NULL,
        [TotalDebitCents] bigint NOT NULL,
        [TotalCreditCents] bigint NOT NULL,
        [TotalLineCount] int NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [StorageProvider] nvarchar(32) NOT NULL,
        [StorageReference] nvarchar(256) NOT NULL,
        [EncryptionKeyVersion] nvarchar(50) NOT NULL,
        [ContentSha256] nvarchar(64) NOT NULL,
        [ContentByteLength] bigint NOT NULL,
        [GeneratedAt] datetimeoffset(7) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchGeneratedFile] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchGeneratedFile_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchGeneratedFile_ContentSha256] CHECK (DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'),
        CONSTRAINT [CK_AchGeneratedFile_Counts] CHECK ([BatchCount] BETWEEN 1 AND 999999 AND [BlockCount] BETWEEN 1 AND 999999 AND [EntryAddendaCount] BETWEEN 1 AND 99999999),
        CONSTRAINT [CK_AchGeneratedFile_EntryHash] CHECK (DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchGeneratedFile_FileCreationTime] CHECK (DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchGeneratedFile_FileIdModifier] CHECK (DATALENGTH([FileIdModifier]) = 2 AND ((UNICODE([FileIdModifier]) BETWEEN 65 AND 90) OR (UNICODE([FileIdModifier]) BETWEEN 48 AND 57))),
        CONSTRAINT [CK_AchGeneratedFile_GeneratedAtUtc] CHECK (DATEPART(TZOFFSET, [GeneratedAt]) = 0),
        CONSTRAINT [CK_AchGeneratedFile_RequiredText] CHECK (LEN(LTRIM(RTRIM([FileName]))) > 0 AND DATALENGTH([ImmediateDestination]) = 20 AND DATALENGTH([ImmediateOrigin]) = 20 AND LEN(LTRIM(RTRIM([ImmediateDestinationName]))) > 0 AND LEN(LTRIM(RTRIM([ImmediateOriginName]))) > 0),
        CONSTRAINT [CK_AchGeneratedFile_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchGeneratedFile_Status] CHECK ([Status] IN (N'GENERATED', N'TRANSMITTING', N'TRANSMITTED', N'ACKNOWLEDGED', N'FAILED')),
        CONSTRAINT [CK_AchGeneratedFile_Storage] CHECK ([StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0),
        CONSTRAINT [CK_AchGeneratedFile_TotalLineCount] CHECK ([TotalLineCount] >= 10 AND [TotalLineCount] % 10 = 0 AND [TotalLineCount] = [BlockCount] * 10),
        CONSTRAINT [CK_AchGeneratedFile_Totals] CHECK ([TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999),
        CONSTRAINT [FK_AchGeneratedFile_AchFileHeaderTemplate] FOREIGN KEY ([AchFileHeaderTemplateId]) REFERENCES [dbo].[AchFileHeaderTemplate] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE TABLE [dbo].[AchGeneratedFileContent] (
        [Id] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [Ciphertext] nvarchar(max) NOT NULL,
        [EncryptionKeyVersion] nvarchar(50) NOT NULL,
        [ContentSha256] nvarchar(64) NOT NULL,
        [PlaintextByteLength] bigint NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchGeneratedFileContent] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchGeneratedFileContent_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchGeneratedFileContent_Ciphertext] CHECK (LEN(LTRIM(RTRIM([Ciphertext]))) > 0),
        CONSTRAINT [CK_AchGeneratedFileContent_ContentSha256] CHECK (DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'),
        CONSTRAINT [CK_AchGeneratedFileContent_EncryptionKeyVersion] CHECK (LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0),
        CONSTRAINT [CK_AchGeneratedFileContent_PlaintextByteLength] CHECK ([PlaintextByteLength] > 0),
        CONSTRAINT [CK_AchGeneratedFileContent_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE TABLE [dbo].[AchBatch] (
        [Id] uniqueidentifier NOT NULL,
        [AchGeneratedFileId] uniqueidentifier NOT NULL,
        [AchBatchHeaderTemplateId] uniqueidentifier NOT NULL,
        [BatchNumber] int NOT NULL,
        [ServiceClassCode] nvarchar(3) NOT NULL,
        [CompanyName] nvarchar(16) NOT NULL,
        [CompanyDiscretionaryData] nvarchar(20) NULL,
        [CompanyIdentification] nvarchar(10) NOT NULL,
        [StandardEntryClassCode] nvarchar(3) NOT NULL,
        [CompanyEntryDescription] nvarchar(10) NOT NULL,
        [CompanyDescriptiveDate] nvarchar(6) NULL,
        [EffectiveEntryDate] date NOT NULL,
        [OriginatingDfiIdentification] nvarchar(8) NOT NULL,
        [PaymentCount] int NOT NULL,
        [EntryAddendaCount] int NOT NULL,
        [EntryHash] nvarchar(10) NOT NULL,
        [TotalDebitCents] bigint NOT NULL,
        [TotalCreditCents] bigint NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchBatch] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchBatch_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchBatch_BatchNumber] CHECK ([BatchNumber] BETWEEN 1 AND 9999999),
        CONSTRAINT [CK_AchBatch_Counts] CHECK ([PaymentCount] >= 1 AND [EntryAddendaCount] BETWEEN 1 AND 999999),
        CONSTRAINT [CK_AchBatch_EntryHash] CHECK (DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchBatch_OriginatingDfi] CHECK (DATALENGTH([OriginatingDfiIdentification]) = 16 AND [OriginatingDfiIdentification] NOT LIKE N'%[^0-9]%' AND [OriginatingDfiIdentification] <> N'00000000'),
        CONSTRAINT [CK_AchBatch_RequiredText] CHECK (LEN(LTRIM(RTRIM([CompanyName]))) > 0 AND LEN(LTRIM(RTRIM([CompanyIdentification]))) > 0 AND LEN(LTRIM(RTRIM([CompanyEntryDescription]))) > 0),
        CONSTRAINT [CK_AchBatch_ServiceClassCode] CHECK ([ServiceClassCode] IN (N'200', N'220', N'225')),
        CONSTRAINT [CK_AchBatch_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchBatch_StandardEntryClassCode] CHECK ([StandardEntryClassCode] IN (N'PPD', N'CCD', N'WEB', N'TEL', N'CTX', N'ARC', N'BOC', N'POP', N'RCK', N'CIE')),
        CONSTRAINT [CK_AchBatch_Status] CHECK ([Status] IN (N'BATCHED', N'FILE_GENERATED', N'TRANSMITTED', N'SETTLED', N'FAILED')),
        CONSTRAINT [CK_AchBatch_Totals] CHECK ([TotalDebitCents] BETWEEN 0 AND 999999999999 AND [TotalCreditCents] BETWEEN 0 AND 999999999999),
        CONSTRAINT [FK_AchBatch_AchBatchHeaderTemplate] FOREIGN KEY ([AchBatchHeaderTemplateId]) REFERENCES [dbo].[AchBatchHeaderTemplate] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchBatch_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE TABLE [dbo].[AchFileTraceMapping] (
        [Id] uniqueidentifier NOT NULL,
        [AchGeneratedFileId] uniqueidentifier NOT NULL,
        [AchBatchId] uniqueidentifier NOT NULL,
        [AchPaymentId] uniqueidentifier NOT NULL,
        [TraceNumber] nvarchar(15) NOT NULL,
        [BatchNumber] int NOT NULL,
        [EntrySequenceNumber] int NOT NULL,
        [TransactionCode] nvarchar(2) NOT NULL,
        [Direction] nvarchar(16) NOT NULL,
        [AmountCents] bigint NOT NULL,
        [EffectiveEntryDate] date NOT NULL,
        [AddendaCount] int NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchFileTraceMapping] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchFileTraceMapping_AddendaCount] CHECK ([AddendaCount] BETWEEN 0 AND 9999),
        CONSTRAINT [CK_AchFileTraceMapping_AmountCents] CHECK ([AmountCents] BETWEEN 0 AND 9999999999),
        CONSTRAINT [CK_AchFileTraceMapping_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchFileTraceMapping_BatchNumber] CHECK ([BatchNumber] BETWEEN 1 AND 9999999),
        CONSTRAINT [CK_AchFileTraceMapping_Direction] CHECK ([Direction] IN (N'DEBIT', N'CREDIT')),
        CONSTRAINT [CK_AchFileTraceMapping_EntrySequenceNumber] CHECK ([EntrySequenceNumber] >= 1),
        CONSTRAINT [CK_AchFileTraceMapping_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchFileTraceMapping_TraceNumber] CHECK (DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchFileTraceMapping_TransactionCode] CHECK ([TransactionCode] IN (N'22', N'23', N'27', N'28', N'32', N'33', N'37', N'38')),
        CONSTRAINT [FK_AchFileTraceMapping_AchBatch] FOREIGN KEY ([AchBatchId]) REFERENCES [dbo].[AchBatch] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchFileTraceMapping_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchFileTraceMapping_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_AchBatchId_Active] ON [dbo].[AchPayment] ([AchBatchId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchPayment_AchGeneratedFileId_Active] ON [dbo].[AchPayment] ([AchGeneratedFileId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchPayment_TraceNumber] ON [dbo].[AchPayment] ([TraceNumber]) WHERE [TraceNumber] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'ALTER TABLE [dbo].[AchPayment] ADD CONSTRAINT [CK_AchPayment_BatchLinkConsistency] CHECK (([Status] IN (N''PENDING'', N''CANCELED'') AND [AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([Status] IN (N''BATCHED'', N''FILE_GENERATED'', N''TRANSMITTED'', N''SETTLED'', N''RETURNED'') AND [AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N''%[^0-9]%'') OR ([Status] = N''FAILED'' AND (([AchBatchId] IS NULL AND [AchGeneratedFileId] IS NULL AND [TraceNumber] IS NULL) OR ([AchBatchId] IS NOT NULL AND [AchGeneratedFileId] IS NOT NULL AND [TraceNumber] IS NOT NULL AND DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N''%[^0-9]%''))))');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchBatch_BatchHeaderTemplateId_Active] ON [dbo].[AchBatch] ([AchBatchHeaderTemplateId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchBatch_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchBatch] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchBatch_CreatedBy_Status_EffectiveEntryDate_Active] ON [dbo].[AchBatch] ([CreatedBy], [Status], [EffectiveEntryDate], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchBatch_FileId_BatchNumber_Active] ON [dbo].[AchBatch] ([AchGeneratedFileId], [BatchNumber]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTraceMapping_AchBatchId_Active] ON [dbo].[AchFileTraceMapping] ([AchBatchId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTraceMapping_FileId_CreatedAt_Id_Active] ON [dbo].[AchFileTraceMapping] ([AchGeneratedFileId], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchFileTraceMapping_AchPaymentId_Active] ON [dbo].[AchFileTraceMapping] ([AchPaymentId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE UNIQUE INDEX [UQ_AchFileTraceMapping_TraceNumber] ON [dbo].[AchFileTraceMapping] ([TraceNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchGeneratedFile_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchGeneratedFile] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchGeneratedFile_CreatedBy_Status_CreatedAt_Id_Active] ON [dbo].[AchGeneratedFile] ([CreatedBy], [Status], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchGeneratedFile_Template_CreationDate_Active] ON [dbo].[AchGeneratedFile] ([AchFileHeaderTemplateId], [FileCreationDate]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    CREATE UNIQUE INDEX [UQ_AchGeneratedFile_Template_CreationDate_Modifier] ON [dbo].[AchGeneratedFile] ([AchFileHeaderTemplateId], [FileCreationDate], [FileIdModifier]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchGeneratedFileContent_KeyVersion_Id_Active] ON [dbo].[AchGeneratedFileContent] ([EncryptionKeyVersion], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchGeneratedFileContent_FileId_Active] ON [dbo].[AchGeneratedFileContent] ([FileId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD CONSTRAINT [FK_AchPayment_AchBatch] FOREIGN KEY ([AchBatchId]) REFERENCES [dbo].[AchBatch] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    ALTER TABLE [dbo].[AchPayment] ADD CONSTRAINT [FK_AchPayment_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228005836_AddAchFilesBatchesTraceMappingsAndContentStore', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    CREATE TABLE [dbo].[AchDispatchRun] (
        [Id] uniqueidentifier NOT NULL,
        [RunType] nvarchar(32) NOT NULL,
        [Scope] nvarchar(32) NOT NULL,
        [TargetClientId] nvarchar(50) NULL,
        [CutoffWindowKey] nvarchar(64) NULL,
        [Status] nvarchar(32) NOT NULL,
        [LockOwnerId] nvarchar(100) NULL,
        [StartedAt] datetimeoffset(7) NOT NULL,
        [CompletedAt] datetimeoffset(7) NULL,
        [FilesAttempted] int NOT NULL,
        [FilesTransmitted] int NOT NULL,
        [FilesAcknowledged] int NOT NULL,
        [FilesRetryScheduled] int NOT NULL,
        [FilesFailed] int NOT NULL,
        [ErrorMessage] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchDispatchRun] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchDispatchRun_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchDispatchRun_Counts] CHECK ([FilesAttempted] >= 0 AND [FilesTransmitted] >= 0 AND [FilesAcknowledged] >= 0 AND [FilesRetryScheduled] >= 0 AND [FilesFailed] >= 0),
        CONSTRAINT [CK_AchDispatchRun_RunType] CHECK ([RunType] IN (N'MANUAL', N'SCHEDULED_SAME_DAY', N'SCHEDULED_STANDARD', N'RETRY_SWEEP', N'ACK_POLL_SWEEP', N'RECOVERY_SWEEP')),
        CONSTRAINT [CK_AchDispatchRun_Scope] CHECK (([Scope] = N'CLIENT' AND [TargetClientId] IS NOT NULL AND LEN(LTRIM(RTRIM([TargetClientId]))) > 0) OR ([Scope] = N'ALL_CLIENTS' AND [TargetClientId] IS NULL)),
        CONSTRAINT [CK_AchDispatchRun_SkippedCutoffKey] CHECK ([Status] <> N'SKIPPED_LOCK_UNAVAILABLE' OR [CutoffWindowKey] IS NULL),
        CONSTRAINT [CK_AchDispatchRun_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchDispatchRun_Status] CHECK ([Status] IN (N'IN_PROGRESS', N'COMPLETED', N'COMPLETED_WITH_ERRORS', N'SKIPPED_LOCK_UNAVAILABLE', N'FAILED')),
        CONSTRAINT [CK_AchDispatchRun_TimestampsUtc] CHECK (DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt])))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    CREATE TABLE [dbo].[AchFileTransmission] (
        [Id] uniqueidentifier NOT NULL,
        [AchGeneratedFileId] uniqueidentifier NOT NULL,
        [AchDispatchRunId] uniqueidentifier NULL,
        [AttemptNumber] int NOT NULL,
        [MaxAttempts] int NOT NULL,
        [TransportType] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [OdfiReferenceId] nvarchar(128) NULL,
        [AcknowledgmentCode] nvarchar(32) NULL,
        [HttpStatusCode] int NULL,
        [ErrorCode] nvarchar(64) NULL,
        [ErrorMessage] nvarchar(500) NULL,
        [StartedAt] datetimeoffset(7) NOT NULL,
        [CompletedAt] datetimeoffset(7) NULL,
        [AcknowledgedAt] datetimeoffset(7) NULL,
        [NextRetryAt] datetimeoffset(7) NULL,
        [LastAckPolledAt] datetimeoffset(7) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchFileTransmission] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchFileTransmission_Attempts] CHECK ([AttemptNumber] >= 1 AND [MaxAttempts] >= 1 AND [AttemptNumber] <= [MaxAttempts]),
        CONSTRAINT [CK_AchFileTransmission_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchFileTransmission_HttpStatusCode] CHECK ([HttpStatusCode] IS NULL OR [HttpStatusCode] BETWEEN 100 AND 599),
        CONSTRAINT [CK_AchFileTransmission_NextRetryConsistency] CHECK (([Status] = N'RETRY_SCHEDULED' AND [NextRetryAt] IS NOT NULL) OR ([Status] <> N'RETRY_SCHEDULED' AND [NextRetryAt] IS NULL)),
        CONSTRAINT [CK_AchFileTransmission_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchFileTransmission_Status] CHECK ([Status] IN (N'IN_PROGRESS', N'PENDING_ACK', N'ACKNOWLEDGED', N'REJECTED', N'RETRY_SCHEDULED', N'FAILED')),
        CONSTRAINT [CK_AchFileTransmission_TimestampsUtc] CHECK (DATEPART(TZOFFSET, [StartedAt]) = 0 AND ([CompletedAt] IS NULL OR (DATEPART(TZOFFSET, [CompletedAt]) = 0 AND [CompletedAt] >= [StartedAt])) AND ([AcknowledgedAt] IS NULL OR DATEPART(TZOFFSET, [AcknowledgedAt]) = 0) AND ([NextRetryAt] IS NULL OR DATEPART(TZOFFSET, [NextRetryAt]) = 0) AND ([LastAckPolledAt] IS NULL OR DATEPART(TZOFFSET, [LastAckPolledAt]) = 0)),
        CONSTRAINT [CK_AchFileTransmission_TransportType] CHECK ([TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')),
        CONSTRAINT [FK_AchFileTransmission_AchDispatchRun] FOREIGN KEY ([AchDispatchRunId]) REFERENCES [dbo].[AchDispatchRun] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchFileTransmission_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    CREATE TABLE [dbo].[AchTransmittedFileArchive] (
        [Id] uniqueidentifier NOT NULL,
        [AchGeneratedFileId] uniqueidentifier NOT NULL,
        [AchFileTransmissionId] uniqueidentifier NOT NULL,
        [FileName] nvarchar(128) NOT NULL,
        [TransportType] nvarchar(32) NOT NULL,
        [StorageProvider] nvarchar(32) NOT NULL,
        [StorageReference] nvarchar(256) NOT NULL,
        [EncryptionKeyVersion] nvarchar(50) NOT NULL,
        [ContentSha256] nvarchar(64) NOT NULL,
        [ContentByteLength] bigint NOT NULL,
        [ArchivedAt] datetimeoffset(7) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchTransmittedFileArchive] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchTransmittedFileArchive_ArchivedAtUtc] CHECK (DATEPART(TZOFFSET, [ArchivedAt]) = 0),
        CONSTRAINT [CK_AchTransmittedFileArchive_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchTransmittedFileArchive_ContentSha256] CHECK (DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-fA-F]%'),
        CONSTRAINT [CK_AchTransmittedFileArchive_FileName] CHECK (LEN(LTRIM(RTRIM([FileName]))) > 0),
        CONSTRAINT [CK_AchTransmittedFileArchive_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchTransmittedFileArchive_Storage] CHECK ([StorageProvider] IN (N'SqlServer', N'AzureBlob') AND LEN(LTRIM(RTRIM([StorageReference]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND [ContentByteLength] > 0),
        CONSTRAINT [CK_AchTransmittedFileArchive_TransportType] CHECK ([TransportType] IN (N'LocalMock', N'BankApi', N'Sftp')),
        CONSTRAINT [FK_AchTransmittedFileArchive_AchFileTransmission] FOREIGN KEY ([AchFileTransmissionId]) REFERENCES [dbo].[AchFileTransmission] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchTransmittedFileArchive_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchDispatchRun_CreatedAt_Id_Active] ON [dbo].[AchDispatchRun] ([CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchDispatchRun_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchDispatchRun] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchDispatchRun_Status_UpdatedAt_Active] ON [dbo].[AchDispatchRun] ([Status], [UpdatedAt]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchDispatchRun_CutoffWindowKey_Active] ON [dbo].[AchDispatchRun] ([CutoffWindowKey]) WHERE [RemovedAt] IS NULL AND [CutoffWindowKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    CREATE INDEX [IX_AchFileTransmission_AchDispatchRunId] ON [dbo].[AchFileTransmission] ([AchDispatchRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTransmission_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchFileTransmission] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTransmission_Status_LastAckPolledAt_Active] ON [dbo].[AchFileTransmission] ([Status], [LastAckPolledAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTransmission_Status_NextRetryAt_Active] ON [dbo].[AchFileTransmission] ([Status], [NextRetryAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchFileTransmission_Status_StartedAt_Active] ON [dbo].[AchFileTransmission] ([Status], [StartedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchFileTransmission_FileId_AttemptNumber_Active] ON [dbo].[AchFileTransmission] ([AchGeneratedFileId], [AttemptNumber]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchFileTransmission_FileId_InProgress_Active] ON [dbo].[AchFileTransmission] ([AchGeneratedFileId]) WHERE [RemovedAt] IS NULL AND [Status] = N''IN_PROGRESS''');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchTransmittedFileArchive_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchTransmittedFileArchive] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchTransmittedFileArchive_FileId_CreatedAt_Id_Active] ON [dbo].[AchTransmittedFileArchive] ([AchGeneratedFileId], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchTransmittedFileArchive_TransmissionId_Active] ON [dbo].[AchTransmittedFileArchive] ([AchFileTransmissionId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228035610_AddOdfiTransmissionArchivesAndDispatchRuns', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE TABLE [dbo].[AchInboundFile] (
        [Id] uniqueidentifier NOT NULL,
        [FileName] nvarchar(128) NULL,
        [ContentSha256] nvarchar(64) NOT NULL,
        [FileType] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [ImmediateDestination] nvarchar(10) NULL,
        [ImmediateOrigin] nvarchar(10) NULL,
        [FileCreationDate] date NULL,
        [FileCreationTime] nvarchar(4) NULL,
        [FileIdModifier] nvarchar(1) NULL,
        [BatchCount] int NOT NULL,
        [BlockCount] int NOT NULL,
        [EntryAddendaCount] int NOT NULL,
        [EntryHash] nvarchar(10) NULL,
        [TotalDebitCents] bigint NOT NULL,
        [TotalCreditCents] bigint NOT NULL,
        [ReturnCount] int NOT NULL,
        [NocCount] int NOT NULL,
        [SettlementCount] int NOT NULL,
        [MatchedEntryCount] int NOT NULL,
        [UnmatchedEntryCount] int NOT NULL,
        [ErrorCode] nvarchar(64) NULL,
        [ErrorMessage] nvarchar(500) NULL,
        [ProcessedAt] datetimeoffset(7) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchInboundFile] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchInboundFile_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchInboundFile_ContentSha256] CHECK (DATALENGTH([ContentSha256]) = 128 AND [ContentSha256] NOT LIKE N'%[^0-9a-f]%'),
        CONSTRAINT [CK_AchInboundFile_Counts] CHECK ([BatchCount] >= 0 AND [BlockCount] >= 0 AND [EntryAddendaCount] >= 0 AND [TotalDebitCents] >= 0 AND [TotalCreditCents] >= 0 AND [ReturnCount] >= 0 AND [NocCount] >= 0 AND [SettlementCount] >= 0 AND [MatchedEntryCount] >= 0 AND [UnmatchedEntryCount] >= 0),
        CONSTRAINT [CK_AchInboundFile_EntryHash] CHECK ([EntryHash] IS NULL OR (DATALENGTH([EntryHash]) = 20 AND [EntryHash] NOT LIKE N'%[^0-9]%')),
        CONSTRAINT [CK_AchInboundFile_FileCreationTime] CHECK ([FileCreationTime] IS NULL OR (DATALENGTH([FileCreationTime]) = 8 AND [FileCreationTime] NOT LIKE N'%[^0-9]%')),
        CONSTRAINT [CK_AchInboundFile_FileType] CHECK ([FileType] IN (N'RETURN', N'NOC', N'SETTLEMENT', N'MIXED', N'UNKNOWN')),
        CONSTRAINT [CK_AchInboundFile_ProcessedAtUtc] CHECK (DATEPART(TZOFFSET, [ProcessedAt]) = 0),
        CONSTRAINT [CK_AchInboundFile_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchInboundFile_Status] CHECK ([Status] IN (N'PROCESSED', N'FAILED'))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE TABLE [dbo].[AchNotificationOfChange] (
        [Id] uniqueidentifier NOT NULL,
        [AchInboundFileId] uniqueidentifier NOT NULL,
        [AchPaymentId] uniqueidentifier NULL,
        [AccountTokenId] uniqueidentifier NULL,
        [OriginalTraceNumber] nvarchar(15) NOT NULL,
        [NocTraceNumber] nvarchar(15) NOT NULL,
        [ChangeCode] nvarchar(3) NOT NULL,
        [OriginalRdfiIdentification] nvarchar(8) NOT NULL,
        [CorrectedDataEncrypted] nvarchar(1024) NOT NULL,
        [EncryptionKeyVersion] nvarchar(50) NOT NULL,
        [MaskedCorrectedAccountNumber] nvarchar(24) NULL,
        [CorrectedRoutingNumber] nvarchar(9) NULL,
        [CorrectedAccountType] nvarchar(16) NULL,
        [CorrectedTransactionCode] nvarchar(2) NULL,
        [MaskedCorrectedDataSummary] nvarchar(200) NOT NULL,
        [ComplianceDeadlineDate] date NOT NULL,
        [MatchStatus] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [AppliedAt] datetimeoffset(7) NULL,
        [AppliedBy] nvarchar(50) NULL,
        [DismissedAt] datetimeoffset(7) NULL,
        [DismissedBy] nvarchar(50) NULL,
        [ResolutionNotes] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchNotificationOfChange] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchNotificationOfChange_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchNotificationOfChange_ChangeCode] CHECK (DATALENGTH([ChangeCode]) = 6 AND [ChangeCode] LIKE N'C[0-9][0-9]'),
        CONSTRAINT [CK_AchNotificationOfChange_CorrectedAccountType] CHECK ([CorrectedAccountType] IS NULL OR [CorrectedAccountType] IN (N'CHECKING', N'SAVINGS')),
        CONSTRAINT [CK_AchNotificationOfChange_CorrectedRouting] CHECK ([CorrectedRoutingNumber] IS NULL OR (DATALENGTH([CorrectedRoutingNumber]) = 18 AND [CorrectedRoutingNumber] NOT LIKE N'%[^0-9]%')),
        CONSTRAINT [CK_AchNotificationOfChange_MatchStatus] CHECK ([MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')),
        CONSTRAINT [CK_AchNotificationOfChange_OriginalRdfi] CHECK (DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchNotificationOfChange_RequiredEncryption] CHECK (LEN(LTRIM(RTRIM([CorrectedDataEncrypted]))) > 0 AND LEN(LTRIM(RTRIM([EncryptionKeyVersion]))) > 0 AND LEN(LTRIM(RTRIM([MaskedCorrectedDataSummary]))) > 0),
        CONSTRAINT [CK_AchNotificationOfChange_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchNotificationOfChange_Status] CHECK ([Status] IN (N'PENDING', N'APPLIED', N'DISMISSED')),
        CONSTRAINT [CK_AchNotificationOfChange_StatusConsistency] CHECK (([Status] = N'PENDING' AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'APPLIED' AND [AppliedAt] IS NOT NULL AND [AppliedBy] IS NOT NULL AND DATEPART(TZOFFSET, [AppliedAt]) = 0 AND [DismissedAt] IS NULL AND [DismissedBy] IS NULL) OR ([Status] = N'DISMISSED' AND [DismissedAt] IS NOT NULL AND [DismissedBy] IS NOT NULL AND DATEPART(TZOFFSET, [DismissedAt]) = 0 AND [AppliedAt] IS NULL AND [AppliedBy] IS NULL)),
        CONSTRAINT [CK_AchNotificationOfChange_TraceNumbers] CHECK (DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([NocTraceNumber]) = 30 AND [NocTraceNumber] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [FK_AchNotificationOfChange_AchAccountToken] FOREIGN KEY ([AccountTokenId]) REFERENCES [dbo].[AchAccountToken] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchNotificationOfChange_AchInboundFile] FOREIGN KEY ([AchInboundFileId]) REFERENCES [dbo].[AchInboundFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchNotificationOfChange_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE TABLE [dbo].[AchReturn] (
        [Id] uniqueidentifier NOT NULL,
        [AchInboundFileId] uniqueidentifier NOT NULL,
        [AchPaymentId] uniqueidentifier NULL,
        [AccountTokenId] uniqueidentifier NULL,
        [AchBatchId] uniqueidentifier NULL,
        [AchGeneratedFileId] uniqueidentifier NULL,
        [OriginalTraceNumber] nvarchar(15) NOT NULL,
        [ReturnTraceNumber] nvarchar(15) NOT NULL,
        [ReturnReasonCode] nvarchar(3) NOT NULL,
        [ReturnCategory] nvarchar(32) NOT NULL,
        [TransactionCode] nvarchar(2) NOT NULL,
        [PaymentDirection] nvarchar(16) NOT NULL,
        [AmountCents] bigint NOT NULL,
        [DateOfDeath] date NULL,
        [OriginalRdfiIdentification] nvarchar(8) NOT NULL,
        [AddendaInformation] nvarchar(44) NULL,
        [MatchStatus] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [ResolvedAt] datetimeoffset(7) NULL,
        [ResolvedBy] nvarchar(50) NULL,
        [ResolutionNotes] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchReturn] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchReturn_AmountCents] CHECK ([AmountCents] BETWEEN 0 AND 9999999999),
        CONSTRAINT [CK_AchReturn_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchReturn_Category] CHECK ([ReturnCategory] IN (N'UNAUTHORIZED', N'ADMINISTRATIVE', N'OTHER')),
        CONSTRAINT [CK_AchReturn_MatchStatus] CHECK ([MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')),
        CONSTRAINT [CK_AchReturn_OriginalRdfi] CHECK (DATALENGTH([OriginalRdfiIdentification]) = 16 AND [OriginalRdfiIdentification] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [CK_AchReturn_PaymentDirection] CHECK ([PaymentDirection] IN (N'DEBIT', N'CREDIT')),
        CONSTRAINT [CK_AchReturn_ReasonCode] CHECK (DATALENGTH([ReturnReasonCode]) = 6 AND [ReturnReasonCode] LIKE N'R[0-9][0-9]'),
        CONSTRAINT [CK_AchReturn_ResolvedConsistency] CHECK (([Status] = N'RESOLVED' AND [ResolvedAt] IS NOT NULL AND [ResolvedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ResolvedAt]) = 0) OR ([Status] = N'OPEN' AND [ResolvedAt] IS NULL AND [ResolvedBy] IS NULL)),
        CONSTRAINT [CK_AchReturn_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchReturn_Status] CHECK ([Status] IN (N'OPEN', N'RESOLVED')),
        CONSTRAINT [CK_AchReturn_TraceNumbers] CHECK (DATALENGTH([OriginalTraceNumber]) = 30 AND [OriginalTraceNumber] NOT LIKE N'%[^0-9]%' AND DATALENGTH([ReturnTraceNumber]) = 30 AND [ReturnTraceNumber] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [FK_AchReturn_AchAccountToken] FOREIGN KEY ([AccountTokenId]) REFERENCES [dbo].[AchAccountToken] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchReturn_AchBatch] FOREIGN KEY ([AchBatchId]) REFERENCES [dbo].[AchBatch] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchReturn_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchReturn_AchInboundFile] FOREIGN KEY ([AchInboundFileId]) REFERENCES [dbo].[AchInboundFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchReturn_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE TABLE [dbo].[AchSettlement] (
        [Id] uniqueidentifier NOT NULL,
        [AchInboundFileId] uniqueidentifier NULL,
        [AchPaymentId] uniqueidentifier NULL,
        [AchBatchId] uniqueidentifier NULL,
        [AchGeneratedFileId] uniqueidentifier NULL,
        [TraceNumber] nvarchar(15) NOT NULL,
        [AmountCents] bigint NOT NULL,
        [SettlementDate] date NOT NULL,
        [Source] nvarchar(32) NOT NULL,
        [OdfiReferenceId] nvarchar(128) NULL,
        [MatchStatus] nvarchar(32) NOT NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchSettlement] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchSettlement_AmountCents] CHECK ([AmountCents] BETWEEN 0 AND 9999999999),
        CONSTRAINT [CK_AchSettlement_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchSettlement_MatchStatus] CHECK ([MatchStatus] IN (N'MATCHED', N'UNMATCHED', N'INVALID_PAYMENT_STATE', N'ALREADY_PROCESSED')),
        CONSTRAINT [CK_AchSettlement_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchSettlement_Source] CHECK ([Source] IN (N'INBOUND_FILE', N'MANUAL_CONFIRMATION')),
        CONSTRAINT [CK_AchSettlement_SourceConsistency] CHECK (([Source] <> N'INBOUND_FILE') OR ([AchInboundFileId] IS NOT NULL)),
        CONSTRAINT [CK_AchSettlement_TraceNumber] CHECK (DATALENGTH([TraceNumber]) = 30 AND [TraceNumber] NOT LIKE N'%[^0-9]%'),
        CONSTRAINT [FK_AchSettlement_AchBatch] FOREIGN KEY ([AchBatchId]) REFERENCES [dbo].[AchBatch] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchSettlement_AchGeneratedFile] FOREIGN KEY ([AchGeneratedFileId]) REFERENCES [dbo].[AchGeneratedFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchSettlement_AchInboundFile] FOREIGN KEY ([AchInboundFileId]) REFERENCES [dbo].[AchInboundFile] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchSettlement_AchPayment] FOREIGN KEY ([AchPaymentId]) REFERENCES [dbo].[AchPayment] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE TABLE [dbo].[AchComplianceHold] (
        [Id] uniqueidentifier NOT NULL,
        [AccountTokenId] uniqueidentifier NOT NULL,
        [HoldType] nvarchar(32) NOT NULL,
        [ReasonCode] nvarchar(64) NOT NULL,
        [BlocksDebits] bit NOT NULL,
        [BlocksCredits] bit NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [SourceReturnId] uniqueidentifier NULL,
        [SourceNocId] uniqueidentifier NULL,
        [ReleasedAt] datetimeoffset(7) NULL,
        [ReleasedBy] nvarchar(50) NULL,
        [ReleaseReason] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset(7) NOT NULL,
        [CreatedBy] nvarchar(50) NOT NULL,
        [UpdatedAt] datetimeoffset(7) NOT NULL,
        [UpdatedBy] nvarchar(50) NOT NULL,
        [RemovedAt] datetimeoffset(7) NULL,
        [RemovedBy] nvarchar(50) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AchComplianceHold] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_AchComplianceHold_AuditUtcOffsets] CHECK (DATEPART(TZOFFSET, [CreatedAt]) = 0 AND DATEPART(TZOFFSET, [UpdatedAt]) = 0 AND ([RemovedAt] IS NULL OR DATEPART(TZOFFSET, [RemovedAt]) = 0)),
        CONSTRAINT [CK_AchComplianceHold_BlockFlags] CHECK ([BlocksDebits] = 1 OR [BlocksCredits] = 1),
        CONSTRAINT [CK_AchComplianceHold_HoldType] CHECK ([HoldType] IN (N'UNAUTHORIZED_RETURN', N'STOP_PAYMENT', N'REINITIATION_BLOCKED', N'NOC_CORRECTION_REQUIRED')),
        CONSTRAINT [CK_AchComplianceHold_ReleasedConsistency] CHECK (([Status] = N'RELEASED' AND [ReleasedAt] IS NOT NULL AND [ReleasedBy] IS NOT NULL AND DATEPART(TZOFFSET, [ReleasedAt]) = 0 AND LEN(LTRIM(RTRIM([ReleaseReason]))) > 0) OR ([Status] = N'ACTIVE' AND [ReleasedAt] IS NULL AND [ReleasedBy] IS NULL AND [ReleaseReason] IS NULL)),
        CONSTRAINT [CK_AchComplianceHold_RequiredReasonCode] CHECK (LEN(LTRIM(RTRIM([ReasonCode]))) > 0),
        CONSTRAINT [CK_AchComplianceHold_SoftDeleteConsistency] CHECK (([RemovedAt] IS NULL AND [RemovedBy] IS NULL) OR ([RemovedAt] IS NOT NULL AND [RemovedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([RemovedBy]))) > 0)),
        CONSTRAINT [CK_AchComplianceHold_Status] CHECK ([Status] IN (N'ACTIVE', N'RELEASED')),
        CONSTRAINT [FK_AchComplianceHold_AchAccountToken] FOREIGN KEY ([AccountTokenId]) REFERENCES [dbo].[AchAccountToken] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchComplianceHold_AchNotificationOfChange] FOREIGN KEY ([SourceNocId]) REFERENCES [dbo].[AchNotificationOfChange] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AchComplianceHold_AchReturn] FOREIGN KEY ([SourceReturnId]) REFERENCES [dbo].[AchReturn] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchComplianceHold_CreatedBy_AccountTokenId_Status_Active] ON [dbo].[AchComplianceHold] ([CreatedBy], [AccountTokenId], [Status]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchComplianceHold_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchComplianceHold] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchComplianceHold_SourceNocId] ON [dbo].[AchComplianceHold] ([SourceNocId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchComplianceHold_SourceReturnId] ON [dbo].[AchComplianceHold] ([SourceReturnId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchComplianceHold_AccountTokenId_HoldType_Active] ON [dbo].[AchComplianceHold] ([AccountTokenId], [HoldType]) WHERE [RemovedAt] IS NULL AND [Status] = N''ACTIVE''');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchInboundFile_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchInboundFile] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchInboundFile_CreatedBy_Status_FileType_Active] ON [dbo].[AchInboundFile] ([CreatedBy], [Status], [FileType], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchInboundFile_CreatedBy_ContentSha256_Active] ON [dbo].[AchInboundFile] ([CreatedBy], [ContentSha256]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchNotificationOfChange_AccountTokenId_Status_Active] ON [dbo].[AchNotificationOfChange] ([AccountTokenId], [Status]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchNotificationOfChange_AchInboundFileId_Active] ON [dbo].[AchNotificationOfChange] ([AchInboundFileId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchNotificationOfChange_AchPaymentId_Active] ON [dbo].[AchNotificationOfChange] ([AchPaymentId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchNotificationOfChange_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchNotificationOfChange] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchReturn_AccountTokenId] ON [dbo].[AchReturn] ([AccountTokenId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchReturn_AchBatchId] ON [dbo].[AchReturn] ([AchBatchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchReturn_AchGeneratedFileId] ON [dbo].[AchReturn] ([AchGeneratedFileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchReturn_AchInboundFileId_Active] ON [dbo].[AchReturn] ([AchInboundFileId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchReturn_AchPaymentId_Active] ON [dbo].[AchReturn] ([AchPaymentId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchReturn_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchReturn] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchReturn_CreatedBy_Direction_Match_CreatedAt_Active] ON [dbo].[AchReturn] ([CreatedBy], [PaymentDirection], [MatchStatus], [CreatedAt]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchReturn_OriginalTraceNumber_Active] ON [dbo].[AchReturn] ([OriginalTraceNumber]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchSettlement_AchBatchId_Active] ON [dbo].[AchSettlement] ([AchBatchId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    CREATE INDEX [IX_AchSettlement_AchGeneratedFileId] ON [dbo].[AchSettlement] ([AchGeneratedFileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchSettlement_AchInboundFileId_Active] ON [dbo].[AchSettlement] ([AchInboundFileId]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AchSettlement_CreatedBy_CreatedAt_Id_Active] ON [dbo].[AchSettlement] ([CreatedBy], [CreatedAt], [Id]) WHERE [RemovedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_AchSettlement_AchPaymentId_Matched_Active] ON [dbo].[AchSettlement] ([AchPaymentId]) WHERE [RemovedAt] IS NULL AND [MatchStatus] = N''MATCHED'' AND [AchPaymentId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228225134_AddInboundReturnsNocsSettlementsAndHolds', N'10.0.16');
END;

COMMIT;
GO

