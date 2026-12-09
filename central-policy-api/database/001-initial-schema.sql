SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF SCHEMA_ID(N'central_policy') IS NULL
BEGIN
    EXEC(N'CREATE SCHEMA central_policy AUTHORIZATION dbo;');
END;

CREATE TABLE central_policy.Endpoints (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Endpoints PRIMARY KEY,
    ComputerName NVARCHAR(255) NOT NULL,
    OperatingSystem NVARCHAR(255) NULL,
    AgentVersion NVARCHAR(50) NULL,
    LastSeenUtc DATETIME2(7) NOT NULL,
    CONSTRAINT UQ_Endpoints_ComputerName UNIQUE (ComputerName)
);

CREATE TABLE central_policy.Observations (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Observations PRIMARY KEY,
    EndpointId UNIQUEIDENTIFIER NOT NULL,
    SchemaVersion NVARCHAR(20) NOT NULL,
    CollectedAtUtc DATETIME2(7) NOT NULL,
    ReceivedAtUtc DATETIME2(7) NOT NULL,
    Payload NVARCHAR(MAX) NOT NULL,
    CONSTRAINT FK_Observations_Endpoints
        FOREIGN KEY (EndpointId) REFERENCES central_policy.Endpoints(Id)
);

CREATE INDEX IX_Observations_EndpointId_CollectedAtUtc
    ON central_policy.Observations (EndpointId, CollectedAtUtc DESC);

CREATE TABLE central_policy.ObservationResults (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ObservationResults PRIMARY KEY,
    ObservationId UNIQUEIDENTIFIER NOT NULL,
    CheckName NVARCHAR(100) NOT NULL,
    Status NVARCHAR(20) NOT NULL,
    Details NVARCHAR(MAX) NOT NULL,
    CheckedAtUtc DATETIME2(7) NOT NULL,
    CONSTRAINT FK_ObservationResults_Observations
        FOREIGN KEY (ObservationId) REFERENCES central_policy.Observations(Id)
);

CREATE INDEX IX_ObservationResults_ObservationId
    ON central_policy.ObservationResults (ObservationId);

COMMIT TRANSACTION;
