SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'central_policy.Endpoints', N'FullyQualifiedDomainName') IS NULL
BEGIN
    EXEC(N'
        ALTER TABLE central_policy.Endpoints
            ADD FullyQualifiedDomainName NVARCHAR(255) NULL;');
END;

EXEC(N'
    UPDATE central_policy.Endpoints
    SET FullyQualifiedDomainName = ComputerName
    WHERE FullyQualifiedDomainName IS NULL;');

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_Endpoints_FullyQualifiedDomainName'
      AND object_id = OBJECT_ID(N'central_policy.Endpoints')
)
BEGIN
    EXEC(N'
        CREATE UNIQUE INDEX UX_Endpoints_FullyQualifiedDomainName
            ON central_policy.Endpoints (FullyQualifiedDomainName)
            WHERE FullyQualifiedDomainName IS NOT NULL;');
END;

COMMIT TRANSACTION;
