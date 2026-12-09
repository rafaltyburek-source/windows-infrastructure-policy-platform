SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @policyId UNIQUEIDENTIFIER;
DECLARE @endpointId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = N'Pilot-WinLogBeat-baseline'
  AND IsActive = 1;

IF @policyId IS NULL
BEGIN
    THROW 51001, 'Pilot-WinLogBeat-baseline is missing or inactive.', 1;
END;

SELECT @endpointId = Id
FROM central_policy.Endpoints
WHERE UPPER(ComputerName) = N'demo-endpoint-08.example.invalid';

IF @endpointId IS NULL
BEGIN
    THROW 51002, 'demo-endpoint-08.example.invalid endpoint is missing from central_policy.Endpoints.', 1;
END;

UPDATE central_policy.EndpointPolicyAssignments
SET IsActive = 0
WHERE EndpointId = @endpointId
  AND IsActive = 1
  AND PolicyId <> @policyId;

IF EXISTS
(
    SELECT 1
    FROM central_policy.EndpointPolicyAssignments
    WHERE EndpointId = @endpointId
      AND PolicyId = @policyId
)
BEGIN
    UPDATE central_policy.EndpointPolicyAssignments
    SET IsActive = 1,
        AssignedAtUtc = SYSUTCDATETIME()
    WHERE EndpointId = @endpointId
      AND PolicyId = @policyId;
END
ELSE
BEGIN
    INSERT INTO central_policy.EndpointPolicyAssignments
        (EndpointId, PolicyId, IsActive, AssignedAtUtc)
    VALUES
        (@endpointId, @policyId, 1, SYSUTCDATETIME());
END;

COMMIT TRANSACTION;
