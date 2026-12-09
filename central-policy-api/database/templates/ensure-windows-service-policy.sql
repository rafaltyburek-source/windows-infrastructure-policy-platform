/*
    Reusable Windows service baseline template.

    Replace the values in the configuration block before execution.
    This script creates or reuses one policy, adds the two service attributes,
    and assigns the policy to the listed endpoints. It never changes the
    Windows service itself.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @policyName NVARCHAR(100) = N'Pilot-MSSQLSERVER-baseline';
DECLARE @policyDescription NVARCHAR(500) =
    N'Baseline for the MSSQLSERVER Windows service.';
DECLARE @attributePrefix NVARCHAR(150) = N'MSSQLSERVER';
DECLARE @expectedStatus NVARCHAR(100) = N'Running';
DECLARE @expectedStartupType NVARCHAR(100) = N'Automatic (Delayed Start)';

DECLARE @endpointNames TABLE
(
    ComputerName NVARCHAR(255) NOT NULL PRIMARY KEY
);

INSERT INTO @endpointNames (ComputerName)
VALUES
    (N'ADMIN-TOOLS');

DECLARE @policyId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = @policyName;

IF @policyId IS NULL
BEGIN
    SET @policyId = NEWID();
    INSERT INTO central_policy.AttributePolicies
        (Id, Name, Description, EnforcementMode, IsActive, CreatedAtUtc)
    VALUES
        (@policyId, @policyName, @policyDescription, N'ManualApproval', 1,
         SYSUTCDATETIME());
END
ELSE
BEGIN
    UPDATE central_policy.AttributePolicies
    SET Description = @policyDescription,
        IsActive = 1
    WHERE Id = @policyId;
END;

MERGE central_policy.PolicyAttributes AS target
USING
(
    SELECT CONCAT(@attributePrefix, N'.Status') AS AttributeName,
           QUOTENAME(@expectedStatus, '"') AS ExpectedValueJson,
           N'string' AS ValueType
    UNION ALL
    SELECT CONCAT(@attributePrefix, N'.StartupType'),
           QUOTENAME(@expectedStartupType, '"'),
           N'string'
) AS source
ON target.PolicyId = @policyId
AND target.AttributeName = source.AttributeName
WHEN MATCHED THEN
    UPDATE SET ExpectedValueJson = source.ExpectedValueJson,
               ValueType = source.ValueType,
               IsActive = 1
WHEN NOT MATCHED THEN
    INSERT
        (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
    VALUES
        (NEWID(), @policyId, source.AttributeName, source.ExpectedValueJson,
         source.ValueType, 1);

IF EXISTS
(
    SELECT 1
    FROM central_policy.Endpoints AS endpoint
    INNER JOIN central_policy.EndpointPolicyAssignments AS assignment
        ON assignment.EndpointId = endpoint.Id
       AND assignment.IsActive = 1
       AND assignment.PolicyId <> @policyId
    INNER JOIN @endpointNames AS requested
        ON UPPER(requested.ComputerName) = UPPER(endpoint.ComputerName)
)
BEGIN
    THROW 51000,
        'An endpoint already has a different active policy assignment.',
        1;
END;

UPDATE assignment
SET IsActive = 1
FROM central_policy.EndpointPolicyAssignments AS assignment
INNER JOIN central_policy.Endpoints AS endpoint
    ON endpoint.Id = assignment.EndpointId
INNER JOIN @endpointNames AS requested
    ON UPPER(requested.ComputerName) = UPPER(endpoint.ComputerName)
WHERE assignment.PolicyId = @policyId;

INSERT INTO central_policy.EndpointPolicyAssignments
    (EndpointId, PolicyId, IsActive, AssignedAtUtc)
SELECT endpoint.Id, @policyId, 1, SYSUTCDATETIME()
FROM central_policy.Endpoints AS endpoint
INNER JOIN @endpointNames AS requested
    ON UPPER(requested.ComputerName) = UPPER(endpoint.ComputerName)
WHERE NOT EXISTS
(
    SELECT 1
    FROM central_policy.EndpointPolicyAssignments AS existing
    WHERE existing.EndpointId = endpoint.Id
      AND existing.PolicyId = @policyId
);

COMMIT TRANSACTION;
