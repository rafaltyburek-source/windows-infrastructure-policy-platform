SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'central_policy.ObservationAttributes', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.ObservationAttributes (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ObservationAttributes PRIMARY KEY,
        ObservationId UNIQUEIDENTIFIER NOT NULL,
        AttributeName NVARCHAR(200) NOT NULL,
        ValueJson NVARCHAR(MAX) NOT NULL,
        ValueType NVARCHAR(20) NOT NULL,
        CONSTRAINT FK_ObservationAttributes_Observations
            FOREIGN KEY (ObservationId) REFERENCES central_policy.Observations(Id),
        CONSTRAINT UQ_ObservationAttributes_Observation_Attribute
            UNIQUE (ObservationId, AttributeName)
    );
END;

IF OBJECT_ID(N'central_policy.AttributePolicies', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.AttributePolicies (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AttributePolicies PRIMARY KEY,
        Name NVARCHAR(100) NOT NULL,
        Description NVARCHAR(500) NULL,
        EnforcementMode NVARCHAR(30) NOT NULL,
        IsActive BIT NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL,
        CONSTRAINT UQ_AttributePolicies_Name UNIQUE (Name)
    );
END;

IF OBJECT_ID(N'central_policy.PolicyAttributes', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.PolicyAttributes (
        Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_PolicyAttributes PRIMARY KEY,
        PolicyId UNIQUEIDENTIFIER NOT NULL,
        AttributeName NVARCHAR(200) NOT NULL,
        ExpectedValueJson NVARCHAR(MAX) NOT NULL,
        ValueType NVARCHAR(20) NOT NULL,
        IsActive BIT NOT NULL,
        CONSTRAINT FK_PolicyAttributes_AttributePolicies
            FOREIGN KEY (PolicyId) REFERENCES central_policy.AttributePolicies(Id),
        CONSTRAINT UQ_PolicyAttributes_Policy_Attribute
            UNIQUE (PolicyId, AttributeName)
    );
END;

IF OBJECT_ID(N'central_policy.EndpointPolicyAssignments', N'U') IS NULL
BEGIN
    CREATE TABLE central_policy.EndpointPolicyAssignments (
        EndpointId UNIQUEIDENTIFIER NOT NULL,
        PolicyId UNIQUEIDENTIFIER NOT NULL,
        IsActive BIT NOT NULL,
        AssignedAtUtc DATETIME2(7) NOT NULL,
        CONSTRAINT PK_EndpointPolicyAssignments PRIMARY KEY (EndpointId, PolicyId),
        CONSTRAINT FK_EndpointPolicyAssignments_Endpoints
            FOREIGN KEY (EndpointId) REFERENCES central_policy.Endpoints(Id),
        CONSTRAINT FK_EndpointPolicyAssignments_AttributePolicies
            FOREIGN KEY (PolicyId) REFERENCES central_policy.AttributePolicies(Id)
    );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_ObservationAttributes_ObservationId'
      AND object_id = OBJECT_ID(N'central_policy.ObservationAttributes')
)
BEGIN
    CREATE INDEX IX_ObservationAttributes_ObservationId
        ON central_policy.ObservationAttributes (ObservationId);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_ObservationAttributes_AttributeName'
      AND object_id = OBJECT_ID(N'central_policy.ObservationAttributes')
)
BEGIN
    CREATE INDEX IX_ObservationAttributes_AttributeName
        ON central_policy.ObservationAttributes (AttributeName);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_EndpointPolicyAssignments_Endpoint_Active'
      AND object_id = OBJECT_ID(N'central_policy.EndpointPolicyAssignments')
)
BEGIN
    CREATE INDEX IX_EndpointPolicyAssignments_Endpoint_Active
        ON central_policy.EndpointPolicyAssignments (EndpointId, IsActive);
END;

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'software.zabbix.agent.version',
       N'"' + STRING_ESCAPE(JSON_VALUE(result.Details, '$.Version'), 'json') + N'"',
       N'string'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName IN (N'ZabbixVersion', N'Test-ZabbixVersion')
  AND JSON_VALUE(result.Details, '$.Version') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'software.zabbix.agent.version'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'software.qualys.agent.version',
       N'"' + STRING_ESCAPE(JSON_VALUE(result.Details, '$.Version'), 'json') + N'"',
       N'string'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName IN (N'QualysVersion', N'Test-QualysVersion')
  AND JSON_VALUE(result.Details, '$.Version') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'software.qualys.agent.version'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'network.default_gateway.present',
       LOWER(JSON_VALUE(result.Details, '$.HasDefaultGateway')), N'boolean'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName IN (N'IPConfiguration', N'Test-IPConfiguration')
  AND JSON_VALUE(result.Details, '$.HasDefaultGateway') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'network.default_gateway.present'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'network.dns.servers',
       dnsAggregate.DnsServers, N'json'
