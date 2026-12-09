SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.ReportScheduleSlots', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.ReportScheduleSlots (
        FullyQualifiedDomainName NVARCHAR(255) NOT NULL
            CONSTRAINT PK_ReportScheduleSlots PRIMARY KEY,
        SlotMilliseconds INT NOT NULL,
        AssignedAtUtc DATETIME2(7) NOT NULL,
        CONSTRAINT CK_ReportScheduleSlots_SlotRange
            CHECK (SlotMilliseconds >= 0 AND SlotMilliseconds < 1800000),
        CONSTRAINT UQ_ReportScheduleSlots_SlotMilliseconds
            UNIQUE (SlotMilliseconds)
    );
END;

COMMIT TRANSACTION;
