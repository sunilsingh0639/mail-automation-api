IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [EmailBatches] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [BatchId] nvarchar(450) NOT NULL,
        [TotalRecipients] int NOT NULL,
        [SentCount] int NOT NULL,
        [FailedCount] int NOT NULL,
        [PendingCount] int NOT NULL,
        [Status] nvarchar(max) NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [CompletedDate] datetime2 NULL,
        CONSTRAINT [PK_EmailBatches] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [EmailBatchRecipients] (
        [Id] int NOT NULL IDENTITY,
        [EmailBatchId] int NOT NULL,
        [RecipientEmail] nvarchar(max) NOT NULL,
        [Status] nvarchar(max) NOT NULL,
        [ErrorMessage] nvarchar(max) NULL,
        CONSTRAINT [PK_EmailBatchRecipients] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [Email] nvarchar(450) NOT NULL,
        [DisplayName] nvarchar(max) NOT NULL,
        [PictureUrl] nvarchar(max) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [UserSettings] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [SenderDisplayName] nvarchar(max) NOT NULL,
        [DefaultMailTemplateId] int NULL,
        [DefaultResumeId] int NULL,
        [EmailSignature] nvarchar(max) NOT NULL,
        [DuplicateEmailProtection] bit NOT NULL,
        [EmailConfirmationPreferences] bit NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_UserSettings] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [EmailHistory] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [BatchId] nvarchar(max) NOT NULL,
        [SenderEmail] nvarchar(max) NOT NULL,
        [RecipientEmail] nvarchar(450) NOT NULL,
        [Subject] nvarchar(max) NOT NULL,
        [Body] nvarchar(max) NULL,
        [MailTemplateId] int NULL,
        [ResumeId] int NULL,
        [ResumeFileName] nvarchar(max) NULL,
        [ResumeVersion] int NOT NULL,
        [GmailMessageId] nvarchar(max) NULL,
        [SubmissionStatus] nvarchar(max) NOT NULL,
        [ErrorMessage] nvarchar(max) NULL,
        [SentDate] datetime2 NULL,
        [CreatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_EmailHistory] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EmailHistory_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [GoogleAccounts] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Email] nvarchar(max) NOT NULL,
        [AccessTokenEncrypted] nvarchar(max) NULL,
        [RefreshTokenEncrypted] nvarchar(max) NULL,
        [AccessTokenExpiresAt] datetime2 NULL,
        [Scope] nvarchar(max) NULL,
        [IsConnected] bit NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_GoogleAccounts] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_GoogleAccounts_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [MailTemplates] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [TemplateName] nvarchar(450) NOT NULL,
        [EmailSubject] nvarchar(max) NOT NULL,
        [EmailBodyHtml] nvarchar(max) NOT NULL,
        [EmailBodyPlainText] nvarchar(max) NOT NULL,
        [IsDefault] bit NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_MailTemplates] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_MailTemplates_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE TABLE [Resumes] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [ResumeName] nvarchar(max) NOT NULL,
        [OriginalFileName] nvarchar(max) NOT NULL,
        [StoredFileName] nvarchar(max) NOT NULL,
        [FilePath] nvarchar(max) NOT NULL,
        [FileSize] bigint NOT NULL,
        [ContentType] nvarchar(max) NOT NULL,
        [IsDefault] bit NOT NULL,
        [IsActive] bit NOT NULL,
        [Version] int NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        [UploadedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_Resumes] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Resumes_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EmailBatches_BatchId] ON [EmailBatches] ([BatchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_EmailHistory_RecipientEmail] ON [EmailHistory] ([RecipientEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_EmailHistory_UserId_CreatedDate] ON [EmailHistory] ([UserId], [CreatedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_GoogleAccounts_UserId] ON [GoogleAccounts] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MailTemplates_UserId_TemplateName] ON [MailTemplates] ([UserId], [TemplateName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Resumes_UserId_IsActive] ON [Resumes] ([UserId], [IsActive]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_Email] ON [Users] ([Email]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261222173440_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261222173440_InitialCreate', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223044557_AddEmailSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [EmailBatches] ADD [IdempotencyKey] nvarchar(128) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223044557_AddEmailSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [EmailBatches] ADD [RequestHash] nvarchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223044557_AddEmailSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [EmailBatches] ADD [UnknownCount] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223044557_AddEmailSubmissionIdempotency'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_EmailBatches_UserId_IdempotencyKey] ON [EmailBatches] ([UserId], [IdempotencyKey]) WHERE [IdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223044557_AddEmailSubmissionIdempotency'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223044557_AddEmailSubmissionIdempotency', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223045431_AddGoogleIdentity'
)
BEGIN
    ALTER TABLE [Users] ADD [GoogleSubject] nvarchar(450) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223045431_AddGoogleIdentity'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Users_GoogleSubject] ON [Users] ([GoogleSubject]) WHERE [GoogleSubject] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223045431_AddGoogleIdentity'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223045431_AddGoogleIdentity', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224053206_RemoveGoogleOAuthAndRenameMessageId'
)
BEGIN
    DROP TABLE [GoogleAccounts];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224053206_RemoveGoogleOAuthAndRenameMessageId'
)
BEGIN
    DROP INDEX [IX_Users_GoogleSubject] ON [Users];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224053206_RemoveGoogleOAuthAndRenameMessageId'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Users]') AND [c].[name] = N'GoogleSubject');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [Users] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [Users] DROP COLUMN [GoogleSubject];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224053206_RemoveGoogleOAuthAndRenameMessageId'
)
BEGIN
    EXEC sp_rename N'[EmailHistory].[GmailMessageId]', N'MessageId', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224053206_RemoveGoogleOAuthAndRenameMessageId'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224053206_RemoveGoogleOAuthAndRenameMessageId', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224173406_AddUserSmtpConfiguration'
)
BEGIN
    CREATE TABLE [UserSmtpConfigurations] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [SenderEmail] nvarchar(max) NOT NULL,
        [SenderDisplayName] nvarchar(max) NOT NULL,
        [AppPasswordEncrypted] nvarchar(max) NOT NULL,
        [Host] nvarchar(max) NOT NULL,
        [Port] int NOT NULL,
        [SecurityType] nvarchar(max) NOT NULL,
        [IsConfigured] bit NOT NULL,
        [RequiresReauthentication] bit NOT NULL,
        [IsEnabled] bit NOT NULL,
        [LastTestedAt] datetime2 NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_UserSmtpConfigurations] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224173406_AddUserSmtpConfiguration'
)
BEGIN
    CREATE UNIQUE INDEX [IX_UserSmtpConfigurations_UserId] ON [UserSmtpConfigurations] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224173406_AddUserSmtpConfiguration'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224173406_AddUserSmtpConfiguration', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    EXEC sp_rename N'[Users].[DisplayName]', N'Role', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [CreatedBy] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [FullName] nvarchar(max) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [IsActive] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [IsDeleted] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [LastLoginAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [MobileNumber] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [MustChangePassword] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    ALTER TABLE [Users] ADD [PasswordHash] nvarchar(max) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    CREATE TABLE [ActivityLogs] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Action] nvarchar(max) NOT NULL,
        [Details] nvarchar(max) NULL,
        [IpAddress] nvarchar(max) NULL,
        [CreatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_ActivityLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ActivityLogs_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    CREATE INDEX [IX_ActivityLogs_UserId_CreatedDate] ON [ActivityLogs] ([UserId], [CreatedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224175940_AddSuperAdminAndActivityLogs'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224175940_AddSuperAdminAndActivityLogs', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [AutomationLogs] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Event] nvarchar(max) NOT NULL,
        [Level] nvarchar(max) NOT NULL,
        [Message] nvarchar(max) NOT NULL,
        [Details] nvarchar(max) NULL,
        [JobTitle] nvarchar(max) NULL,
        [CompanyName] nvarchar(max) NULL,
        [HangfireJobId] nvarchar(max) NULL,
        [CreatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_AutomationLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [AutomationSettings] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [IsEnabled] bit NOT NULL,
        [SetupCompleted] bit NOT NULL,
        [ScheduleCron] nvarchar(max) NOT NULL,
        [MaxDailyApplications] int NOT NULL,
        [RequireApprovalBeforeSend] bit NOT NULL,
        [NotificationEmail] nvarchar(max) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_AutomationSettings] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [DiscoveredJobs] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [HiringPostId] int NULL,
        [Title] nvarchar(max) NOT NULL,
        [CompanyName] nvarchar(max) NOT NULL,
        [Location] nvarchar(max) NULL,
        [JobType] nvarchar(max) NULL,
        [Description] nvarchar(max) NULL,
        [ContactEmail] nvarchar(max) NULL,
        [SourceUrl] nvarchar(max) NULL,
        [MatchScore] int NOT NULL,
        [MatchReasons] nvarchar(max) NOT NULL,
        [Status] nvarchar(450) NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_DiscoveredJobs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [HiringPosts] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Title] nvarchar(max) NOT NULL,
        [CompanyName] nvarchar(max) NOT NULL,
        [Location] nvarchar(max) NULL,
        [JobType] nvarchar(max) NULL,
        [Description] nvarchar(max) NULL,
        [ContactEmail] nvarchar(max) NULL,
        [SourceUrl] nvarchar(max) NULL,
        [Source] nvarchar(max) NOT NULL,
        [Status] nvarchar(max) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_HiringPosts] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [JobApplications] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [DiscoveredJobId] int NOT NULL,
        [RecipientEmail] nvarchar(max) NOT NULL,
        [CompanyName] nvarchar(max) NOT NULL,
        [JobTitle] nvarchar(max) NOT NULL,
        [Subject] nvarchar(max) NOT NULL,
        [TemplateId] int NULL,
        [ResumeId] int NULL,
        [Status] nvarchar(max) NOT NULL,
        [MessageId] nvarchar(max) NULL,
        [ErrorMessage] nvarchar(max) NULL,
        [TriggerType] nvarchar(max) NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [SentDate] datetime2 NULL,
        CONSTRAINT [PK_JobApplications] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE TABLE [JobPreferences] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [JobTitles] nvarchar(max) NOT NULL,
        [Locations] nvarchar(max) NOT NULL,
        [Keywords] nvarchar(max) NOT NULL,
        [ExcludeKeywords] nvarchar(max) NOT NULL,
        [JobTypes] nvarchar(max) NOT NULL,
        [MinExperienceYears] int NOT NULL,
        [MaxExperienceYears] int NOT NULL,
        [AutoApplyEnabled] bit NOT NULL,
        [DailyApplicationLimit] int NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [UpdatedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_JobPreferences] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE INDEX [IX_AutomationLogs_UserId_CreatedDate] ON [AutomationLogs] ([UserId], [CreatedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AutomationSettings_UserId] ON [AutomationSettings] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE INDEX [IX_DiscoveredJobs_UserId_HiringPostId] ON [DiscoveredJobs] ([UserId], [HiringPostId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE INDEX [IX_DiscoveredJobs_UserId_Status] ON [DiscoveredJobs] ([UserId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE INDEX [IX_HiringPosts_UserId_CreatedDate] ON [HiringPosts] ([UserId], [CreatedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE INDEX [IX_JobApplications_UserId_CreatedDate] ON [JobApplications] ([UserId], [CreatedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    CREATE UNIQUE INDEX [IX_JobPreferences_UserId] ON [JobPreferences] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225071200_AddJobAutomationModule'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261225071200_AddJobAutomationModule', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225075931_AddJobFingerprintAndApplicationDedup'
)
BEGIN
    ALTER TABLE [JobApplications] ADD [IsDuplicate] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225075931_AddJobFingerprintAndApplicationDedup'
)
BEGIN
    ALTER TABLE [DiscoveredJobs] ADD [JobFingerprint] nvarchar(450) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225075931_AddJobFingerprintAndApplicationDedup'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_JobApplications_UserId_DiscoveredJobId] ON [JobApplications] ([UserId], [DiscoveredJobId]) WHERE [Status] != ''Cancelled''');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225075931_AddJobFingerprintAndApplicationDedup'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_DiscoveredJobs_UserId_JobFingerprint] ON [DiscoveredJobs] ([UserId], [JobFingerprint]) WHERE [JobFingerprint] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225075931_AddJobFingerprintAndApplicationDedup'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261225075931_AddJobFingerprintAndApplicationDedup', N'10.0.0');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225080208_EnforceUniqueJobFingerprints'
)
BEGIN
    DROP INDEX [IX_DiscoveredJobs_UserId_JobFingerprint] ON [DiscoveredJobs];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225080208_EnforceUniqueJobFingerprints'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_DiscoveredJobs_UserId_JobFingerprint] ON [DiscoveredJobs] ([UserId], [JobFingerprint]) WHERE [JobFingerprint] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261225080208_EnforceUniqueJobFingerprints'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261225080208_EnforceUniqueJobFingerprints', N'10.0.0');
END;

COMMIT;
GO

