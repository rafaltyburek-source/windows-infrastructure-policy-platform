SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF DB_NAME() NOT IN (N'ExampleOrg_CM', N'ExampleOrg_CM_RetentionTest')
BEGIN
    THROW 51000, 'Observation retention migration is restricted to ExampleOrg_CM or its isolated test copy.', 1;
END;

IF OBJECT_ID(N'central_policy.Observations', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.ObservationResults', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.ObservationAttributes', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.FirewallBaselines', N'U') IS NULL
BEGIN
    THROW 51000, 'Observation retention requires the observation, child-data, and firewall baseline tables.', 1;
END;

IF COL_LENGTH(N'central_policy.Observations', N'Id') IS NULL
   OR COL_LENGTH(N'central_policy.Observations', N'EndpointId') IS NULL
   OR COL_LENGTH(N'central_policy.Observations', N'ReceivedAtUtc') IS NULL
   OR COL_LENGTH(N'central_policy.ObservationResults', N'ObservationId') IS NULL
   OR COL_LENGTH(N'central_policy.ObservationAttributes', N'ObservationId') IS NULL
   OR COL_LENGTH(N'central_policy.FirewallBaselines', N'SourceObservationId') IS NULL
BEGIN
    THROW 51001, 'Observation retention found an unexpected table schema.', 1;
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.foreign_keys AS fk
    INNER JOIN sys.foreign_key_columns AS fkc
        ON fkc.constraint_object_id = fk.object_id
    WHERE fk.parent_object_id = OBJECT_ID(N'central_policy.ObservationResults')
      AND fk.referenced_object_id = OBJECT_ID(N'central_policy.Observations')
      AND COL_NAME(fkc.parent_object_id, fkc.parent_column_id) = N'ObservationId'
      AND COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) = N'Id'
      AND fk.delete_referential_action = 0
)
   OR NOT EXISTS
(
    SELECT 1
    FROM sys.foreign_keys AS fk
    INNER JOIN sys.foreign_key_columns AS fkc
        ON fkc.constraint_object_id = fk.object_id
    WHERE fk.parent_object_id = OBJECT_ID(N'central_policy.ObservationAttributes')
      AND fk.referenced_object_id = OBJECT_ID(N'central_policy.Observations')
      AND COL_NAME(fkc.parent_object_id, fkc.parent_column_id) = N'ObservationId'
      AND COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) = N'Id'
      AND fk.delete_referential_action = 0
)
   OR NOT EXISTS
(
    SELECT 1
    FROM sys.foreign_keys AS fk
    INNER JOIN sys.foreign_key_columns AS fkc
        ON fkc.constraint_object_id = fk.object_id
    WHERE fk.parent_object_id = OBJECT_ID(N'central_policy.FirewallBaselines')
      AND fk.referenced_object_id = OBJECT_ID(N'central_policy.Observations')
      AND COL_NAME(fkc.parent_object_id, fkc.parent_column_id) = N'SourceObservationId'
      AND COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) = N'Id'
      AND fk.delete_referential_action = 0
)
BEGIN
    THROW 51002, 'Observation retention requires non-cascading foreign keys for results, attributes, and firewall baselines.', 1;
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

IF COL_LENGTH(N'central_policy.RetentionRuns', N'Id') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'StartedAtUtc') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'CompletedAtUtc') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'CutoffUtc') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'RetentionDays') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'BatchSize') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'DeletedObservations') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'DeletedResults') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'DeletedAttributes') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'Status') IS NULL
   OR COL_LENGTH(N'central_policy.RetentionRuns', N'ErrorMessage') IS NULL
BEGIN
    THROW 51003, 'RetentionRuns has an unexpected schema.', 1;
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
    WHERE name = N'IX_Observations_EndpointId_ReceivedAtUtc_Id'
      AND object_id = OBJECT_ID(N'central_policy.Observations')
)
BEGIN
    CREATE INDEX IX_Observations_EndpointId_ReceivedAtUtc_Id
        ON central_policy.Observations (EndpointId, ReceivedAtUtc, Id);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_FirewallBaselines_SourceObservationId'
      AND object_id = OBJECT_ID(N'central_policy.FirewallBaselines')
)
BEGIN
    CREATE INDEX IX_FirewallBaselines_SourceObservationId
        ON central_policy.FirewallBaselines (SourceObservationId);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_ObservationResults_ObservationId'
      AND object_id = OBJECT_ID(N'central_policy.ObservationResults')
)
BEGIN
    CREATE INDEX IX_ObservationResults_ObservationId
        ON central_policy.ObservationResults (ObservationId);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_ObservationAttributes_ObservationId'
      AND object_id = OBJECT_ID(N'central_policy.ObservationAttributes')
)
BEGIN
    CREATE INDEX IX_ObservationAttributes_ObservationId
        ON central_policy.ObservationAttributes (ObservationId);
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
