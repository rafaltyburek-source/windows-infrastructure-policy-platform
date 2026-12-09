SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.FirewallBaselines', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.FirewallBaselines (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_FirewallBaselines PRIMARY KEY,
        EndpointId UNIQUEIDENTIFIER NOT NULL,
        Revision INT NOT NULL,
        Status NVARCHAR(30) NOT NULL,
        CapturedAtUtc DATETIME2(7) NOT NULL,
        ApprovedAtUtc DATETIME2(7) NULL,
        ApprovedBy NVARCHAR(255) NULL,
        SourceObservationId UNIQUEIDENTIFIER NOT NULL,
        RuleCount INT NOT NULL,
        RulesJson NVARCHAR(MAX) NOT NULL,
        CONSTRAINT FK_FirewallBaselines_Endpoints
            FOREIGN KEY (EndpointId) REFERENCES central_policy.Endpoints(Id),
        CONSTRAINT FK_FirewallBaselines_Observations
            FOREIGN KEY (SourceObservationId) REFERENCES central_policy.Observations(Id),
        CONSTRAINT UQ_FirewallBaselines_Endpoint_Revision
            UNIQUE (EndpointId, Revision)
    );
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_FirewallBaselines_Endpoint_Revision'
      AND object_id = OBJECT_ID(N'central_policy.FirewallBaselines')
)
BEGIN
    CREATE INDEX IX_FirewallBaselines_Endpoint_Revision
        ON central_policy.FirewallBaselines (EndpointId, Revision DESC);
END;

COMMIT TRANSACTION;
