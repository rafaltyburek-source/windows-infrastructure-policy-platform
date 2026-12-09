SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @policyId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = N'Pilot-WinLogBeat-baseline';

IF @policyId IS NULL
BEGIN
    THROW 51002,
        'Pilot-WinLogBeat-baseline is required before removing Zabbix Agent 2 attributes.',
        1;
END;

DELETE FROM central_policy.PolicyAttributes
WHERE PolicyId = @policyId
  AND AttributeName IN
  (
      N'ZabbixAgent2.Status',
      N'ZabbixAgent2.StartupType'
  );

COMMIT TRANSACTION;
