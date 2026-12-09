using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public sealed record AllowedWindowsService(
    string AttributePrefix,
    string ServiceName);

public sealed record RemediationOptions(
    IReadOnlyList<AllowedWindowsService> AllowedServices);

public static class RemediationValidation
{
    public static readonly IReadOnlySet<string> AllowedStatusValues =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Running", "Stopped" };

    public static readonly IReadOnlySet<string> AllowedStartupTypeValues =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Automatic",
            "Automatic (Delayed Start)",
            "Manual",
            "Disabled"
        };

    public static bool TryGetServiceAttribute(
        string attributeName,
        RemediationOptions options,
        out AllowedWindowsService service,
        out string attribute)
    {
        service = null!;
        attribute = string.Empty;
        var separator = attributeName.LastIndexOf('.');
        if (separator <= 0 || separator == attributeName.Length - 1)
        {
            return false;
        }

        var prefix = attributeName[..separator];
        attribute = attributeName[(separator + 1)..];
        if (attribute is not ("Status" or "StartupType"))
        {
            return false;
        }

        service = options.AllowedServices.FirstOrDefault(item =>
            string.Equals(item.AttributePrefix, prefix, StringComparison.OrdinalIgnoreCase))!;
        return service is not null;
    }

    public static bool IsAllowedValue(string attribute, string value) =>
        attribute switch
        {
            "Status" => AllowedStatusValues.Contains(value),
            "StartupType" => AllowedStartupTypeValues.Contains(value),
            _ => false
        };

    public static string? ReadStringJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class RemediationService(
    PolicyDbContext db,
    AttributePolicyService policies,
    RemediationOptions options)
{
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromMinutes(30);

    public async Task<IReadOnlyList<RemediationDriftResponse>> GetDriftOverviewAsync(
        CancellationToken cancellationToken)
    {
        var endpoints = await db.Endpoints
            .AsNoTracking()
            .OrderBy(item => item.ComputerName)
            .Select(item => item.ComputerName)
            .ToArrayAsync(cancellationToken);
        var results = new List<RemediationDriftResponse>();

        foreach (var computerName in endpoints)
        {
            var drift = await policies.GetEndpointDriftAsync(computerName, cancellationToken);
            if (drift is null)
            {
                continue;
            }

            results.AddRange(drift.Attributes
                .Where(item => item.State == "Drift" && item.CanRemediate)
                .Select(item => new RemediationDriftResponse(
                    drift.ComputerName,
                    drift.PolicyName,
                    item.AttributeName,
                    item.ObservedValue,
                    item.ExpectedValue,
                    item.ActiveRemediation)));
        }

        return results;
    }

    public async Task ReconcileStaleClaimsAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var staleClaimIds = await db.RemediationCommands
            .AsNoTracking()
            .Where(item =>
                item.Status == RemediationCommandStatus.Claimed &&
                item.ClaimedAtUtc != null &&
                item.ClaimedAtUtc < now.Subtract(ClaimTimeout) &&
                item.ExpiresAtUtc > now)
            .OrderBy(item => item.Id)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        if (staleClaimIds.Length == 0)
        {
            return;
        }

        const string message =
            "The endpoint claimed the remediation but did not report a result before the claim timeout.";
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var commandId in staleClaimIds)
        {
            var updated = await db.RemediationCommands
                .Where(item =>
                    item.Id == commandId &&
                    item.Status == RemediationCommandStatus.Claimed &&
                    item.ClaimedAtUtc != null &&
                    item.ClaimedAtUtc < now.Subtract(ClaimTimeout) &&
                    item.ExpiresAtUtc > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, RemediationCommandStatus.Failed)
                    .SetProperty(item => item.CompletedAtUtc, now)
                    .SetProperty(item => item.ResultMessage, message),
                    cancellationToken);
            if (updated == 0)
            {
                continue;
            }

            db.RemediationCommandAuditEvents.Add(new RemediationCommandAuditEvent
            {
                Id = Guid.NewGuid(),
                CommandId = commandId,
                EventType = "Failed",
                Actor = "CentralPolicyApi",
                OccurredAtUtc = now,
                Detail = message
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<RemediationApprovalResponse> ApproveAsync(
        string computerName,
        ApproveRemediationRequest request,
        string approvedBy,
        CancellationToken cancellationToken)
    {
        await ReconcileStaleClaimsAsync(cancellationToken);
        if (!RemediationValidation.TryGetServiceAttribute(
                request.AttributeName,
                options,
                out var service,
                out var attribute))
        {
            throw new RemediationValidationException(
                "Only configured Windows service Status and StartupType attributes can be remediated.");
        }

        var drift = await policies.GetEndpointDriftAsync(computerName, cancellationToken);
        var driftItem = drift?.Attributes.SingleOrDefault(item =>
            string.Equals(item.AttributeName, request.AttributeName, StringComparison.OrdinalIgnoreCase));
        if (drift is null || driftItem is null || driftItem.State != "Drift")
        {
            throw new RemediationValidationException(
                "The requested service attribute is not currently drifted.");
        }

        var desiredValue = RemediationValidation.ReadStringJson(driftItem.ExpectedValue);
        var observedValue = RemediationValidation.ReadStringJson(driftItem.ObservedValue);
        if (desiredValue is null ||
            observedValue is null ||
            !RemediationValidation.IsAllowedValue(attribute, desiredValue))
        {
            throw new RemediationValidationException(
                "The baseline value is not an allowed Windows service value.");
        }

        if (!string.Equals(
                service.AttributePrefix,
                request.AttributeName[..request.AttributeName.LastIndexOf('.')].Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new RemediationValidationException("The service attribute is not configured.");
        }

        var endpoint = await db.Endpoints.SingleOrDefaultAsync(
            item => item.ComputerName == computerName,
            cancellationToken);
        if (endpoint is null)
        {
            throw new RemediationValidationException("The endpoint was not found.");
        }

        var hasActiveCommand = await db.RemediationCommands.AnyAsync(
            item => item.EndpointId == endpoint.Id &&
                item.AttributeName == request.AttributeName &&
                (item.Status == RemediationCommandStatus.Pending ||
                 item.Status == RemediationCommandStatus.Claimed) &&
                item.ExpiresAtUtc > DateTime.UtcNow,
            cancellationToken);
        if (hasActiveCommand)
        {
            throw new RemediationValidationException(
                "An active one-time remediation command already exists for this attribute.");
        }

        var now = DateTime.UtcNow;
        var command = new RemediationCommand
        {
            Id = Guid.NewGuid(),
            EndpointId = endpoint.Id,
            ServiceName = service.ServiceName,
            AttributeName = request.AttributeName,
            ExpectedObservedValueJson = driftItem.ObservedValue!,
            DesiredValueJson = driftItem.ExpectedValue,
            BaselineReference = drift.PolicyName!,
            Status = RemediationCommandStatus.Pending,
            ApprovedBy = approvedBy,
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            EstimatedExecutionAtUtc = now.AddMinutes(15),
            ExpiresAtUtc = now.AddHours(24)
        };
        db.RemediationCommands.Add(command);
        db.RemediationCommandAuditEvents.Add(new RemediationCommandAuditEvent
        {
            Id = Guid.NewGuid(),
            CommandId = command.Id,
            EventType = "Approved",
            Actor = approvedBy,
            OccurredAtUtc = now,
            Detail = $"Approved {request.AttributeName} from {observedValue} to {desiredValue}."
        });
        await db.SaveChangesAsync(cancellationToken);

        return new RemediationApprovalResponse(
            command.Id,
            endpoint.ComputerName,
            command.AttributeName,
            desiredValue,
            command.Status,
            command.ExpiresAtUtc,
            command.EstimatedExecutionAtUtc);
    }

    public async Task<RemediationPullResponse> PullAsync(
        RemediationPullRequest request,
        CancellationToken cancellationToken)
    {
        var endpoint = await db.Endpoints.SingleOrDefaultAsync(
            item => item.ComputerName == request.ComputerName,
            cancellationToken);
        if (endpoint is null ||
            (!string.IsNullOrWhiteSpace(request.FullyQualifiedDomainName) &&
             !string.Equals(
                 endpoint.FullyQualifiedDomainName,
                 request.FullyQualifiedDomainName.Trim().TrimEnd('.'),
                 StringComparison.OrdinalIgnoreCase)))
        {
            return new RemediationPullResponse(null);
        }

        var now = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var command = await db.RemediationCommands
            .Where(item =>
                item.EndpointId == endpoint.Id &&
                item.Status == RemediationCommandStatus.Pending &&
                item.ExpiresAtUtc > now)
            .OrderBy(item => item.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (command is null)
        {
            return new RemediationPullResponse(null);
        }

        command.Status = RemediationCommandStatus.Claimed;
        command.ClaimedAtUtc = now;
        db.RemediationCommandAuditEvents.Add(new RemediationCommandAuditEvent
        {
            Id = Guid.NewGuid(),
            CommandId = command.Id,
            EventType = "Claimed",
            Actor = endpoint.ComputerName,
            OccurredAtUtc = now,
            Detail = "Command pulled by the endpoint agent."
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RemediationPullResponse(new RemediationCommandResponse(
            command.Id,
            endpoint.ComputerName,
            endpoint.FullyQualifiedDomainName ?? endpoint.ComputerName,
            command.ServiceName,
            command.AttributeName,
            RemediationValidation.ReadStringJson(command.ExpectedObservedValueJson)!,
            RemediationValidation.ReadStringJson(command.DesiredValueJson)!,
            command.BaselineReference,
            command.ExpiresAtUtc));
    }

    public async Task CompleteAsync(
        Guid commandId,
        RemediationResultRequest request,
        CancellationToken cancellationToken)
    {
        var command = await db.RemediationCommands
            .Include(item => item.Endpoint)
            .SingleOrDefaultAsync(item => item.Id == commandId, cancellationToken);
        if (command is null)
        {
            throw new RemediationValidationException("The remediation command was not found.");
        }

        if (command.Status != RemediationCommandStatus.Claimed ||
            !string.Equals(command.Endpoint.ComputerName, request.ComputerName, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(request.FullyQualifiedDomainName) &&
             !string.Equals(
                 command.Endpoint.FullyQualifiedDomainName,
                 request.FullyQualifiedDomainName.Trim().TrimEnd('.'),
                 StringComparison.OrdinalIgnoreCase)))
        {
            throw new RemediationValidationException("The command is not claimed by this endpoint.");
        }

        if (request.ObservedStatus is not null &&
            !RemediationValidation.AllowedStatusValues.Contains(request.ObservedStatus))
        {
            throw new RemediationValidationException("The reported service status is not allowed.");
        }

        if (request.ObservedStartupType is not null &&
            !RemediationValidation.AllowedStartupTypeValues.Contains(request.ObservedStartupType))
        {
            throw new RemediationValidationException("The reported startup type is not allowed.");
        }

        if (request.Success)
        {
            var attribute = command.AttributeName[(command.AttributeName.LastIndexOf('.') + 1)..];
            var reportedValue = attribute == "Status"
                ? request.ObservedStatus
                : request.ObservedStartupType;
            var desiredValue = RemediationValidation.ReadStringJson(command.DesiredValueJson);
            if (desiredValue is null ||
                !string.Equals(reportedValue, desiredValue, StringComparison.OrdinalIgnoreCase))
            {
                throw new RemediationValidationException(
                    "A successful remediation result must report the desired verified value.");
            }
        }

        var now = DateTime.UtcNow;
        command.Status = request.Success
            ? RemediationCommandStatus.Succeeded
            : RemediationCommandStatus.Failed;
        command.CompletedAtUtc = now;
        command.ResultMessage = request.Message?.Trim();
        command.ResultObservedStatus = request.ObservedStatus?.Trim();
        command.ResultObservedStartupType = request.ObservedStartupType?.Trim();
        db.RemediationCommandAuditEvents.Add(new RemediationCommandAuditEvent
        {
            Id = Guid.NewGuid(),
            CommandId = command.Id,
            EventType = request.Success ? "Succeeded" : "Failed",
            Actor = command.Endpoint.ComputerName,
            OccurredAtUtc = now,
            Detail = command.ResultMessage ?? "The endpoint reported no message."
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RemediationValidationException(
                "The remediation command status changed before the result was recorded.");
        }
    }
}

public sealed class RemediationReconciliationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<RemediationReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RemediationService>()
                    .ReconcileStaleClaimsAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is DbException or DbUpdateException or TimeoutException)
            {
                logger.LogError(exception, "Stale remediation claim reconciliation failed.");
            }
        }
    }
}

public static class RemediationCommandStatus
{
    public const string Pending = "Pending";
    public const string Claimed = "Claimed";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}

public sealed record ApproveRemediationRequest(string AttributeName);
public sealed record RemediationPullRequest(
    string ComputerName,
    string? FullyQualifiedDomainName);
public sealed record RemediationResultRequest(
    string ComputerName,
    string? FullyQualifiedDomainName,
    bool Success,
    string? Message,
    string? ObservedStatus,
    string? ObservedStartupType);
public sealed record RemediationApprovalResponse(
    Guid CommandId,
    string ComputerName,
    string AttributeName,
    string DesiredValue,
    string Status,
    DateTime ExpiresAtUtc,
    DateTime EstimatedExecutionAtUtc);
public sealed record RemediationDriftResponse(
    string ComputerName,
    string? PolicyName,
    string AttributeName,
    string? ObservedValue,
    string ExpectedValue,
    ActiveRemediationInfo? ActiveRemediation);
public sealed record RemediationPullResponse(RemediationCommandResponse? Command);
public sealed record RemediationCommandResponse(
    Guid CommandId,
    string ComputerName,
    string FullyQualifiedDomainName,
    string ServiceName,
    string AttributeName,
    string ExpectedObservedValue,
    string DesiredValue,
    string BaselineReference,
    DateTime ExpiresAtUtc);

public sealed class RemediationCommand
{
    public Guid Id { get; set; }
    public Guid EndpointId { get; set; }
    [MaxLength(255)] public required string ServiceName { get; set; }
    [MaxLength(200)] public required string AttributeName { get; set; }
    public required string ExpectedObservedValueJson { get; set; }
    public required string DesiredValueJson { get; set; }
    [MaxLength(300)] public required string BaselineReference { get; set; }
    [MaxLength(20)] public required string Status { get; set; }
    [MaxLength(255)] public required string ApprovedBy { get; set; }
    public DateTime ApprovedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime EstimatedExecutionAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? ClaimedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    [MaxLength(1_000)] public string? ResultMessage { get; set; }
    [MaxLength(50)] public string? ResultObservedStatus { get; set; }
    [MaxLength(100)] public string? ResultObservedStartupType { get; set; }
    public Endpoint Endpoint { get; set; } = null!;
    public ICollection<RemediationCommandAuditEvent> AuditEvents { get; set; } = [];
}

public sealed class RemediationCommandAuditEvent
{
    public Guid Id { get; set; }
    public Guid CommandId { get; set; }
    [MaxLength(30)] public required string EventType { get; set; }
    [MaxLength(255)] public required string Actor { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    [MaxLength(1_000)] public required string Detail { get; set; }
    public RemediationCommand Command { get; set; } = null!;
}

public sealed class RemediationValidationException(string message) : InvalidOperationException(message);
