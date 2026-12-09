using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

public static class DashboardRoles
{
    public const string Admin = "Admin";
    public const string User = "User";

    public static bool IsValid(string? role) => role is Admin or User;
}

public static class DashboardAccessModes
{
    public const string LegacyAllowlist = "LegacyAllowlist";
    public const string SqlRoles = "SqlRoles";
}

public sealed record DashboardAccessOptions(
    string Mode,
    IReadOnlySet<string> LegacyAllowedUsers)
{
    public bool UsesSqlRoles => Mode == DashboardAccessModes.SqlRoles;
}

public sealed record DashboardActor(string Sid, string UserName);
public sealed record DashboardAccount(string Sid, string UserName);
public sealed record DashboardGrant(
    string UserName,
    string? Sid,
    string Role,
    bool CanManageAccess,
    bool RequiresAntiforgery);

public sealed record DashboardAssignmentResponse(
    Guid Id,
    string Sid,
    string UserName,
    string Role,
    DateTime UpdatedAtUtc,
    string UpdatedBy);

public sealed record CreateDashboardAssignmentRequest(string? UserName, string? Role);
public sealed record ChangeDashboardRoleRequest(string? Role);
public sealed record DashboardAntiforgeryResponse(string RequestToken);

public interface IDashboardIdentityResolver
{
    DashboardActor? GetCurrent(ClaimsPrincipal principal);
    DashboardAccount ResolveAccount(string? userName);
}

public sealed class WindowsDashboardIdentityResolver : IDashboardIdentityResolver
{
    public DashboardActor? GetCurrent(ClaimsPrincipal principal)
    {
        var identity = principal.Identity;
        if (identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(identity.Name) ||
            identity.Name.Length > 255)
        {
            return null;
        }

        string? sid = null;
        if (OperatingSystem.IsWindows() && identity is WindowsIdentity windowsIdentity)
        {
            sid = windowsIdentity.User?.Value;
        }

        sid ??= principal.FindFirst(ClaimTypes.PrimarySid)?.Value;
        return IsValidSid(sid)
            ? new DashboardActor(sid!.ToUpperInvariant(), identity.Name)
            : null;
    }

    public DashboardAccount ResolveAccount(string? userName)
    {
        var trimmed = userName?.Trim();
        var separator = trimmed?.IndexOf('\\') ?? -1;
        if (string.IsNullOrWhiteSpace(trimmed) ||
            trimmed.Length > 255 ||
            separator <= 0 ||
            separator != trimmed.LastIndexOf('\\') ||
            separator == trimmed.Length - 1 ||
            trimmed.Any(char.IsControl) ||
            trimmed.Contains('/'))
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "Enter a domain user as DOMAIN\\USER.");
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new DashboardDependencyException(
                "Domain account lookup requires a Windows host.");
        }

        return ResolveWindowsAccount(trimmed, separator);
    }

    public static bool IsValidSid(string? value) =>
        value is { Length: <= 184 } &&
        Regex.IsMatch(
            value,
            @"\AS-1-[0-9]{1,15}(?:-[0-9]{1,10}){1,15}\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(50));

    [SupportedOSPlatform("windows")]
    private static DashboardAccount ResolveWindowsAccount(string userName, int separator)
    {
        uint sidLength = 0;
        uint domainLength = 0;
        LookupAccountName(null, userName, null, ref sidLength, null, ref domainLength, out _);
        var error = Marshal.GetLastWin32Error();
        if (error == 1332)
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "The domain user could not be found.");
        }

        if (error != 122 || sidLength is 0 or > 256 || domainLength is 0 or > 256)
        {
            throw new DashboardDependencyException(
                "Domain account lookup is unavailable.",
                new Win32Exception(error));
        }

        var sidBytes = new byte[sidLength];
        var domain = new StringBuilder((int)domainLength);
        if (!LookupAccountName(
                null,
                userName,
                sidBytes,
                ref sidLength,
                domain,
                ref domainLength,
                out var accountType))
        {
            throw new DashboardDependencyException(
                "Domain account lookup is unavailable.",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }

        var domainName = domain.ToString();
        if (accountType != SidNameUse.User ||
            string.Equals(domainName, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(domainName, "NT AUTHORITY", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(domainName, "BUILTIN", StringComparison.OrdinalIgnoreCase))
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "Only individual domain user accounts can be assigned a dashboard role.");
        }

        var sid = new SecurityIdentifier(sidBytes, 0).Value;
        var canonicalName = $"{domainName}\\{userName[(separator + 1)..]}";
        if (!IsValidSid(sid) || canonicalName.Length > 255)
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "The resolved domain identity is invalid.");
        }

        return new DashboardAccount(sid, canonicalName);
    }

    [DllImport("advapi32.dll", EntryPoint = "LookupAccountNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupAccountName(
        string? systemName,
        string accountName,
        byte[]? sid,
        ref uint sidLength,
        StringBuilder? referencedDomainName,
        ref uint referencedDomainNameLength,
        out SidNameUse use);

    private enum SidNameUse
    {
        User = 1
    }
}

