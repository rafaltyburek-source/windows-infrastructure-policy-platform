SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'central_policy.RemediationCommands', N'EstimatedExecutionAtUtc') IS NULL
BEGIN
    ALTER TABLE central_policy.RemediationCommands
        ADD EstimatedExecutionAtUtc DATETIME2(7) NULL;

    EXEC sys.sp_executesql N'
        UPDATE central_policy.RemediationCommands
            SET EstimatedExecutionAtUtc = DATEADD(MINUTE, 15, CreatedAtUtc)
            WHERE EstimatedExecutionAtUtc IS NULL;';

    ALTER TABLE central_policy.RemediationCommands
        ALTER COLUMN EstimatedExecutionAtUtc DATETIME2(7) NOT NULL;
END;

COMMIT TRANSACTION;
