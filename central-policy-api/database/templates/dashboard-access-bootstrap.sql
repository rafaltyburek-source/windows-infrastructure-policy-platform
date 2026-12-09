-- Copy this template outside the repository. Replace the placeholders only
-- after verifying each user SID and approving every role in the mapping.
DECLARE @Assignments TABLE (
    Sid NVARCHAR(184) NOT NULL PRIMARY KEY,
    UserName NVARCHAR(255) NOT NULL,
    Role NVARCHAR(10) NOT NULL
);

INSERT INTO @Assignments (Sid, UserName, Role)
VALUES
    (N'<ADMIN-SID>', N'<DOMAIN\ADMIN>', N'Admin'),
    (N'<USER-SID>', N'<DOMAIN\USER>', N'User');

IF NOT EXISTS (SELECT 1 FROM @Assignments WHERE Role = N'Admin')
    THROW 51000, 'At least one administrator is required.', 1;
IF EXISTS (
    SELECT 1 FROM @Assignments
    WHERE Sid NOT LIKE N'S-1-%'
       OR UserName LIKE N'<%'
       OR CHARINDEX(N'\', UserName) < 2
       OR Role NOT IN (N'Admin', N'User')
)
    THROW 51001, 'Replace and verify all SID, user, and role placeholders.', 1;

SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM central_policy.DashboardAccessAssignments WITH (TABLOCKX, HOLDLOCK))
    THROW 51002, 'Assignments already exist; bootstrap cannot overwrite them.', 1;

DECLARE @Now DATETIME2(7) = SYSUTCDATETIME();
DECLARE @Actor NVARCHAR(255) = SUSER_SNAME();

INSERT INTO central_policy.DashboardAccessAssignments
    (Id, Sid, UserName, Role, CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy)
SELECT NEWID(), Sid, UserName, Role, @Now, @Actor, @Now, @Actor
FROM @Assignments;

INSERT INTO central_policy.DashboardAccessAuditEvents
    (Id, AssignmentId, TargetSid, TargetUserName, EventType,
     PreviousRole, NewRole, ActorSid, ActorName, OccurredAtUtc)
SELECT NEWID(), assignment.Id, assignment.Sid, assignment.UserName, N'Bootstrap',
       NULL, assignment.Role, NULL, @Actor, @Now
FROM central_policy.DashboardAccessAssignments AS assignment
JOIN @Assignments AS requested ON requested.Sid = assignment.Sid;

COMMIT TRANSACTION;
