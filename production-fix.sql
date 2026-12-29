BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229090147_AllowDistinctExternalIdsWithSameFingerprint'
)
BEGIN
    DROP INDEX [IX_DiscoveredJobs_UserId_JobFingerprint] ON [DiscoveredJobs];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229090147_AllowDistinctExternalIdsWithSameFingerprint'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_DiscoveredJobs_UserId_JobFingerprint] ON [DiscoveredJobs] ([UserId], [JobFingerprint]) WHERE [JobFingerprint] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229090147_AllowDistinctExternalIdsWithSameFingerprint'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261229090147_AllowDistinctExternalIdsWithSameFingerprint', N'10.0.0');
END;

COMMIT;
GO

