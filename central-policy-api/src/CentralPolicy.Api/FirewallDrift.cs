using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public sealed class FirewallDriftService(PolicyDbContext db)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<FirewallDriftResponse?> GetAsync(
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

        var latest = await db.ObservationResults
            .AsNoTracking()
            .Where(item =>
                item.Observation.EndpointId == endpoint.Id &&
                item.CheckName == "FirewallRules")
            .OrderByDescending(item => item.CheckedAtUtc)
            .Select(item => new
            {
                item.Details,
                CollectedAtUtc = item.Observation.CollectedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);
        var baseline = await db.FirewallBaselines
            .AsNoTracking()
            .Where(item =>
                item.EndpointId == endpoint.Id &&
                item.Status == FirewallBaselineStatus.Approved)
            .OrderByDescending(item => item.Revision)
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null)
        {
            return new FirewallDriftResponse(
                endpoint.ComputerName,
                "Unreported",
                null,
                null,
                0,
                baseline?.RuleCount ?? 0,
                0,
                0,
                0,
                []);
        }

        var currentRules = ParseRules(latest.Details);
        if (baseline is null)
        {
            return new FirewallDriftResponse(
                endpoint.ComputerName,
                "NoBaseline",
                latest.CollectedAtUtc,
                null,
                currentRules.Count,
                0,
                0,
                0,
                0,
                []);
        }

        var baselineRules = JsonSerializer.Deserialize<IReadOnlyList<FirewallRuleResponse>>(
                                baseline.RulesJson,
                                SerializerOptions) ??
                            [];
        var items = Compare(currentRules, baselineRules);
        return new FirewallDriftResponse(
            endpoint.ComputerName,
            items.Count == 0 ? "InSync" : "Drift",
            latest.CollectedAtUtc,
            baseline.Revision,
            currentRules.Count,
            baselineRules.Count,
            items.Count(item => item.ChangeType == FirewallDriftChangeType.Added),
            items.Count(item => item.ChangeType == FirewallDriftChangeType.Removed),
            items.Count(item => item.ChangeType == FirewallDriftChangeType.Changed),
            items);
    }

    public static IReadOnlyList<FirewallDriftItem> Compare(
        IReadOnlyList<FirewallRuleResponse> current,
        IReadOnlyList<FirewallRuleResponse> baseline)
    {
        var currentByKey = current
            .Where(item => !string.IsNullOrWhiteSpace(item.RuleKey))
            .ToDictionary(item => item.RuleKey, StringComparer.OrdinalIgnoreCase);
        var baselineByKey = baseline
            .Where(item => !string.IsNullOrWhiteSpace(item.RuleKey))
            .ToDictionary(item => item.RuleKey, StringComparer.OrdinalIgnoreCase);
        var items = new List<FirewallDriftItem>();

        foreach (var item in currentByKey.Values)
        {
            if (!baselineByKey.TryGetValue(item.RuleKey, out var baselineRule))
            {
                items.Add(new FirewallDriftItem(
                    FirewallDriftChangeType.Added,
                    item.RuleKey,
                    item,
                    null));
                continue;
            }

            if (!Equivalent(item, baselineRule))
            {
                items.Add(new FirewallDriftItem(
                    FirewallDriftChangeType.Changed,
                    item.RuleKey,
                    item,
                    baselineRule));
            }
        }

        foreach (var item in baselineByKey.Values)
        {
            if (!currentByKey.ContainsKey(item.RuleKey))
            {
                items.Add(new FirewallDriftItem(
                    FirewallDriftChangeType.Removed,
                    item.RuleKey,
                    null,
                    item));
            }
        }

        return items
            .OrderBy(item => item.ChangeType switch
            {
                FirewallDriftChangeType.Added => 0,
                FirewallDriftChangeType.Removed => 1,
                _ => 2
            })
            .ThenBy(item => item.RuleKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool Equivalent(FirewallRuleResponse left, FirewallRuleResponse right) =>
        JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right);

    private static IReadOnlyList<FirewallRuleResponse> ParseRules(string details)
    {
        using var document = JsonDocument.Parse(details);
        return document.RootElement.TryGetProperty("EnabledInboundRules", out var rules)
            ? JsonSerializer.Deserialize<IReadOnlyList<FirewallRuleResponse>>(
                  rules.GetRawText(),
                  SerializerOptions) ?? []
            : [];
    }
}

public static class FirewallDriftChangeType
{
    public const string Added = "Added";
    public const string Removed = "Removed";
    public const string Changed = "Changed";
}

public sealed record FirewallDriftItem(
    string ChangeType,
    string RuleKey,
    FirewallRuleResponse? Current,
    FirewallRuleResponse? Baseline);

public sealed record FirewallDriftResponse(
    string ComputerName,
    string State,
    DateTime? CurrentCollectedAtUtc,
    int? BaselineRevision,
    int CurrentRuleCount,
    int BaselineRuleCount,
    int AddedCount,
    int RemovedCount,
    int ChangedCount,
    IReadOnlyList<FirewallDriftItem> Items);
