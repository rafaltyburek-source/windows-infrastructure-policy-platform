SET XACT_ABORT ON;

IF DB_NAME() NOT IN (N'ExampleOrg_CM', N'ExampleOrg_CM_RetentionTest')
BEGIN
    THROW 51019, 'Retention permissions are restricted to ExampleOrg_CM or its isolated test copy.', 1;
END;

IF SUSER_ID(N'central_policy_retention') IS NULL
BEGIN
    THROW 51020, 'Create the central_policy_retention SQL login before applying this permission script.', 1;
END;

IF OBJECT_ID(N'central_policy.Observations', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.ObservationResults', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.ObservationAttributes', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.FirewallBaselines', N'U') IS NULL
   OR OBJECT_ID(N'central_policy.RetentionRuns', N'U') IS NULL
BEGIN
    THROW 51021, 'Apply the observation-retention schema migration before granting permissions.', 1;
END;

DECLARE @LoginId INT = SUSER_ID(N'central_policy_retention');
DECLARE @PrincipalId INT = DATABASE_PRINCIPAL_ID(N'central_policy_retention');
DECLARE @PublicPrincipalId INT = DATABASE_PRINCIPAL_ID(N'public');

BEGIN TRANSACTION;

IF @PrincipalId IS NULL
BEGIN
    CREATE USER [central_policy_retention]
        FOR LOGIN [central_policy_retention];
    SET @PrincipalId = DATABASE_PRINCIPAL_ID(N'central_policy_retention');
END;

IF ISNULL
(
    SUSER_SNAME
    (
        (SELECT sid
         FROM sys.database_principals
         WHERE principal_id = @PrincipalId)
    ),
    N''
) <> N'central_policy_retention'
BEGIN
    THROW 51027, 'The database user is not mapped to the dedicated retention login.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.server_role_members
    WHERE member_principal_id = @LoginId
)
BEGIN
    THROW 51022, 'The retention login must not belong to a fixed server role.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.server_permissions
    WHERE grantee_principal_id = @LoginId
      AND permission_name <> N'CONNECT SQL'
)
BEGIN
    THROW 51023, 'The retention login must not have elevated server permissions.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.database_role_members
    WHERE member_principal_id = @PrincipalId
      AND role_principal_id <> DATABASE_PRINCIPAL_ID(N'public')
)
BEGIN
    THROW 51024, 'The retention user must not belong to any database role.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.schemas
    WHERE principal_id = @PrincipalId
)
BEGIN
    THROW 51025, 'The retention user must not own a schema.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.database_permissions AS p
    WHERE p.grantee_principal_id = @PublicPrincipalId
      AND
      (
          (
              p.class = 0
              AND NOT
              (
                  p.permission_name = N'CONNECT'
                  AND p.state = N'G'
                  AND p.minor_id = 0
              )
          )
          OR p.class NOT IN (0, 1)
          OR
          (
              p.class = 1
              AND COALESCE(
                  OBJECTPROPERTYEX(p.major_id, N'IsMSShipped'),
                  0) = 0
          )
      )
)
BEGIN
    THROW 51028, 'The public database role has permissions outside the retention login allowlist.', 1;
END;

IF EXISTS
(
    SELECT 1
    FROM sys.database_permissions AS p
    WHERE p.grantee_principal_id = @PrincipalId
      AND
      (
          p.class <> 1
          OR p.state <> N'G'
          OR p.minor_id <> 0
          OR NOT
          (
              (
                  p.major_id = OBJECT_ID(N'central_policy.Observations')
                  AND p.permission_name IN (N'SELECT', N'DELETE')
              )
              OR
              (
                  p.major_id = OBJECT_ID(N'central_policy.ObservationResults')
                  AND p.permission_name IN (N'SELECT', N'DELETE')
              )
              OR
              (
                  p.major_id = OBJECT_ID(N'central_policy.ObservationAttributes')
                  AND p.permission_name IN (N'SELECT', N'DELETE')
              )
              OR
              (
                  p.major_id = OBJECT_ID(N'central_policy.FirewallBaselines')
                  AND p.permission_name = N'SELECT'
              )
              OR
              (
                  p.major_id = OBJECT_ID(N'central_policy.RetentionRuns')
                  AND p.permission_name IN (N'SELECT', N'INSERT', N'UPDATE')
              )
          )
      )
)
BEGIN
    THROW 51026, 'The retention user already has permissions outside the approved table allowlist.', 1;
END;

GRANT SELECT, DELETE
    ON OBJECT::central_policy.Observations
    TO [central_policy_retention];
GRANT SELECT, DELETE
    ON OBJECT::central_policy.ObservationResults
    TO [central_policy_retention];
GRANT SELECT, DELETE
    ON OBJECT::central_policy.ObservationAttributes
    TO [central_policy_retention];
GRANT SELECT
    ON OBJECT::central_policy.FirewallBaselines
    TO [central_policy_retention];
GRANT SELECT, INSERT, UPDATE
    ON OBJECT::central_policy.RetentionRuns
    TO [central_policy_retention];

COMMIT TRANSACTION;
