/*
  PendingReboot is informational and must not participate in baseline drift.
*/

UPDATE central_policy.PolicyAttributes
SET IsActive = 0
WHERE AttributeName = N'PendingReboot';
