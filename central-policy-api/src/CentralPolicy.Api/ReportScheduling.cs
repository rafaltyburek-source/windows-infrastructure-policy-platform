using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

public static class ReportSchedule
{
    public const int WindowMilliseconds = 5 * 60 * 1000;

    public static string? NormalizeEndpoint(string? value) =>
        BaselinePolicyStore.NormalizeFqdn(value);

    public static int CandidateSlot(string endpoint, int probe)
    {
        if (probe < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(probe));
        }

        var input = Encoding.UTF8.GetBytes(endpoint);
        var hash = SHA256.HashData(input);
        var baseSlot = (int)(BitConverter.ToUInt32(hash, 0) % WindowMilliseconds);
        return (baseSlot + probe) % WindowMilliseconds;
    }
}

public sealed class ReportScheduleService(PolicyDbContext db)
{
    public async Task<ReportScheduleResponse> AllocateAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        var normalizedEndpoint = ReportSchedule.NormalizeEndpoint(endpoint);
        if (normalizedEndpoint is null)
        {
            throw new ReportScheduleValidationException(
                "FullyQualifiedDomainName must be a valid endpoint identity.");
        }

        var existing = await db.ReportScheduleSlots
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.FullyQualifiedDomainName == normalizedEndpoint,
                cancellationToken);
        if (existing is not null)
        {
            return new ReportScheduleResponse(
                existing.FullyQualifiedDomainName,
                existing.SlotMilliseconds,
                ReportSchedule.WindowMilliseconds,
                existing.AssignedAtUtc);
        }

        for (var probe = 0; probe < ReportSchedule.WindowMilliseconds; probe++)
        {
            var slot = ReportSchedule.CandidateSlot(normalizedEndpoint, probe);
            var assignment = new ReportScheduleSlot
            {
                FullyQualifiedDomainName = normalizedEndpoint,
                SlotMilliseconds = slot,
                AssignedAtUtc = DateTime.UtcNow
            };
            db.ReportScheduleSlots.Add(assignment);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return new ReportScheduleResponse(
                    assignment.FullyQualifiedDomainName,
                    assignment.SlotMilliseconds,
                    ReportSchedule.WindowMilliseconds,
                    assignment.AssignedAtUtc);
            }
            catch (DbUpdateException)
            {
                db.Entry(assignment).State = EntityState.Detached;
                existing = await db.ReportScheduleSlots
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        item => item.FullyQualifiedDomainName == normalizedEndpoint,
                        cancellationToken);
                if (existing is not null)
                {
                    return new ReportScheduleResponse(
                        existing.FullyQualifiedDomainName,
                        existing.SlotMilliseconds,
                        ReportSchedule.WindowMilliseconds,
                        existing.AssignedAtUtc);
                }
            }
        }

        throw new InvalidOperationException(
            "No free report schedule slot is available in the 5-minute window.");
    }
}

public sealed class ReportScheduleValidationException(string message)
    : InvalidOperationException(message);

public sealed record ReportScheduleRequest(string FullyQualifiedDomainName);
public sealed record ReportScheduleResponse(
    string FullyQualifiedDomainName,
    int SlotMilliseconds,
    int WindowMilliseconds,
    DateTime AssignedAtUtc);
