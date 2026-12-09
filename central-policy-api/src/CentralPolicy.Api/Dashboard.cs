using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

public static class DashboardAccess
{
    public static IReadOnlySet<string> ParseAllowedUsers(string? value)
    {
        return (value ?? string.Empty)
            .Split([';', ',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => !item.StartsWith('<'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsAllowed(ClaimsPrincipal user, IReadOnlySet<string> allowedUsers)
    {
        return user.Identity?.IsAuthenticated == true &&
            !string.IsNullOrWhiteSpace(user.Identity.Name) &&
            allowedUsers.Contains(user.Identity.Name);
    }
}

public static class DashboardStatus
{
    public const int DefaultStaleAfterMinutes = 90;
    public const string Healthy = "healthy";
    public const string Failed = "failed";
    public const string Unreported = "unreported";

    public static int NormalizeStaleAfterMinutes(int value) => Math.Clamp(value, 30, 1_440);

    public static string Determine(
        DateTime lastSeenUtc,
        IEnumerable<string> resultStatuses,
        DateTime nowUtc,
        TimeSpan staleAfter)
    {
        if (lastSeenUtc < nowUtc.Subtract(staleAfter))
        {
            return Unreported;
        }

        return resultStatuses.Any(status => !string.Equals(status, "Pass", StringComparison.OrdinalIgnoreCase))
            ? Failed
            : Healthy;
    }
}

public sealed class DashboardService(PolicyDbContext db, AttributePolicyService attributePolicies)
{
    public async Task<DashboardOverviewResponse> GetOverviewAsync(
        int staleAfterMinutes,
        string currentUser,
        CancellationToken cancellationToken)
    {
        var normalizedStaleMinutes = DashboardStatus.NormalizeStaleAfterMinutes(staleAfterMinutes);
        var nowUtc = DateTime.UtcNow;
        var endpoints = await GetEndpointItemsAsync(
            nowUtc,
            TimeSpan.FromMinutes(normalizedStaleMinutes),
            cancellationToken);

        var startDateUtc = nowUtc.Date.AddDays(-7);
        var dailyCounts = await db.Observations
            .AsNoTracking()
            .Where(item => item.CollectedAtUtc >= startDateUtc)
            .GroupBy(item => item.CollectedAtUtc.Date)
            .Select(group => new { Date = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Date, item => item.Count, cancellationToken);

        var days = Enumerable.Range(0, 8)
            .Select(offset =>
            {
                var date = startDateUtc.AddDays(offset);
                return new DashboardDailyCount(date, dailyCounts.GetValueOrDefault(date));
            })
            .ToArray();

        return new DashboardOverviewResponse(
            nowUtc,
            normalizedStaleMinutes,
            currentUser,
            new DashboardCounts(
                endpoints.Count,
                endpoints.Count(item => item.Status == DashboardStatus.Healthy),
                endpoints.Count(item => item.Status == DashboardStatus.Failed),
                endpoints.Count(item => item.Status == DashboardStatus.Unreported)),
            days,
            endpoints);
    }

    public async Task<DashboardEndpointResponse?> GetEndpointAsync(
        string computerName,
        int historyLimit,
        CancellationToken cancellationToken)
    {
        var endpoint = await db.Endpoints
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.ComputerName == computerName,
                cancellationToken);
        if (endpoint is null)
        {
            return null;
        }

        var latest = await db.Observations
            .AsNoTracking()
            .Where(item => item.EndpointId == endpoint.Id)
            .OrderByDescending(item => item.CollectedAtUtc)
            .Select(item => new ObservationResponse(
                item.Id,
                endpoint.ComputerName,
                item.SchemaVersion,
                item.CollectedAtUtc,
                item.ReceivedAtUtc,
                item.Payload,
                item.Results
                    .OrderBy(result => result.CheckName)
                    .Select(result => new ResultResponse(
                        result.CheckName,
                        result.Status,
                        result.CheckedAtUtc,
                        result.Details))
                    .ToArray()))
            .FirstOrDefaultAsync(cancellationToken);

        var take = Math.Clamp(historyLimit, 1, 100);
        var history = await db.Observations
            .AsNoTracking()
            .Where(item => item.EndpointId == endpoint.Id)
            .OrderByDescending(item => item.CollectedAtUtc)
            .Take(take)
            .Select(item => new DashboardHistoryItem(
                item.Id,
                item.SchemaVersion,
                item.CollectedAtUtc,
                item.ReceivedAtUtc,
                item.Results.Count(result => result.Status != "Pass")))
            .ToArrayAsync(cancellationToken);

        var latestStatuses = latest?.Results.Select(item => item.Status) ?? [];
        var status = DashboardStatus.Determine(
            endpoint.LastSeenUtc,
            latestStatuses,
            DateTime.UtcNow,
            TimeSpan.FromMinutes(DashboardStatus.DefaultStaleAfterMinutes));
        var attributeDrift = await attributePolicies.GetEndpointDriftAsync(
            endpoint.ComputerName,
            cancellationToken);
        var operationalFacts = latest is null
            ? []
            : await db.ObservationAttributes
                .AsNoTracking()
                .Where(item =>
                    item.ObservationId == latest.Id &&
                    (item.AttributeName == "PendingReboot" ||
                     item.AttributeName == "MachineUpTime" ||
                     item.AttributeName == "software.google.chrome.version" ||
                     item.AttributeName == "software.notepadplusplus.version"))
                .OrderBy(item => item.AttributeName)
                .Select(item => new DashboardObservedFact(
                    item.AttributeName,
                    item.ValueJson,
                    item.ValueType))
                .ToArrayAsync(cancellationToken);

        return new DashboardEndpointResponse(
            endpoint.ComputerName,
            endpoint.OperatingSystem,
            endpoint.AgentVersion,
            endpoint.LastSeenUtc,
            status,
            latest,
            history,
            operationalFacts,
            attributeDrift);
    }

    public async Task<ObservationResponse?> GetObservationAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        return await db.Observations
            .AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new ObservationResponse(
                item.Id,
                item.Endpoint.ComputerName,
                item.SchemaVersion,
                item.CollectedAtUtc,
                item.ReceivedAtUtc,
                item.Payload,
                item.Results
                    .OrderBy(result => result.CheckName)
                    .Select(result => new ResultResponse(
                        result.CheckName,
                        result.Status,
                        result.CheckedAtUtc,
                        result.Details))
                    .ToArray()))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<DashboardEndpointItem>> GetEndpointItemsAsync(
        DateTime nowUtc,
        TimeSpan staleAfter,
        CancellationToken cancellationToken)
    {
        var endpoints = await db.Endpoints
            .AsNoTracking()
            .Select(item => new
            {
                item.Id,
                item.ComputerName,
                item.FullyQualifiedDomainName,
                item.OperatingSystem,
                item.AgentVersion,
                item.LastSeenUtc
            })
            .ToArrayAsync(cancellationToken);

        var latestTimes = db.Observations
            .AsNoTracking()
            .GroupBy(item => item.EndpointId)
            .Select(group => new
            {
                EndpointId = group.Key,
                CollectedAtUtc = group.Max(item => item.CollectedAtUtc)
            });

        var latestCandidates = await (
            from observation in db.Observations.AsNoTracking()
            join latest in latestTimes
                on new { observation.EndpointId, observation.CollectedAtUtc }
                equals new { latest.EndpointId, latest.CollectedAtUtc }
            select new
            {
                observation.Id,
                observation.EndpointId,
                observation.CollectedAtUtc,
                observation.ReceivedAtUtc
            }).ToArrayAsync(cancellationToken);

        var latestByEndpoint = latestCandidates
            .GroupBy(item => item.EndpointId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(item => item.ReceivedAtUtc).First());
        var latestIds = latestByEndpoint.Values.Select(item => item.Id).ToArray();

        var latestResults = latestIds.Length == 0
            ? []
            : await db.ObservationResults
                .AsNoTracking()
                .Where(item => latestIds.Contains(item.ObservationId))
                .Select(item => new { item.ObservationId, item.CheckName, item.Status })
                .ToArrayAsync(cancellationToken);
        var resultsByObservation = latestResults
            .GroupBy(item => item.ObservationId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var latestAttributes = latestIds.Length == 0
            ? []
            : await db.ObservationAttributes
                .AsNoTracking()
                .Where(item => latestIds.Contains(item.ObservationId))
                .Select(item => new { item.ObservationId, item.AttributeName })
                .ToArrayAsync(cancellationToken);
        var attributesByObservation = latestAttributes
            .GroupBy(item => item.ObservationId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(item => item.AttributeName)
                    .OrderBy(item => item)
                    .ToArray());

        return endpoints
            .Select(endpoint =>
            {
                latestByEndpoint.TryGetValue(endpoint.Id, out var latest);
                var results = latest is not null &&
                    resultsByObservation.TryGetValue(latest.Id, out var values)
                        ? values
                        : [];
                var attributeNames = latest is not null &&
                    attributesByObservation.TryGetValue(latest.Id, out var names)
                        ? names
                        : [];
                var failedChecks = results
                    .Where(item => !string.Equals(item.Status, "Pass", StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.CheckName)
                    .OrderBy(item => item)
                    .ToArray();
                var status = DashboardStatus.Determine(
                    endpoint.LastSeenUtc,
                    results.Select(item => item.Status),
                    nowUtc,
                    staleAfter);

                return new DashboardEndpointItem(
                    endpoint.ComputerName,
                    endpoint.FullyQualifiedDomainName ?? endpoint.ComputerName,
                    endpoint.OperatingSystem,
                    endpoint.AgentVersion,
                    endpoint.LastSeenUtc,
                    latest?.Id,
                    latest?.CollectedAtUtc,
                    latest?.ReceivedAtUtc,
                    status,
                    results.Length,
                    failedChecks.Length,
                    failedChecks,
                    attributeNames);
            })
            .OrderBy(item => item.Status switch
            {
                DashboardStatus.Failed => 0,
                DashboardStatus.Unreported => 1,
                _ => 2
            })
            .ThenBy(item => item.ComputerName)
            .ToArray();
    }
}

public sealed record DashboardOverviewResponse(
    DateTime GeneratedAtUtc,
    int StaleAfterMinutes,
    string CurrentUser,
    DashboardCounts Counts,
    IReadOnlyList<DashboardDailyCount> DailyObservations,
    IReadOnlyList<DashboardEndpointItem> Endpoints);

public sealed record DashboardCounts(int Total, int Healthy, int Failed, int Unreported);
public sealed record DashboardDailyCount(DateTime DateUtc, int Count);

public sealed record DashboardEndpointItem(
    string ComputerName,
    string FullyQualifiedDomainName,
    string? OperatingSystem,
    string? AgentVersion,
    DateTime LastSeenUtc,
    Guid? LatestObservationId,
    DateTime? LatestCollectedAtUtc,
    DateTime? LatestReceivedAtUtc,
    string Status,
    int CheckCount,
    int FailedCheckCount,
    IReadOnlyList<string> FailedChecks,
    IReadOnlyList<string> AttributeNames);

public sealed record DashboardEndpointResponse(
    string ComputerName,
    string? OperatingSystem,
    string? AgentVersion,
    DateTime LastSeenUtc,
    string Status,
    ObservationResponse? Latest,
    IReadOnlyList<DashboardHistoryItem> History,
    IReadOnlyList<DashboardObservedFact> OperationalFacts,
    AttributeDriftResponse? AttributeDrift);

public sealed record DashboardObservedFact(
    string AttributeName,
    string Value,
    string ValueType);

public sealed record DashboardHistoryItem(
    Guid Id,
    string SchemaVersion,
    DateTime CollectedAtUtc,
    DateTime ReceivedAtUtc,
    int FailedCheckCount);
