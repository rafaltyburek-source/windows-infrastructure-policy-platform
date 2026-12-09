SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @policyId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = N'Pilot-WinLogBeat-baseline';

IF @policyId IS NULL
BEGIN
    SET @policyId = NEWID();
    INSERT INTO central_policy.AttributePolicies
        (Id, Name, Description, EnforcementMode, IsActive, CreatedAtUtc)
    VALUES
        (@policyId,
         N'Pilot-WinLogBeat-baseline',
         N'Pilot baseline for the WinLogBeat Windows service.',
         N'ManualApproval',
         1,
         SYSUTCDATETIME());
END
ELSE
BEGIN
    UPDATE central_policy.AttributePolicies
    SET IsActive = 1
    WHERE Id = @policyId;
END;

IF NOT EXISTS
(
    SELECT 1
    FROM central_policy.PolicyAttributes
    WHERE PolicyId = @policyId
      AND AttributeName = N'WinLogBeat.Status'
)
BEGIN
    INSERT INTO central_policy.PolicyAttributes
        (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
    VALUES
        (NEWID(), @policyId, N'WinLogBeat.Status', N'"Running"', N'string', 1);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM central_policy.PolicyAttributes
    WHERE PolicyId = @policyId
      AND AttributeName = N'WinLogBeat.StartupType'
)
BEGIN
    INSERT INTO central_policy.PolicyAttributes
        (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
    VALUES
        (NEWID(), @policyId, N'WinLogBeat.StartupType',
         N'"Automatic (Delayed Start)"', N'string', 1);
END;

IF EXISTS
(
    SELECT 1
    FROM central_policy.Endpoints AS endpoint
    INNER JOIN central_policy.EndpointPolicyAssignments AS assignment
        ON assignment.EndpointId = endpoint.Id
       AND assignment.IsActive = 1
       AND assignment.PolicyId <> @policyId
    WHERE UPPER(endpoint.ComputerName) IN
    (
        N'BASTIONOSZ',
        N'BASTIONWR',
        N'GRC-APP-TST',
        N'GRC-DB-TST',
        N'ADMIN-TOOLS',
        N'ADMIN-TOOLS2'
    )
)
BEGIN
    THROW 51000,
        'A pilot endpoint already has a different active policy assignment.',
        1;
END;

UPDATE assignment
SET IsActive = 1
FROM central_policy.EndpointPolicyAssignments AS assignment
INNER JOIN central_policy.Endpoints AS endpoint
    ON endpoint.Id = assignment.EndpointId
WHERE assignment.PolicyId = @policyId
  AND UPPER(endpoint.ComputerName) IN
  (
      N'BASTIONOSZ',
      N'BASTIONWR',
      N'GRC-APP-TST',
      N'GRC-DB-TST',
      N'ADMIN-TOOLS',
      N'ADMIN-TOOLS2'
  );

INSERT INTO central_policy.EndpointPolicyAssignments
    (EndpointId, PolicyId, IsActive, AssignedAtUtc)
SELECT endpoint.Id, @policyId, 1, SYSUTCDATETIME()
FROM central_policy.Endpoints AS endpoint
WHERE UPPER(endpoint.ComputerName) IN
(
    N'BASTIONOSZ',
    N'BASTIONWR',
    N'GRC-APP-TST',
    N'GRC-DB-TST',
    N'ADMIN-TOOLS',
    N'ADMIN-TOOLS2'
)
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.EndpointPolicyAssignments AS existing
      WHERE existing.EndpointId = endpoint.Id
        AND existing.PolicyId = @policyId
  );

COMMIT TRANSACTION;