public interface IDashboardAccessStore
{
    Task<string?> GetRoleAsync(string sid, CancellationToken cancellationToken);
    Task<IReadOnlyList<DashboardAssignmentResponse>> ListAsync(CancellationToken cancellationToken);
    Task<DashboardAssignmentResponse> AddAsync(
        DashboardAccount account,
        string? role,
        DashboardActor actor,
        CancellationToken cancellationToken);
    Task<DashboardAssignmentResponse> ChangeRoleAsync(
        Guid id,
        string? role,
        DashboardActor actor,
        CancellationToken cancellationToken);
    Task RemoveAsync(Guid id, DashboardActor actor, CancellationToken cancellationToken);
}

public sealed class DashboardAuthorizer(
    DashboardAccessOptions options,
    IDashboardIdentityResolver identities,
    IDashboardAccessStore store)
{
    public async Task<DashboardGrant?> GetGrantAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        if (!options.UsesSqlRoles)
        {
            return DashboardAccess.IsAllowed(principal, options.LegacyAllowedUsers)
                ? new DashboardGrant(
                    principal.Identity!.Name!,
                    null,
                    DashboardRoles.Admin,
                    false,
                    false)
                : null;
        }

        var actor = identities.GetCurrent(principal);
        if (actor is null)
        {
            return null;
        }

        var role = await store.GetRoleAsync(actor.Sid, cancellationToken);
        return DashboardRoles.IsValid(role)
            ? new DashboardGrant(
                actor.UserName,
                actor.Sid,
                role!,
                role == DashboardRoles.Admin,
                true)
            : null;
    }
}

public sealed class SqlDashboardAccessStore(PolicyDbContext db) : IDashboardAccessStore
{
    public Task<string?> GetRoleAsync(string sid, CancellationToken cancellationToken) =>
        db.DashboardAccessAssignments
            .AsNoTracking()
            .Where(item => item.Sid == sid)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DashboardAssignmentResponse>> ListAsync(
        CancellationToken cancellationToken) =>
        await db.DashboardAccessAssignments
            .AsNoTracking()
            .OrderBy(item => item.UserName)
            .Select(item => new DashboardAssignmentResponse(
                item.Id,
                item.Sid,
                item.UserName,
                item.Role,
                item.UpdatedAtUtc,
                item.UpdatedBy))
            .ToArrayAsync(cancellationToken);

