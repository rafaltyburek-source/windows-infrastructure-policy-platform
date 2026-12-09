/*
  Migrates WinLogBeat startup baseline/observation attributes from the removed
  canonical StartType field to the human Windows StartupType display value.
*/

SET XACT_ABORT ON;
BEGIN TRANSACTION;

UPDATE central_policy.ObservationAttributes
SET ValueJson = CASE ValueJson
    WHEN N'"AutomaticDelayedStart"' THEN N'"Automatic (Delayed Start)"'
    WHEN N'"Delayed Start"' THEN N'"Automatic (Delayed Start)"'
    ELSE ValueJson
END
WHERE AttributeName = N'WinLogBeat.StartupType';

DELETE source
FROM central_policy.ObservationAttributes AS source
WHERE source.AttributeName = N'WinLogBeat.StartType'
  AND EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS target
      WHERE target.ObservationId = source.ObservationId
        AND target.AttributeName = N'WinLogBeat.StartupType'
  );

UPDATE central_policy.ObservationAttributes
SET AttributeName = N'WinLogBeat.StartupType',
    ValueJson = CASE ValueJson
        WHEN N'"AutomaticDelayedStart"' THEN N'"Automatic (Delayed Start)"'
        WHEN N'"Delayed Start"' THEN N'"Automatic (Delayed Start)"'
        ELSE ValueJson
    END
WHERE AttributeName = N'WinLogBeat.StartType';

UPDATE central_policy.PolicyAttributes
SET ExpectedValueJson = CASE ExpectedValueJson
    WHEN N'"AutomaticDelayedStart"' THEN N'"Automatic (Delayed Start)"'
    WHEN N'"Delayed Start"' THEN N'"Automatic (Delayed Start)"'
    ELSE ExpectedValueJson
END
WHERE AttributeName = N'WinLogBeat.StartupType';

DELETE source
FROM central_policy.PolicyAttributes AS source
WHERE source.AttributeName = N'WinLogBeat.StartType'
  AND EXISTS
  (
      SELECT 1
      FROM central_policy.PolicyAttributes AS target
      WHERE target.PolicyId = source.PolicyId
        AND target.AttributeName = N'WinLogBeat.StartupType'
  );

UPDATE source
SET AttributeName = N'WinLogBeat.StartupType',
    ExpectedValueJson = CASE ExpectedValueJson
        WHEN N'"AutomaticDelayedStart"' THEN N'"Automatic (Delayed Start)"'
        WHEN N'"Delayed Start"' THEN N'"Automatic (Delayed Start)"'
        ELSE ExpectedValueJson
    END
FROM central_policy.PolicyAttributes AS source
WHERE source.AttributeName = N'WinLogBeat.StartType'
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.PolicyAttributes AS target
      WHERE target.PolicyId = source.PolicyId
        AND target.AttributeName = N'WinLogBeat.StartupType'
  );

COMMIT TRANSACTION;
