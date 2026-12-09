SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.DashboardAccessAssignments', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.DashboardAccessAssignments (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DashboardAccessAssignments PRIMARY KEY,
        Sid NVARCHAR(184) NOT NULL,
        UserName NVARCHAR(255) NOT NULL,
        Role NVARCHAR(10) COLLATE Latin1_General_100_BIN2 NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL,
        CreatedBy NVARCHAR(255) NOT NULL,
        UpdatedAtUtc DATETIME2(7) NOT NULL,
        UpdatedBy NVARCHAR(255) NOT NULL,
        CONSTRAINT UQ_DashboardAccessAssignments_Sid UNIQUE (Sid),
        CONSTRAINT CK_DashboardAccessAssignments_Role CHECK (Role IN (N'Admin', N'User'))
    );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_DashboardAccessAssignments_Role'
      AND object_id = OBJECT_ID(N'central_policy.DashboardAccessAssignments')
)
BEGIN
    CREATE INDEX IX_DashboardAccessAssignments_Role
        ON central_policy.DashboardAccessAssignments (Role);
END;

IF OBJECT_ID(N'central_policy.DashboardAccessAuditEvents', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.DashboardAccessAuditEvents (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DashboardAccessAuditEvents PRIMARY KEY,
        AssignmentId UNIQUEIDENTIFIER NOT NULL,
        TargetSid NVARCHAR(184) NOT NULL,
        TargetUserName NVARCHAR(255) NOT NULL,
        EventType NVARCHAR(20) NOT NULL,
        PreviousRole NVARCHAR(10) COLLATE Latin1_General_100_BIN2 NULL,
        NewRole NVARCHAR(10) COLLATE Latin1_General_100_BIN2 NULL,
        ActorSid NVARCHAR(184) NULL,
        ActorName NVARCHAR(255) NOT NULL,
        OccurredAtUtc DATETIME2(7) NOT NULL,
        CONSTRAINT CK_DashboardAccessAuditEvents_EventType
            CHECK (EventType IN (N'Bootstrap', N'Added', N'RoleChanged', N'Removed', N'Recovery')),
        CONSTRAINT CK_DashboardAccessAuditEvents_PreviousRole
            CHECK (PreviousRole IS NULL OR PreviousRole IN (N'Admin', N'User')),
        CONSTRAINT CK_DashboardAccessAuditEvents_NewRole
            CHECK (NewRole IS NULL OR NewRole IN (N'Admin', N'User'))
    );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_DashboardAccessAuditEvents_OccurredAtUtc'
      AND object_id = OBJECT_ID(N'central_policy.DashboardAccessAuditEvents')
)
BEGIN
    CREATE INDEX IX_DashboardAccessAuditEvents_OccurredAtUtc
        ON central_policy.DashboardAccessAuditEvents (OccurredAtUtc DESC);
END;

COMMIT TRANSACTION;
