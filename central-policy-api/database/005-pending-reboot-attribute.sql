/*
  Adds the deterministic Windows Update reboot attribute to the demonstration
  policy without changing existing assignments or observed data.
*/

DECLARE @policyId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = N'demo-endpoint-08-demonstration-baseline';

IF @policyId IS NOT NULL
   AND NOT EXISTS
   (
       SELECT 1
       FROM central_policy.PolicyAttributes
       WHERE PolicyId = @policyId
         AND AttributeName = N'PendingReboot'
   )
BEGIN
    INSERT INTO central_policy.PolicyAttributes
        (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
    VALUES
        (NEWID(), @policyId, N'PendingReboot', N'false', N'boolean', 1);
END;
