using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public sealed class FirewallInventoryService(PolicyDbContext db)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<FirewallInventoryResponse?> GetAsync(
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

        var result = await db.ObservationResults
            .AsNoTracking()
            .Where(item =>
                item.Observation.EndpointId == endpoint.Id &&
                item.CheckName == "FirewallRules")
            .OrderByDescending(item => item.CheckedAtUtc)
            .Select(item => new
            {
                item.Status,
                item.Details,
                CollectedAtUtc = item.Observation.CollectedAtUtc,
                ObservationId = item.ObservationId
            })
            .FirstOrDefaultAsync(cancellationToken);
        var baseline = await GetLatestBaselineAsync(endpoint.Id, cancellationToken);
        if (result is null)
        {
            return new FirewallInventoryResponse(
                endpoint.ComputerName,
                null,
                "unreported",
                0,
                [],
                ToResponse(baseline));
        }

        var rules = ParseRules(result.Details);
        return new FirewallInventoryResponse(
            endpoint.ComputerName,
            result.CollectedAtUtc,
            result.Status,
            rules.Count,
            rules,
            ToResponse(baseline));
    }

    public async Task<FirewallBaselineResponse> CaptureAsync(
        string computerName,
        CancellationToken cancellationToken)
    {
        var endpoint = await db.Endpoints
            .SingleOrDefaultAsync(item => item.ComputerName == computerName, cancellationToken)
            ?? throw new FirewallInventoryValidationException("Endpoint does not exist.");
        var result = await db.ObservationResults
            .Where(item =>
                item.Observation.EndpointId == endpoint.Id &&
                item.CheckName == "FirewallRules")
            .OrderByDescending(item => item.CheckedAtUtc)
            .Select(item => new
            {
                item.Details,
                item.ObservationId
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new FirewallInventoryValidationException(
                "The endpoint has no FirewallRules observation.");
        if (!ContainsRuleInventory(result.Details))
        {
            throw new FirewallInventoryValidationException(
                "The latest FirewallRules observation does not contain the inventory payload. Deploy agent 0.1.19 first.");
        }
        var rules = ParseRules(result.Details);
        var revision = await db.FirewallBaselines
            .Where(item => item.EndpointId == endpoint.Id)
            .Select(item => (int?)item.Revision)
            .MaxAsync(cancellationToken) ?? 0;
        var baseline = new FirewallBaseline
        {
            Id = Guid.NewGuid(),
            EndpointId = endpoint.Id,
            Revision = revision + 1,
            Status = FirewallBaselineStatus.PendingApproval,
            CapturedAtUtc = DateTime.UtcNow,
            SourceObservationId = result.ObservationId,
            RuleCount = rules.Count,
            RulesJson = JsonSerializer.Serialize(rules)
        };
        db.FirewallBaselines.Add(baseline);
        await db.SaveChangesAsync(cancellationToken);
        return ToRequiredResponse(baseline);
    }

    public async Task<FirewallBaselineResponse?> ApproveAsync(
        string computerName,
        Guid baselineId,
        string approvedBy,
        CancellationToken cancellationToken)
    {
        var baseline = await db.FirewallBaselines
            .Include(item => item.Endpoint)
            .SingleOrDefaultAsync(
                item => item.Id == baselineId && item.Endpoint.ComputerName == computerName,
                cancellationToken);
        if (baseline is null)
        {
            return null;
        }

        if (baseline.Status != FirewallBaselineStatus.PendingApproval)
        {
            throw new FirewallInventoryValidationException(
                "Only a baseline pending approval can be approved.");
        }

        baseline.Status = FirewallBaselineStatus.Approved;
        baseline.ApprovedAtUtc = DateTime.UtcNow;
        baseline.ApprovedBy = approvedBy;
        await db.SaveChangesAsync(cancellationToken);
        return ToRequiredResponse(baseline);
    }

    private async Task<FirewallBaseline?> GetLatestBaselineAsync(
        Guid endpointId,
        CancellationToken cancellationToken)
    {
        return await db.FirewallBaselines
            .AsNoTracking()
            .Where(item => item.EndpointId == endpointId)
            .OrderByDescending(item => item.Revision)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static IReadOnlyList<FirewallRuleResponse> ParseRules(string details)
    {
        using var document = JsonDocument.Parse(details);
        if (!document.RootElement.TryGetProperty("EnabledInboundRules", out var rules))
        {
            return [];
        }

        return JsonSerializer.Deserialize<IReadOnlyList<FirewallRuleResponse>>(
                   rules.GetRawText(),
                   SerializerOptions) ??
               [];
    }

    private static bool ContainsRuleInventory(string details)
    {
        using var document = JsonDocument.Parse(details);
        return document.RootElement.TryGetProperty("EnabledInboundRules", out _);
    }

    private static FirewallBaselineResponse? ToResponse(FirewallBaseline? baseline)
    {
        return baseline is null
            ? null
            : new FirewallBaselineResponse(
                baseline.Id,
                baseline.Revision,
                baseline.Status,
                baseline.CapturedAtUtc,
                baseline.ApprovedAtUtc,
                baseline.ApprovedBy,
                baseline.SourceObservationId,
                baseline.RuleCount);
    }

    private static FirewallBaselineResponse ToRequiredResponse(FirewallBaseline baseline) =>
        ToResponse(baseline)!;
}

public static class FirewallBaselineStatus
{
    public const string PendingApproval = "PendingApproval";
    public const string Approved = "Approved";
}

public sealed class FirewallBaseline
{
    public Guid Id { get; set; }
    public Guid EndpointId { get; set; }
    public int Revision { get; set; }
    public required string Status { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    [System.ComponentModel.DataAnnotations.MaxLength(255)]
    public string? ApprovedBy { get; set; }
    public Guid SourceObservationId { get; set; }
    public int RuleCount { get; set; }
    public required string RulesJson { get; set; }
    public Endpoint Endpoint { get; set; } = null!;
}

public sealed record FirewallRuleResponse(
    string RuleKey,
    string Name,
    string DisplayName,
    string? Group,
    string Direction,
    string Action,
    string Profile,
    string? PolicyStoreSource,
    IReadOnlyList<string> Protocol,
    IReadOnlyList<string> LocalPort,
    IReadOnlyList<string> RemotePort,
    IReadOnlyList<string> LocalAddress,
    IReadOnlyList<string> RemoteAddress,
    IReadOnlyList<string> Program,
    IReadOnlyList<string> Service);

public sealed record FirewallInventoryResponse(
    string ComputerName,
    DateTime? CollectedAtUtc,
    string Status,
    int RuleCount,
    IReadOnlyList<FirewallRuleResponse> Rules,
    FirewallBaselineResponse? Baseline);

public sealed record FirewallBaselineResponse(
    Guid Id,
    int Revision,
    string Status,
    DateTime CapturedAtUtc,
    DateTime? ApprovedAtUtc,
    string? ApprovedBy,
    Guid SourceObservationId,
    int RuleCount);

public sealed class FirewallInventoryValidationException(string message)
    : InvalidOperationException(message);
