BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229095727_DecimalExperiencePreferences'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[JobPreferences]') AND [c].[name] = N'MinExperienceYears');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [JobPreferences] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [JobPreferences] ALTER COLUMN [MinExperienceYears] decimal(5,2) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229095727_DecimalExperiencePreferences'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[JobPreferences]') AND [c].[name] = N'MaxExperienceYears');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [JobPreferences] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [JobPreferences] ALTER COLUMN [MaxExperienceYears] decimal(5,2) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261229095727_DecimalExperiencePreferences'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261229095727_DecimalExperiencePreferences', N'10.0.0');
END;

COMMIT;
GO

