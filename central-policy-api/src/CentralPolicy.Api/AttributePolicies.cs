using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public static class EndpointAttributeExtractor
{
    public static IReadOnlyList<ObservedAttributeValue> Extract(EndpointObservationRequest request)
    {
        var attributes = new List<ObservedAttributeValue>();
        var results = request.Results.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);

        if (TryGetResult(results, "ZabbixVersion", out var zabbix) &&
            TryGetProperty(zabbix.Details, "Version", out var zabbixVersion))
        {
            attributes.Add(StringAttribute("software.zabbix.agent.version", zabbixVersion));
        }

        if (TryGetResult(results, "QualysVersion", out var qualys) &&
            TryGetProperty(qualys.Details, "Version", out var qualysVersion))
        {
            attributes.Add(StringAttribute("software.qualys.agent.version", qualysVersion));
        }

        AddInstalledApplicationVersion(
            attributes, results, "ChromeVersion", "software.google.chrome.version");
        AddInstalledApplicationVersion(
            attributes, results, "NotepadPlusPlusVersion", "software.notepadplusplus.version");

        if (TryGetResult(results, "IPConfiguration", out var ipConfiguration))
        {
            if (TryGetProperty(ipConfiguration.Details, "HasDefaultGateway", out var hasGateway) &&
                (hasGateway.ValueKind is JsonValueKind.True or JsonValueKind.False))
            {
                attributes.Add(BooleanAttribute("network.default_gateway.present", hasGateway));
            }

            var dnsServers = ExtractDnsServers(ipConfiguration.Details);
            if (dnsServers.Count > 0)
            {
                attributes.Add(JsonAttribute(
                    "network.dns.servers",
                    JsonSerializer.SerializeToElement(dnsServers)));
            }
        }

        if (TryGetResult(results, "PendingReboot", out var pendingReboot) &&
            string.Equals(pendingReboot.Status, "Pass", StringComparison.OrdinalIgnoreCase) &&
            TryGetProperty(pendingReboot.Details, "PendingReboot", out var pendingRebootValue) &&
            (pendingRebootValue.ValueKind is JsonValueKind.True or JsonValueKind.False))
        {
            attributes.Add(BooleanAttribute("PendingReboot", pendingRebootValue));
        }

        if (TryGetResult(results, "MachineUpTime", out var machineUpTime) &&
            TryGetProperty(machineUpTime.Details, "MachineUpTime", out var machineUpTimeValue) &&
            machineUpTimeValue.ValueKind == JsonValueKind.String)
        {
            attributes.Add(StringAttribute("MachineUpTime", machineUpTimeValue));
        }

        foreach (var serviceResult in results.Values
                     .Where(item => IsWindowsServiceResult(item)))
        {
            AddWindowsServiceAttributes(attributes, serviceResult);
        }

        if (TryGetResult(results, "FirewallRules", out var firewall) &&
            TryGetProperty(firewall.Details, "Profiles", out var profiles) &&
            profiles.ValueKind == JsonValueKind.Array)
        {
            foreach (var profile in profiles.EnumerateArray())
            {
                if (!TryGetProperty(profile, "Name", out var name) ||
                    !TryGetProperty(profile, "Enabled", out var enabled) ||
                    name.ValueKind != JsonValueKind.String ||
                    enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    continue;
                }

                var profileName = name.GetString();
                if (string.IsNullOrWhiteSpace(profileName))
                {
                    continue;
                }

                attributes.Add(BooleanAttribute(
                    $"firewall.profile.{NormalizeName(profileName)}.enabled",
                    enabled));
            }

            if (TryGetProperty(firewall.Details, "MissingRequiredRules", out var missingRules) &&
                missingRules.ValueKind == JsonValueKind.Array)
            {
                attributes.Add(JsonAttribute("firewall.required_rules.missing", missingRules));
            }
        }

        return attributes
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Last())
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddInstalledApplicationVersion(
        ICollection<ObservedAttributeValue> attributes,
        IReadOnlyDictionary<string, CheckResultRequest> results,
        string checkName,
        string attributeName)
    {
        if (TryGetResult(results, checkName, out var result) &&
            string.Equals(result.Status, "Pass", StringComparison.OrdinalIgnoreCase) &&
            TryGetProperty(result.Details, "Installed", out var installed) &&
            installed.ValueKind == JsonValueKind.True &&
            TryGetProperty(result.Details, "Version", out var version) &&
            version.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(version.GetString()))
        {
            attributes.Add(StringAttribute(attributeName, version));
        }
    }

    private static IReadOnlyList<string> ExtractDnsServers(JsonElement details)
    {
        if (!TryGetProperty(details, "Interfaces", out var interfaces) ||
            interfaces.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return interfaces
            .EnumerateArray()
            .Where(item => TryGetProperty(item, "DnsServers", out _))
            .SelectMany(item =>
            {
                TryGetProperty(item, "DnsServers", out var dns);
                return dns.ValueKind == JsonValueKind.Array
                    ? dns.EnumerateArray()
                        .Where(value => value.ValueKind == JsonValueKind.String)
                        .Select(value => value.GetString())
                        .Where(value => !string.IsNullOrWhiteSpace(value))!
                    : [];
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
    }

    private static ObservedAttributeValue StringAttribute(string name, JsonElement value) =>
        new(name, JsonSerializer.Serialize(value.GetString() ?? string.Empty), "string");

    private static ObservedAttributeValue BooleanAttribute(string name, JsonElement value) =>
        new(name, value.GetBoolean() ? "true" : "false", "boolean");

    private static ObservedAttributeValue JsonAttribute(string name, JsonElement value) =>
        new(name, value.GetRawText(), "json");

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetResult(
        IReadOnlyDictionary<string, CheckResultRequest> results,
        string name,
        out CheckResultRequest result)
    {
        if (results.TryGetValue(name, out result!))
        {
            return true;
        }

        return results.TryGetValue($"Test-{name}", out result!);
    }

    private static string NormalizeName(string value) =>
        value.Trim().ToLowerInvariant().Replace(' ', '_');

    private static bool IsWindowsServiceResult(CheckResultRequest result)
    {
        if (TryGetProperty(result.Details, "Status", out var status) &&
            status.ValueKind == JsonValueKind.String &&
            string.Equals(status.GetString(), "NotInstalled", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (TryGetProperty(result.Details, "StartupType", out var startupType) &&
            startupType.ValueKind == JsonValueKind.String &&
            string.Equals(startupType.GetString(), "Not installed", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryGetProperty(result.Details, "ServiceName", out var serviceName) &&
               serviceName.ValueKind == JsonValueKind.String &&
               !string.IsNullOrWhiteSpace(serviceName.GetString()) &&
               (TryGetProperty(result.Details, "Status", out status) &&
                status.ValueKind == JsonValueKind.String ||
                TryGetProperty(result.Details, "StartupType", out startupType) &&
                startupType.ValueKind == JsonValueKind.String);
    }

    private static void AddWindowsServiceAttributes(
        ICollection<ObservedAttributeValue> attributes,
        CheckResultRequest result)
    {
        if (TryGetProperty(result.Details, "Status", out var status) &&
            status.ValueKind == JsonValueKind.String)
        {
            attributes.Add(StringAttribute($"{CanonicalCheckName(result.Name)}.Status", status));
        }

        if (TryGetProperty(result.Details, "StartupType", out var startupType) &&
            startupType.ValueKind == JsonValueKind.String)
        {
            attributes.Add(StringAttribute($"{CanonicalCheckName(result.Name)}.StartupType", startupType));
        }
    }

    private static string CanonicalCheckName(string name) =>
        name.StartsWith("Test-", StringComparison.OrdinalIgnoreCase)
            ? name[5..]
            : name;
}

public static class AttributeValueComparer
{
    public static bool Equals(
        string observedValue,
        string observedType,
        string expectedValue,
        string expectedType)
    {
        if (!string.Equals(observedType, expectedType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(observedType, "json", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(observedValue, expectedValue, StringComparison.Ordinal);
        }

        try
        {
            using var observed = JsonDocument.Parse(observedValue);
            using var expected = JsonDocument.Parse(expectedValue);
            return JsonElementDeepEquals(observed.RootElement, expected.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool JsonElementDeepEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind)
        {
            return false;
        }

        if (left.ValueKind == JsonValueKind.Array)
        {
            var leftValues = left.EnumerateArray().Select(item => item.GetRawText()).OrderBy(item => item).ToArray();
            var rightValues = right.EnumerateArray().Select(item => item.GetRawText()).OrderBy(item => item).ToArray();
            return leftValues.SequenceEqual(rightValues, StringComparer.Ordinal);
        }

        return left.ValueKind switch
        {
            JsonValueKind.Object => left.EnumerateObject()
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .SequenceEqual(
                    right.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal),
                    new JsonPropertyComparer()),
            JsonValueKind.String => left.GetString() == right.GetString(),
            JsonValueKind.Number => left.GetRawText() == right.GetRawText(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => left.GetRawText() == right.GetRawText(),
            _ => left.GetRawText() == right.GetRawText()
        };
    }

    private sealed class JsonPropertyComparer : IEqualityComparer<JsonProperty>
    {
        public bool Equals(JsonProperty left, JsonProperty right) =>
            left.Name == right.Name && JsonElementDeepEquals(left.Value, right.Value);

        public int GetHashCode(JsonProperty value) => value.Name.GetHashCode(StringComparison.Ordinal);
    }
}

public sealed class AttributePolicyService(
    PolicyDbContext db,
    BaselinePolicyStore baselineStore,
    RemediationOptions remediationOptions)
{
    public async Task<AttributeDriftResponse?> GetEndpointDriftAsync(
        string computerName,
        CancellationToken cancellationToken)
    {
        var endpoint = await db.Endpoints
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.ComputerName == computerName, cancellationToken);
        if (endpoint is null)
        {
            return null;
        }

        var baselineFile = await baselineStore.TryLoadAsync(
            endpoint.FullyQualifiedDomainName ?? endpoint.ComputerName,
            cancellationToken);

        var assignment = await db.EndpointPolicyAssignments
            .AsNoTracking()
            .Include(item => item.Policy)
            .ThenInclude(item => item.Attributes)
            .Where(item => item.EndpointId == endpoint.Id && item.IsActive && item.Policy.IsActive)
            .SingleOrDefaultAsync(cancellationToken);
        if (baselineFile is null && assignment is null)
        {
            return new AttributeDriftResponse(
                endpoint.ComputerName,
                null,
                "NotConfigured",
                "No active baseline policy is assigned.",
                []);
        }

        var latestObservation = await db.Observations
            .AsNoTracking()
            .Where(item => item.EndpointId == endpoint.Id)
            .OrderByDescending(item => item.CollectedAtUtc)
            .Select(item => new
            {
                item.Id,
                item.CollectedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);
        var baselineName = baselineFile is not null
            ? $"{baselineFile.TargetFqdn}#rev{baselineFile.Revision}"
            : assignment!.Policy.Name;
        var enforcementMode = baselineFile?.EnforcementMode ?? assignment!.Policy.EnforcementMode;
        var expectedAttributes = baselineFile is not null
            ? baselineFile.ExpectedAttributes
            : assignment!.Policy.Attributes
                .Where(item => item.IsActive)
                .Select(item => new BaselineExpectedAttribute(
                    item.AttributeName,
                    item.ExpectedValueJson,
                    item.ValueType))
                .ToArray();

        if (latestObservation is null)
        {
            return new AttributeDriftResponse(
                endpoint.ComputerName,
                baselineName,
                enforcementMode,
                "No observation is available.",
                []);
        }

        var latestAttributes = await db.ObservationAttributes
            .AsNoTracking()
            .Where(item => item.ObservationId == latestObservation.Id)
            .ToArrayAsync(cancellationToken);
        var latestRemediations = await db.RemediationCommands
            .AsNoTracking()
            .Where(item => item.EndpointId == endpoint.Id)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ToArrayAsync(cancellationToken);
        var remediationsByAttribute = latestRemediations
            .GroupBy(item => item.AttributeName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First(),
                StringComparer.OrdinalIgnoreCase);
        var observed = latestAttributes
            .ToDictionary(item => item.AttributeName, StringComparer.OrdinalIgnoreCase);
        var drift = expectedAttributes
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(policyAttribute =>
            {
                observed.TryGetValue(policyAttribute.Name, out var actual);
                var state = actual is null
                    ? "Missing"
                    : AttributeValueComparer.Equals(
                        actual.ValueJson,
                        actual.ValueType,
                        policyAttribute.ExpectedValueJson,
                        policyAttribute.ValueType)
                        ? "InSync"
                        : "Drift";
                return new AttributeDriftItem(
                    policyAttribute.Name,
                    actual?.ValueJson,
                    actual?.ValueType,
                    policyAttribute.ExpectedValueJson,
                    policyAttribute.ValueType,
                    state,
                    state is "Drift" or "Missing"
                        ? "Set the observed attribute to the baseline value after approval."
                        : null,
                    state == "Drift" &&
                    RemediationValidation.TryGetServiceAttribute(
                        policyAttribute.Name,
                        remediationOptions,
                        out _,
                        out _),
                    remediationsByAttribute.TryGetValue(policyAttribute.Name, out var remediation)
                        ? new ActiveRemediationInfo(
                            remediation.Status,
                            remediation.CreatedAtUtc,
                            remediation.EstimatedExecutionAtUtc,
                            remediation.ExpiresAtUtc,
                            remediation.ResultMessage)
                        : null);
            })
            .ToArray();

        return new AttributeDriftResponse(
            endpoint.ComputerName,
            baselineName,
            enforcementMode,
            "Differences are advisory until manually approved.",
            drift);
    }
}

public sealed record ObservedAttributeValue(string Name, string Value, string ValueType);
public sealed record AttributeDriftResponse(
    string ComputerName,
    string? PolicyName,
    string EnforcementMode,
    string Message,
    IReadOnlyList<AttributeDriftItem> Attributes);
public sealed record AttributeDriftItem(
    string AttributeName,
    string? ObservedValue,
    string? ObservedValueType,
    string ExpectedValue,
    string ExpectedValueType,
    string State,
    string? ProposedAction,
    bool CanRemediate,
    ActiveRemediationInfo? ActiveRemediation);
public sealed record ActiveRemediationInfo(
    string Status,
    DateTime ApprovedAtUtc,
    DateTime EstimatedExecutionAtUtc,
    DateTime ExpiresAtUtc,
    string? ResultMessage);
