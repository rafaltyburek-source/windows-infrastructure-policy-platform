/*
  Adds the canonical WinLogBeat service attributes. Existing legacy
  Test-WinLogBeat result names are canonicalized; active policies receive the
  default pilot baselines of Status="Running" and
  StartupType="Automatic (Delayed Start)" unless they already define them.
*/

UPDATE central_policy.ObservationResults
SET CheckName = N'WinLogBeat'
WHERE CheckName = N'Test-WinLogBeat';

UPDATE central_policy.PolicyAttributes
SET IsActive = 0
WHERE AttributeName = N'WinLogBeat'
  AND IsActive = 1;

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'WinLogBeat.Status',
       N'"' + STRING_ESCAPE(JSON_VALUE(result.Details, '$.Status'), 'json') + N'"',
       N'string'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName = N'WinLogBeat'
  AND JSON_VALUE(result.Details, '$.Status') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'WinLogBeat.Status'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'WinLogBeat.StartupType',
       N'"' + STRING_ESCAPE(JSON_VALUE(result.Details, '$.StartupType'), 'json') + N'"',
       N'string'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName = N'WinLogBeat'
  AND JSON_VALUE(result.Details, '$.StartupType') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'WinLogBeat.StartupType'
  );

;WITH Baseline(AttributeName, ExpectedValueJson) AS
(
    SELECT N'WinLogBeat.Status', N'"Running"' UNION ALL
    SELECT N'WinLogBeat.StartupType', N'"Automatic (Delayed Start)"'
)
INSERT INTO central_policy.PolicyAttributes
    (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
SELECT NEWID(), policy.Id, baseline.AttributeName, baseline.ExpectedValueJson, N'string', 1
FROM central_policy.AttributePolicies AS policy
CROSS JOIN Baseline AS baseline
WHERE policy.IsActive = 1
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.PolicyAttributes AS existing
      WHERE existing.PolicyId = policy.Id
        AND existing.AttributeName = baseline.AttributeName
  );