FROM central_policy.ObservationResults AS result
OUTER APPLY
(
    SELECT JSON_QUERY(
        N'[' + STRING_AGG(
            N'"' + STRING_ESCAPE(dns.[value], 'json') + N'"', N','
        ) + N']') AS DnsServers
    FROM OPENJSON(JSON_QUERY(result.Details, '$.Interfaces')) AS interfaceItem
    CROSS APPLY OPENJSON(JSON_QUERY(interfaceItem.[value], '$.DnsServers')) AS dns
) AS dnsAggregate
WHERE result.CheckName IN (N'IPConfiguration', N'Test-IPConfiguration')
  AND dnsAggregate.DnsServers IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'network.dns.servers'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId,
       N'firewall.profile.' + LOWER(profile.Name) + N'.enabled',
       IIF(profile.Enabled = 1, N'true', N'false'), N'boolean'
FROM central_policy.ObservationResults AS result
CROSS APPLY OPENJSON(JSON_QUERY(result.Details, '$.Profiles'))
WITH
(
    Name NVARCHAR(50) '$.Name',
    Enabled BIT '$.Enabled'
) AS profile
WHERE result.CheckName IN (N'FirewallRules', N'Test-FirewallRules')
  AND profile.Name IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName =
            N'firewall.profile.' + LOWER(profile.Name) + N'.enabled'
  );

INSERT INTO central_policy.ObservationAttributes
    (Id, ObservationId, AttributeName, ValueJson, ValueType)
SELECT NEWID(), result.ObservationId, N'firewall.required_rules.missing',
       JSON_QUERY(result.Details, '$.MissingRequiredRules'), N'json'
FROM central_policy.ObservationResults AS result
WHERE result.CheckName IN (N'FirewallRules', N'Test-FirewallRules')
  AND JSON_QUERY(result.Details, '$.MissingRequiredRules') IS NOT NULL
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.ObservationAttributes AS existing
      WHERE existing.ObservationId = result.ObservationId
        AND existing.AttributeName = N'firewall.required_rules.missing'
  );

DECLARE @policyId UNIQUEIDENTIFIER = 'd3c4f1e6-0d98-4a6b-a7d3-0f3d3c30d001';
DECLARE @nowUtc DATETIME2(7) = SYSUTCDATETIME();

IF NOT EXISTS (SELECT 1 FROM central_policy.AttributePolicies WHERE Id = @policyId)
BEGIN
    INSERT INTO central_policy.AttributePolicies
        (Id, Name, Description, EnforcementMode, IsActive, CreatedAtUtc)
    VALUES
        (@policyId, N'demo-endpoint-08-demonstration-baseline',
         N'Demonstration baseline captured from the accepted demo-endpoint-08.example.invalid state. Review before fleet rollout.',
         N'ManualApproval', 1, @nowUtc);
END;

;WITH Baseline(AttributeName, ExpectedValueJson, ValueType) AS
(
    SELECT N'firewall.profile.domain.enabled', N'true', N'boolean' UNION ALL
    SELECT N'firewall.profile.private.enabled', N'true', N'boolean' UNION ALL
    SELECT N'firewall.profile.public.enabled', N'true', N'boolean' UNION ALL
    SELECT N'firewall.required_rules.missing', N'[]', N'json' UNION ALL
    SELECT N'network.default_gateway.present', N'true', N'boolean' UNION ALL
    SELECT N'network.dns.servers', N'["192.0.2.13","192.0.2.14","192.0.2.15"]', N'json' UNION ALL
    SELECT N'software.qualys.agent.version', N'"6.4.1.22"', N'string' UNION ALL
    SELECT N'software.zabbix.agent.version', N'"7.0.23"', N'string'
)
INSERT INTO central_policy.PolicyAttributes
    (Id, PolicyId, AttributeName, ExpectedValueJson, ValueType, IsActive)
SELECT NEWID(), @policyId, baseline.AttributeName, baseline.ExpectedValueJson,
       baseline.ValueType, 1
FROM Baseline AS baseline
WHERE NOT EXISTS
(
    SELECT 1
    FROM central_policy.PolicyAttributes AS existing
    WHERE existing.PolicyId = @policyId
      AND existing.AttributeName = baseline.AttributeName
);

INSERT INTO central_policy.EndpointPolicyAssignments
    (EndpointId, PolicyId, IsActive, AssignedAtUtc)
SELECT endpoint.Id, @policyId, 1, @nowUtc
FROM central_policy.Endpoints AS endpoint
WHERE endpoint.ComputerName = N'demo-endpoint-08.example.invalid'
  AND NOT EXISTS
  (
      SELECT 1
      FROM central_policy.EndpointPolicyAssignments AS existing
      WHERE existing.EndpointId = endpoint.Id
        AND existing.PolicyId = @policyId
  );

COMMIT TRANSACTION;
