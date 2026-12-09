SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @policyId UNIQUEIDENTIFIER;

SELECT @policyId = Id
FROM central_policy.AttributePolicies
WHERE Name = N'Pilot-WinLogBeat-baseline';

IF @policyId IS NULL
BEGIN
    THROW 51001,
        'Pilot-WinLogBeat-baseline is required before adding Zabbix attributes.',
        1;
END;

MERGE central_policy.PolicyAttributes AS target
USING
(
    SELECT N'ZabbixAgent.Status' AS AttributeName,
           N'"Running"' AS ExpectedValueJson,
           N'string' AS ValueType
    UNION ALL
    SELECT N'ZabbixAgent.StartupType',
           N'"Automatic (Delayed Start)"',
           N'string'
    UNION ALL
    SELECT N'ZabbixAgent2.Status',
           N'"Running"',
           N'string'
    UNION ALL
    SELECT N'ZabbixAgent2.StartupType',
           N'"Automatic (Delayed Start)"',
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

COMMIT TRANSACTION;
