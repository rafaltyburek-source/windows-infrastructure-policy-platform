SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @windowMilliseconds INT = 300000;
DECLARE @constraintName SYSNAME;

SELECT @constraintName = name
FROM sys.check_constraints
WHERE parent_object_id = OBJECT_ID(N'central_policy.ReportScheduleSlots')
  AND name = N'CK_ReportScheduleSlots_SlotRange';

IF @constraintName IS NOT NULL
BEGIN
    ALTER TABLE central_policy.ReportScheduleSlots
        DROP CONSTRAINT CK_ReportScheduleSlots_SlotRange;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.key_constraints
    WHERE parent_object_id = OBJECT_ID(N'central_policy.ReportScheduleSlots')
      AND name = N'UQ_ReportScheduleSlots_SlotMilliseconds'
)
BEGIN
    ALTER TABLE central_policy.ReportScheduleSlots
        DROP CONSTRAINT UQ_ReportScheduleSlots_SlotMilliseconds;
END;

DECLARE @assignments TABLE
(
    FullyQualifiedDomainName NVARCHAR(255) NOT NULL PRIMARY KEY,
    SlotMilliseconds INT NOT NULL UNIQUE
);

DECLARE endpoint_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT FullyQualifiedDomainName
    FROM central_policy.ReportScheduleSlots
    ORDER BY FullyQualifiedDomainName;

DECLARE @fqdn NVARCHAR(255);
DECLARE @candidate INT;

OPEN endpoint_cursor;
FETCH NEXT FROM endpoint_cursor INTO @fqdn;

WHILE @@FETCH_STATUS = 0
BEGIN
    SELECT @candidate = SlotMilliseconds % @windowMilliseconds
    FROM central_policy.ReportScheduleSlots
    WHERE FullyQualifiedDomainName = @fqdn;

    WHILE EXISTS
    (
        SELECT 1
        FROM @assignments
        WHERE SlotMilliseconds = @candidate
    )
    BEGIN
        SET @candidate = (@candidate + 1) % @windowMilliseconds;
    END;

    INSERT INTO @assignments (FullyQualifiedDomainName, SlotMilliseconds)
    VALUES (@fqdn, @candidate);

    FETCH NEXT FROM endpoint_cursor INTO @fqdn;
END;

CLOSE endpoint_cursor;
DEALLOCATE endpoint_cursor;

UPDATE slots
SET SlotMilliseconds = assignments.SlotMilliseconds
FROM central_policy.ReportScheduleSlots AS slots
INNER JOIN @assignments AS assignments
    ON assignments.FullyQualifiedDomainName =
       slots.FullyQualifiedDomainName;

ALTER TABLE central_policy.ReportScheduleSlots
    ADD CONSTRAINT CK_ReportScheduleSlots_SlotRange
        CHECK (SlotMilliseconds >= 0 AND SlotMilliseconds < 300000);

ALTER TABLE central_policy.ReportScheduleSlots
    ADD CONSTRAINT UQ_ReportScheduleSlots_SlotMilliseconds
        UNIQUE (SlotMilliseconds);

COMMIT TRANSACTION;
