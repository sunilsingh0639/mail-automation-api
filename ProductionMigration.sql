BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    CREATE TABLE [JobSourceConnections] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [Status] nvarchar(max) NOT NULL,
        [AuthenticationMethod] nvarchar(max) NOT NULL,
        [AccountLabel] nvarchar(max) NULL,
        [ErrorMessage] nvarchar(max) NULL,
        [EncryptedConfiguration] nvarchar(max) NULL,
        [IsEnabled] bit NOT NULL,
        [LastSyncDate] datetime2 NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_JobSourceConnections] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    CREATE TABLE [ProviderSyncLogs] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [ProviderKey] nvarchar(max) NOT NULL,
        [Status] nvarchar(max) NOT NULL,
        [JobsDiscovered] int NOT NULL,
        [HiringPostsDiscovered] int NOT NULL,
        [DuplicateRecordsSkipped] int NOT NULL,
        [ErrorMessage] nvarchar(max) NULL,
        [StartedDate] datetime2 NOT NULL,
        [CompletedDate] datetime2 NULL,
        CONSTRAINT [PK_ProviderSyncLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    CREATE INDEX [IX_JobSourceConnections_UserId_IsEnabled] ON [JobSourceConnections] ([UserId], [IsEnabled]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    CREATE UNIQUE INDEX [IX_JobSourceConnections_UserId_ProviderKey] ON [JobSourceConnections] ([UserId], [ProviderKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    CREATE INDEX [IX_ProviderSyncLogs_UserId_StartedDate] ON [ProviderSyncLogs] ([UserId], [StartedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226152436_AddJobProviderDiscovery'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261226152436_AddJobProviderDiscovery', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [JobPreferences] ADD [CountryCode] nvarchar(2) NOT NULL DEFAULT N'in';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [City] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [CompanyLogo] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [Country] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [ExternalJobId] nvarchar(1024) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [IsRemote] bit NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [PublishedDate] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [Publisher] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [SourceProvider] nvarchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    CREATE INDEX [IX_DiscoveredJobs_UserId_SourceProvider] ON [DiscoveredJobs] ([UserId], [SourceProvider]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226164748_AddJSearchJobMetadata'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261226164748_AddJSearchJobMetadata', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227074449_AddSmartJobAutomationPermission'
)
BEGIN
    ALTER TABLE [Users] ADD [SmartJobAutomationEnabled] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261227074449_AddSmartJobAutomationPermission'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261227074449_AddSmartJobAutomationPermission', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228052623_AddSmartJobAutomationEnabled'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228052623_AddSmartJobAutomationEnabled', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261228055034_ProductionSchemaUpdate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261228055034_ProductionSchemaUpdate', N'10.0.0');
END;

COMMIT;
GO

