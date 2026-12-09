/*
  Canonicalizes observation check names and adds MachineUpTime as an
  observation-only attribute. Existing baseline policies are not expanded.
*/

UPDATE central_policy.ObservationResults
SET CheckName = CASE CheckName
    WHEN N'Test-FirewallRules' THEN N'FirewallRules'
    WHEN N'Test-ZabbixVersion' THEN N'ZabbixVersion'
    WHEN N'Test-QualysVersion' THEN N'QualysVersion'
    WHEN N'Test-IPConfiguration' THEN N'IPConfiguration'
    WHEN N'Test-PendingReboot' THEN N'PendingReboot'
    ELSE CheckName
END
WHERE CheckName IN
(
    N'Test-FirewallRules',
    N'Test-ZabbixVersion',
    N'Test-QualysVersion',
    N'Test-IPConfiguration',
    N'Test-PendingReboot'
);

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'MachineUpTime',
       N'"' + STRING_ESCAPE(JSON_VALUE(result.Details, '$.MachineUpTime'), 'json') + N'"',
       N'string'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName = N'MachineUpTime'
  AND JSON_VALUE(result.Details, '$.MachineUpTime') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'MachineUpTime'
  );

UPDATE central_policy.PolicyAttributes
SET IsActive = 0
WHERE AttributeName IN (N'PendingReboot', N'MachineUpTime')
  AND IsActive = 1;