    public async Task<DashboardAssignmentResponse> AddAsync(
        DashboardAccount account,
        string? role,
        DashboardActor actor,
        CancellationToken cancellationToken)
    {
        ValidateRole(role);
        if (!WindowsDashboardIdentityResolver.IsValidSid(account.Sid) ||
            string.IsNullOrWhiteSpace(account.UserName) ||
            account.UserName.Length > 255)
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "The resolved domain identity is invalid.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        await EnsureAdminAsync(actor, cancellationToken);
        if (await db.DashboardAccessAssignments.AnyAsync(
                item => item.Sid == account.Sid,
                cancellationToken))
        {
            throw new DashboardRequestException(
                StatusCodes.Status409Conflict,
                "This domain user already has dashboard access.");
        }

        var now = DateTime.UtcNow;
        var assignment = new DashboardAccessAssignment
        {
            Id = Guid.NewGuid(),
            Sid = account.Sid,
            UserName = account.UserName,
            Role = role!,
            CreatedAtUtc = now,
            CreatedBy = actor.UserName,
            UpdatedAtUtc = now,
            UpdatedBy = actor.UserName
        };
        db.DashboardAccessAssignments.Add(assignment);
        AddAudit(assignment, "Added", null, role, actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(assignment);
    }

    public async Task<DashboardAssignmentResponse> ChangeRoleAsync(
        Guid id,
        string? role,
        DashboardActor actor,
        CancellationToken cancellationToken)
    {
        ValidateRole(role);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        await EnsureAdminAsync(actor, cancellationToken);
        var assignment = await FindAssignmentAsync(id, cancellationToken);
        if (assignment.Role == role)
        {
            await transaction.CommitAsync(cancellationToken);
            return ToResponse(assignment);
        }

        await EnsureAnotherAdminAsync(assignment, role, cancellationToken);
        var previousRole = assignment.Role;
        var now = DateTime.UtcNow;
        assignment.Role = role!;
        assignment.UpdatedAtUtc = now;
        assignment.UpdatedBy = actor.UserName;
        AddAudit(assignment, "RoleChanged", previousRole, role, actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(assignment);
    }

    public async Task RemoveAsync(
        Guid id,
        DashboardActor actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        await EnsureAdminAsync(actor, cancellationToken);
        var assignment = await FindAssignmentAsync(id, cancellationToken);
        await EnsureAnotherAdminAsync(assignment, null, cancellationToken);
        AddAudit(assignment, "Removed", assignment.Role, null, actor, DateTime.UtcNow);
        db.DashboardAccessAssignments.Remove(assignment);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void ValidateRole(string? role)
    {
        if (!DashboardRoles.IsValid(role))
        {
            throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "Role must be Admin or User.");
        }
    }

    private async Task EnsureAdminAsync(DashboardActor actor, CancellationToken cancellationToken)
    {
        var role = await db.DashboardAccessAssignments
            .Where(item => item.Sid == actor.Sid)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role != DashboardRoles.Admin)
        {
            throw new DashboardRequestException(
                StatusCodes.Status403Forbidden,
                "Administrator access is required.");
        }
    }

    private async Task<DashboardAccessAssignment> FindAssignmentAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        await db.DashboardAccessAssignments.SingleOrDefaultAsync(
            item => item.Id == id,
            cancellationToken)
        ?? throw new DashboardRequestException(
            StatusCodes.Status404NotFound,
            "The dashboard access assignment was not found.");

    private async Task EnsureAnotherAdminAsync(
        DashboardAccessAssignment assignment,
        string? newRole,
        CancellationToken cancellationToken)
    {
        if (assignment.Role == DashboardRoles.Admin && newRole != DashboardRoles.Admin &&
            await db.DashboardAccessAssignments.CountAsync(
                item => item.Role == DashboardRoles.Admin,
                cancellationToken) <= 1)
        {
            throw new DashboardRequestException(
                StatusCodes.Status409Conflict,
                "The last dashboard administrator cannot be removed or demoted.");
        }
    }

    private void AddAudit(
        DashboardAccessAssignment assignment,
        string eventType,
        string? previousRole,
        string? newRole,
        DashboardActor actor,
        DateTime now) =>
        db.DashboardAccessAuditEvents.Add(new DashboardAccessAuditEvent
        {
            Id = Guid.NewGuid(),
            AssignmentId = assignment.Id,
            TargetSid = assignment.Sid,
            TargetUserName = assignment.UserName,
            EventType = eventType,
            PreviousRole = previousRole,
            NewRole = newRole,
            ActorSid = actor.Sid,
            ActorName = actor.UserName,
            OccurredAtUtc = now
        });

    private static DashboardAssignmentResponse ToResponse(DashboardAccessAssignment item) =>
        new(item.Id, item.Sid, item.UserName, item.Role, item.UpdatedAtUtc, item.UpdatedBy);
}

public sealed class DashboardAccessAssignment
{
    public Guid Id { get; set; }
    [MaxLength(184)] public required string Sid { get; set; }
    [MaxLength(255)] public required string UserName { get; set; }
    [MaxLength(10)] public required string Role { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    [MaxLength(255)] public required string CreatedBy { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    [MaxLength(255)] public required string UpdatedBy { get; set; }
}

public sealed class DashboardAccessAuditEvent
{
    public Guid Id { get; set; }
    public Guid AssignmentId { get; set; }
    [MaxLength(184)] public required string TargetSid { get; set; }
    [MaxLength(255)] public required string TargetUserName { get; set; }
    [MaxLength(20)] public required string EventType { get; set; }
    [MaxLength(10)] public string? PreviousRole { get; set; }
    [MaxLength(10)] public string? NewRole { get; set; }
    [MaxLength(184)] public string? ActorSid { get; set; }
    [MaxLength(255)] public required string ActorName { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}

public sealed class DashboardRequestException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class DashboardDependencyException(string message, Exception? innerException = null)
    : Exception(message, innerException);
