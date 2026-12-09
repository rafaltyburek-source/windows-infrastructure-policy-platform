SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.PurgeObservationHistory', N'P') IS NOT NULL
BEGIN
    DROP PROCEDURE central_policy.PurgeObservationHistory;
END;

IF OBJECT_ID(N'central_policy.RetentionRuns', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.RetentionRuns (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_RetentionRuns PRIMARY KEY,
        StartedAtUtc DATETIME2(7) NOT NULL,
        CompletedAtUtc DATETIME2(7) NULL,
        CutoffUtc DATETIME2(7) NOT NULL,
        RetentionDays INT NOT NULL,
        BatchSize INT NOT NULL,
        DeletedObservations BIGINT NOT NULL,
        DeletedResults BIGINT NOT NULL,
        DeletedAttributes BIGINT NOT NULL,
        Status NVARCHAR(20) NOT NULL,
        ErrorMessage NVARCHAR(2000) NULL,
        CONSTRAINT CK_RetentionRuns_Status
            CHECK (Status IN (N'Running', N'Succeeded', N'Failed'))
    );
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_Observations_ReceivedAtUtc_Id'
      AND object_id = OBJECT_ID(N'central_policy.Observations')
)
BEGIN
    CREATE INDEX IX_Observations_ReceivedAtUtc_Id
        ON central_policy.Observations (ReceivedAtUtc, Id)
        INCLUDE (EndpointId);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_RetentionRuns_StartedAtUtc'
      AND object_id = OBJECT_ID(N'central_policy.RetentionRuns')
)
BEGIN
    CREATE INDEX IX_RetentionRuns_StartedAtUtc
        ON central_policy.RetentionRuns (StartedAtUtc DESC);
END;

COMMIT TRANSACTION;
