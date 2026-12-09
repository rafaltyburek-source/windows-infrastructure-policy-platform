-- DBA break-glass procedure: copy outside the repository and verify the
-- approved domain user and SID before replacing these placeholders.
DECLARE @AdministratorSid NVARCHAR(184) = N'<ADMIN-SID>';
DECLARE @AdministratorName NVARCHAR(255) = N'<DOMAIN\ADMIN>';
DECLARE @ConfirmRecovery NVARCHAR(20) = N'<TYPE RECOVER>';

IF @AdministratorSid NOT LIKE N'S-1-%'
   OR @AdministratorName LIKE N'<%'
   OR CHARINDEX(N'\', @AdministratorName) < 2
   OR @ConfirmRecovery <> N'RECOVER'
    THROW 51010, 'Replace and verify the administrator SID and domain user.', 1;

SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;

DECLARE @Now DATETIME2(7) = SYSUTCDATETIME();
DECLARE @Actor NVARCHAR(255) = SUSER_SNAME();
DECLARE @AssignmentId UNIQUEIDENTIFIER;
DECLARE @PreviousRole NVARCHAR(10);
DECLARE @ExistingAssignmentCount INT;

SELECT @ExistingAssignmentCount = COUNT(*)
FROM central_policy.DashboardAccessAssignments WITH (TABLOCKX, HOLDLOCK);

SELECT @AssignmentId = Id, @PreviousRole = Role
FROM central_policy.DashboardAccessAssignments
WHERE Sid = @AdministratorSid;

IF @AssignmentId IS NULL
BEGIN
    SET @AssignmentId = NEWID();
    INSERT INTO central_policy.DashboardAccessAssignments
        (Id, Sid, UserName, Role, CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy)
    VALUES (@AssignmentId, @AdministratorSid, @AdministratorName, N'Admin',
            @Now, @Actor, @Now, @Actor);
END
ELSE
BEGIN
    UPDATE central_policy.DashboardAccessAssignments
    SET UserName = @AdministratorName, Role = N'Admin', UpdatedAtUtc = @Now, UpdatedBy = @Actor
    WHERE Id = @AssignmentId;
END;

INSERT INTO central_policy.DashboardAccessAuditEvents
    (Id, AssignmentId, TargetSid, TargetUserName, EventType,
     PreviousRole, NewRole, ActorSid, ActorName, OccurredAtUtc)
VALUES (NEWID(), @AssignmentId, @AdministratorSid, @AdministratorName, N'Recovery',
        @PreviousRole, N'Admin', NULL, @Actor, @Now);

COMMIT TRANSACTION;
