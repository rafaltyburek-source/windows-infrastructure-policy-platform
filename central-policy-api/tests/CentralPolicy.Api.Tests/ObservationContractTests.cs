using System.Text.Json;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.EntityFrameworkCore;
using Xunit;

public sealed class ObservationContractTests
{
    [Fact]
    public void ValidObservationIsAcceptedByContract()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [
                new CheckResultRequest(
                    "QualysVersion",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""{"Version":"6.4.1.22"}""").RootElement)
            ]);

        Assert.Null(request.Validate());
    }

    [Fact]
    public void InvalidStatusIsRejected()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [new CheckResultRequest("Test", "Unknown", DateTime.UtcNow, JsonDocument.Parse("{}").RootElement)]);

        Assert.NotNull(request.Validate());
    }

    [Fact]
    public void PersistenceModelUsesDedicatedSchema()
    {
        var options = new DbContextOptionsBuilder<PolicyDbContext>()
            .UseSqlServer("Server=<SQL_SERVER>;Database=<DATABASE>;User Id=<USER>;Password=<PASSWORD>")
            .Options;
        using var db = new PolicyDbContext(options);

        Assert.Equal("central_policy", db.Model.GetDefaultSchema());
        Assert.All(
            db.Model.GetEntityTypes(),
            entity => Assert.Equal("central_policy", entity.GetSchema()));
    }

    [Theory]
    [InlineData(5, "Pass", DashboardStatus.Healthy)]
    [InlineData(5, "Fail", DashboardStatus.Failed)]
    [InlineData(5, "Error", DashboardStatus.Failed)]
    [InlineData(120, "Pass", DashboardStatus.Unreported)]
    [InlineData(120, "Fail", DashboardStatus.Unreported)]
    public void DashboardStatusMatchesLatestObservation(
        int minutesSinceLastSeen,
        string resultStatus,
        string expected)
    {
        var now = new DateTime(2026, 8, 18, 10, 0, 0, DateTimeKind.Utc);

        var actual = DashboardStatus.Determine(
            now.AddMinutes(-minutesSinceLastSeen),
            [resultStatus],
            now,
            TimeSpan.FromMinutes(90));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void DashboardAccessMatchesConfiguredDomainUsersCaseInsensitively()
    {
        var allowed = DashboardAccess.ParseAllowedUsers(
            "DOMAIN\\operator;DOMAIN\\operator_admin");
        var identity = new GenericIdentity("domain\\OPERATOR");
        var principal = new ClaimsPrincipal(identity);

        Assert.True(DashboardAccess.IsAllowed(principal, allowed));
        Assert.False(DashboardAccess.IsAllowed(
            new ClaimsPrincipal(new GenericIdentity("DOMAIN\\other")),
            allowed));
    }

    [Fact]
    public void AttributeExtractorCreatesStablePolicyAttributes()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [
                new CheckResultRequest(
                    "FirewallRules",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"MissingRequiredRules":[],"Profiles":[
                      {"Name":"Domain","Enabled":true},
                      {"Name":"Private","Enabled":true},
                      {"Name":"Public","Enabled":true}]}
                    """).RootElement),
                new CheckResultRequest(
                    "ZabbixVersion",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""{"Version":"7.0.23"}""").RootElement),
                new CheckResultRequest(
                    "QualysVersion",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""{"Version":"6.4.1.22"}""").RootElement),
                new CheckResultRequest(
                    "IPConfiguration",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"HasDefaultGateway":true,"Interfaces":[
                      {"DnsServers":["192.0.2.14","192.0.2.13"]}]}
                    """).RootElement),
                new CheckResultRequest(
                    "PendingReboot",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"PendingReboot":false,"Source":"Microsoft.Update.SystemInfo.RebootRequired","Scope":"WindowsUpdate"}
                    """).RootElement),
                new CheckResultRequest(
                    "MachineUpTime",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"MachineUpTime":"12 dni 4 godziny 37 minut","LastBootUpTime":"2026-08-07T12:00:00"}
                    """).RootElement),
                new CheckResultRequest(
                    "WinLogBeat",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"ServiceName":"winlogbeat","DisplayName":"winlogbeat","Status":"Running","StartupType":"Automatic (Delayed Start)"}
                    """).RootElement)
            ]);

        var attributes = EndpointAttributeExtractor.Extract(request);

        Assert.Equal(12, attributes.Count);
        Assert.Contains(attributes, item =>
            item.Name == "software.zabbix.agent.version" &&
            item.Value == "\"7.0.23\"" &&
            item.ValueType == "string");
        Assert.Contains(attributes, item =>
            item.Name == "network.dns.servers" &&
            item.Value == """["192.0.2.13","192.0.2.14"]""");
        Assert.Contains(attributes, item =>
            item.Name == "PendingReboot" &&
            item.Value == "false" &&
            item.ValueType == "boolean");
        Assert.Contains(attributes, item =>
            item.Name == "MachineUpTime" &&
            item.Value == "\"12 dni 4 godziny 37 minut\"" &&
            item.ValueType == "string");
        Assert.Contains(attributes, item =>
            item.Name == "WinLogBeat.Status" &&
            item.Value == "\"Running\"" &&
            item.ValueType == "string");
        Assert.Contains(attributes, item =>
            item.Name == "WinLogBeat.StartupType" &&
            item.Value == "\"Automatic (Delayed Start)\"" &&
            item.ValueType == "string");
    }

    [Theory]
    [InlineData("ChromeVersion", "software.google.chrome.version", "131.0.1.2")]
    [InlineData("NotepadPlusPlusVersion", "software.notepadplusplus.version", "8.8.8")]
    [InlineData("Test-ChromeVersion", "software.google.chrome.version", "131.0.1.2, 132.0.0.0")]
    public void AttributeExtractorIncludesOnlyReportedInstalledApplicationVersions(
        string checkName, string attributeName, string version)
    {
        var request = new EndpointObservationRequest(
            "1.0", "0.1.20", DateTime.UtcNow, "HOST", "Windows Server",
            [new CheckResultRequest(checkName, "Pass", DateTime.UtcNow,
                JsonSerializer.SerializeToElement(new { Installed = true, Version = version }))]);

        Assert.Null(request.Validate());
        var attribute = Assert.Single(EndpointAttributeExtractor.Extract(request));
        Assert.Equal(attributeName, attribute.Name);
        Assert.Equal(JsonSerializer.Serialize(version), attribute.Value);
        Assert.Equal("string", attribute.ValueType);
    }

    [Theory]
    [InlineData("Pass", """{"Installed":false,"Version":"131.0.1.2"}""")]
    [InlineData("Fail", """{"Installed":true,"Version":"131.0.1.2"}""")]
    [InlineData("Error", """{"Installed":true,"Version":"131.0.1.2"}""")]
    [InlineData("Pass", """{"Installed":true,"Version":""}""")]
    [InlineData("Pass", """{"Installed":true,"Version":"   "}""")]
    [InlineData("Pass", """{"Installed":true,"Version":123}""")]
    [InlineData("Pass", """{}""")]
    public void AttributeExtractorDoesNotInventApplicationVersions(string status, string details)
    {
        var request = new EndpointObservationRequest(
            "1.0", "0.1.20", DateTime.UtcNow, "HOST", "Windows Server",
            [new CheckResultRequest("ChromeVersion", status, DateTime.UtcNow,
                JsonDocument.Parse(details).RootElement)]);

        Assert.Empty(EndpointAttributeExtractor.Extract(request));
    }

    [Fact]
    public void AttributeExtractorPreservesLegacyTestWinLogBeatCompatibility()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [
                new CheckResultRequest(
                    "Test-WinLogBeat",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""{"ServiceName":"winlogbeat","Status":"Running","StartupType":"Automatic (Delayed Start)"}""").RootElement)
            ]);

        var attributes = EndpointAttributeExtractor.Extract(request);

        Assert.Equal(2, attributes.Count);
        Assert.Contains(attributes, item =>
            item.Name == "WinLogBeat.Status" &&
            item.Value == "\"Running\"" &&
            item.ValueType == "string");
        Assert.Contains(attributes, item =>
            item.Name == "WinLogBeat.StartupType" &&
            item.Value == "\"Automatic (Delayed Start)\"" &&
            item.ValueType == "string");
    }

    [Fact]
    public void AttributeExtractorSupportsAnyConfiguredWindowsService()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [
                new CheckResultRequest(
                    "MSSQLSERVER",
                    "Pass",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"ServiceName":"MSSQLSERVER","DisplayName":"SQL Server","Status":"Running","StartupType":"Automatic"}
                    """).RootElement)
            ]);

        var attributes = EndpointAttributeExtractor.Extract(request);

        Assert.Equal(
            [
                "MSSQLSERVER.StartupType",
                "MSSQLSERVER.Status"
            ],
            attributes.Select(item => item.Name).ToArray());
    }

    [Fact]
    public void FirewallDriftClassifiesAddedRemovedAndChangedRules()
    {
        var baselineRule = new FirewallRuleResponse(
            "same",
            "Rule-Same",
            "Same rule",
            "Group",
            "Inbound",
            "Allow",
            "Domain",
            "Local",
            ["TCP"],
            ["443"],
            ["*"],
            ["*"],
            ["*"],
            [],
            []);
        var changedRule = baselineRule with { Action = "Block" };
        var addedRule = baselineRule with { RuleKey = "added", Name = "Rule-Added" };
        var removedRule = baselineRule with { RuleKey = "removed", Name = "Rule-Removed" };

        var drift = FirewallDriftService.Compare(
            [changedRule, addedRule],
            [baselineRule, removedRule]);

        Assert.Equal(
            [FirewallDriftChangeType.Added, FirewallDriftChangeType.Removed, FirewallDriftChangeType.Changed],
            drift.Select(item => item.ChangeType).ToArray());
    }

    [Theory]
    [InlineData("WinLogBeat.Status", "Running", true)]
    [InlineData("WinLogBeat.Status", "Stopped", true)]
    [InlineData("WinLogBeat.Status", "Restart-Service", false)]
    [InlineData("WinLogBeat.StartupType", "Automatic", true)]
    [InlineData("WinLogBeat.StartupType", "Automatic (Delayed Start)", true)]
    [InlineData("WinLogBeat.StartupType", "Manual", true)]
    [InlineData("WinLogBeat.StartupType", "Disabled", true)]
    [InlineData("WinLogBeat.StartupType", "Invoke-Expression", false)]
    public void RemediationAllowlistRejectsArbitraryServiceValues(
        string attributeName,
        string value,
        bool expected)
    {
        var options = new RemediationOptions(
        [
            new AllowedWindowsService("WinLogBeat", "winlogbeat")
        ]);

        Assert.True(RemediationValidation.TryGetServiceAttribute(
            attributeName,
            options,
            out _,
            out var attribute));
        Assert.Equal(expected, RemediationValidation.IsAllowedValue(attribute, value));
    }

    [Fact]
    public void RemediationAllowlistRejectsUnconfiguredAttributes()
    {
        var options = new RemediationOptions(
        [
            new AllowedWindowsService("WinLogBeat", "winlogbeat")
        ]);

        Assert.False(RemediationValidation.TryGetServiceAttribute(
            "Unconfigured.Status",
            options,
            out _,
            out _));
        Assert.False(RemediationValidation.TryGetServiceAttribute(
            "WinLogBeat.Script",
            options,
            out _,
            out _));
    }

    [Fact]
    public void AttributeExtractorOmitsUninstalledWindowsService()
    {
        var request = new EndpointObservationRequest(
            "1.0",
            "0.1.0",
            DateTime.UtcNow,
            "demo-endpoint-08.example.invalid",
            "Windows Server",
            [
                new CheckResultRequest(
                    "ZabbixAgent2",
                    "Fail",
                    DateTime.UtcNow,
                    JsonDocument.Parse("""
                    {"ServiceName":"zabbix_agent2","Status":"NotInstalled","StartupType":"Not installed"}
                    """).RootElement)
            ]);

        var attributes = EndpointAttributeExtractor.Extract(request);

        Assert.Empty(attributes);
    }

    [Theory]
    [InlineData("7.0.23", "7.0.23", "string", true)]
    [InlineData("7.0.23", "7.0.24", "string", false)]
    [InlineData("[\"192.0.2.14\",\"192.0.2.13\"]", "[\"192.0.2.13\",\"192.0.2.14\"]", "json", true)]
    [InlineData("true", "false", "boolean", false)]
    public void AttributeComparerDetectsDrift(
        string observed,
        string expected,
        string valueType,
        bool shouldMatch)
    {
        Assert.Equal(
            shouldMatch,
            AttributeValueComparer.Equals(observed, valueType, expected, valueType));
    }

    [Fact]
    public async Task BaselineStoreLoadsEndpointFileAndPreservesTypedValues()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory, "server.example.com.json"),
                """
                {
                  "schemaVersion": "1.0",
                  "targetFqdn": "SERVER.EXAMPLE.COM",
                  "revision": 3,
                  "description": "Test baseline",
                  "enforcementMode": "ManualApproval",
                  "attributes": {
                    "network.default_gateway.present": {
                      "type": "boolean",
                      "value": true
                    },
                    "software.zabbix.agent.version": {
                      "type": "string",
                      "value": "7.0.23"
                    }
                  }
                }
                """);

            var document = await new BaselinePolicyStore(directory)
                .TryLoadAsync("server.example.com", CancellationToken.None);

            Assert.NotNull(document);
            Assert.Equal(3, document.Revision);
            Assert.Equal(
                "true",
                document.ExpectedAttributes.Single(item =>
                    item.Name == "network.default_gateway.present").ExpectedValueJson);
            Assert.Equal(
                "\"7.0.23\"",
                document.ExpectedAttributes.Single(item =>
                    item.Name == "software.zabbix.agent.version").ExpectedValueJson);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task BaselineStoreRejectsMismatchedTargetIdentity()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory, "server.example.com.json"),
                """
                {
                  "schemaVersion": "1.0",
                  "targetFqdn": "other.example.com",
                  "revision": 1,
                  "enforcementMode": "ManualApproval",
                  "attributes": {
                    "network.default_gateway.present": {
                      "type": "boolean",
                      "value": true
                    }
                  }
                }
                """);

            await Assert.ThrowsAsync<BaselinePolicyLoadException>(() =>
                new BaselinePolicyStore(directory)
                    .TryLoadAsync("server.example.com", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
