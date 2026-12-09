SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.RemediationCommands', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.RemediationCommands (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_RemediationCommands PRIMARY KEY,
        EndpointId UNIQUEIDENTIFIER NOT NULL,
        ServiceName NVARCHAR(255) NOT NULL,
        AttributeName NVARCHAR(200) NOT NULL,
        ExpectedObservedValueJson NVARCHAR(MAX) NOT NULL,
        DesiredValueJson NVARCHAR(MAX) NOT NULL,
        BaselineReference NVARCHAR(300) NOT NULL,
        Status NVARCHAR(20) NOT NULL,
        ApprovedBy NVARCHAR(255) NOT NULL,
        ApprovedAtUtc DATETIME2(7) NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL,
        EstimatedExecutionAtUtc DATETIME2(7) NOT NULL,
        ExpiresAtUtc DATETIME2(7) NOT NULL,
        ClaimedAtUtc DATETIME2(7) NULL,
        CompletedAtUtc DATETIME2(7) NULL,
        ResultMessage NVARCHAR(1000) NULL,
        ResultObservedStatus NVARCHAR(50) NULL,
        ResultObservedStartupType NVARCHAR(100) NULL,
        CONSTRAINT FK_RemediationCommands_Endpoints
            FOREIGN KEY (EndpointId) REFERENCES central_policy.Endpoints(Id),
        CONSTRAINT CK_RemediationCommands_Status
            CHECK (Status IN (N'Pending', N'Claimed', N'Succeeded', N'Failed'))
    );
END;

IF OBJECT_ID(N'central_policy.RemediationCommandAuditEvents', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.RemediationCommandAuditEvents (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_RemediationCommandAuditEvents PRIMARY KEY,
        CommandId UNIQUEIDENTIFIER NOT NULL,
        EventType NVARCHAR(30) NOT NULL,
        Actor NVARCHAR(255) NOT NULL,
        OccurredAtUtc DATETIME2(7) NOT NULL,
        Detail NVARCHAR(1000) NOT NULL,
        CONSTRAINT FK_RemediationCommandAuditEvents_Commands
            FOREIGN KEY (CommandId) REFERENCES central_policy.RemediationCommands(Id)
    );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_RemediationCommands_Endpoint_Status_Created'
      AND object_id = OBJECT_ID(N'central_policy.RemediationCommands')
)
BEGIN
    CREATE INDEX IX_RemediationCommands_Endpoint_Status_Created
        ON central_policy.RemediationCommands (EndpointId, Status, CreatedAtUtc);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_RemediationCommandAuditEvents_Command_Occurred'
      AND object_id = OBJECT_ID(N'central_policy.RemediationCommandAuditEvents')
)
BEGIN
    CREATE INDEX IX_RemediationCommandAuditEvents_Command_Occurred
        ON central_policy.RemediationCommandAuditEvents (CommandId, OccurredAtUtc);
END;

COMMIT TRANSACTION;
