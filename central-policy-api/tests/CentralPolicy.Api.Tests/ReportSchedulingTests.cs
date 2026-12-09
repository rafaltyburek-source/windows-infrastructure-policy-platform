using Xunit;

public sealed class ReportSchedulingTests
{
    [Fact]
    public void CandidateSlotIsStableAndInsideTheWindow()
    {
        var first = ReportSchedule.CandidateSlot("server.example.com", 0);
        var second = ReportSchedule.CandidateSlot("server.example.com", 0);

        Assert.Equal(first, second);
        Assert.InRange(first, 0, ReportSchedule.WindowMilliseconds - 1);
    }

    [Fact]
    public void EndpointIdentityIsNormalizedBeforeAllocation()
    {
        Assert.Equal(
            "server.example.com",
            ReportSchedule.NormalizeEndpoint(" SERVER.EXAMPLE.COM. "));
        Assert.Null(ReportSchedule.NormalizeEndpoint("server/example.com"));
    }

    [Fact]
    public void ProbeChangesTheCandidateWhenTheInitialSlotCollides()
    {
        Assert.NotEqual(
            ReportSchedule.CandidateSlot("server.example.com", 0),
            ReportSchedule.CandidateSlot("server.example.com", 1));
    }

    [Fact]
    public void PilotIdentitiesCanReceiveDistinctSlots()
    {
        var identities = new[]
        {
            "demo-endpoint-01.example.invalid",
            "demo-endpoint-02.example.invalid",
            "demo-endpoint-03.example.invalid",
            "demo-endpoint-04.example.invalid",
            "demo-endpoint-05.example.invalid",
            "demo-endpoint-06.example.invalid",
            "demo-endpoint-07.example.invalid"
        };
        var assigned = new HashSet<int>();

        foreach (var identity in identities)
        {
            var normalized = ReportSchedule.NormalizeEndpoint(identity)!;
            var probe = 0;
            while (!assigned.Add(ReportSchedule.CandidateSlot(normalized, probe)))
            {
                probe++;
            }
        }

        Assert.Equal(identities.Length, assigned.Count);
    }
}
