using Xunit;

public sealed class AdvisoryTests
{
    private static readonly RemediationOptions Options = new(
        [new AllowedWindowsService("WinLogBeat", "winlogbeat")]);

    [Fact]
    public void ParsesValidStructuredModelResponse()
    {
        var output = SemanticKernelAdvisoryModelClient.ParseAndValidate(
            """
            {
              "diagnosis": "The startup type differs from the baseline.",
              "likelyCause": "A manual service configuration change.",
              "riskLevel": "Medium",
              "impact": "Log forwarding may not recover after restart.",
              "recommendation": "Restore the approved delayed automatic startup type.",
              "validationSteps": [
                "Read the service startup type.",
                "Confirm a new in-sync observation."
              ]
            }
            """);

        Assert.Equal("Medium", output.RiskLevel);
        Assert.Equal(2, output.ValidationSteps.Count);
    }

    [Fact]
    public void RejectsModelResponseOutsideRequiredSchema()
    {
        Assert.Throws<AdvisoryValidationException>(() =>
            SemanticKernelAdvisoryModelClient.ParseAndValidate(
                """
                {
                  "diagnosis": "Drift.",
                  "likelyCause": "Unknown.",
                  "riskLevel": "Extreme",
                  "impact": "Unknown.",
                  "recommendation": "Review.",
                  "validationSteps": []
                }
                """));
    }

    [Fact]
    public void CreatesAllowlistedDelayedStartupPreview()
    {
        var preview = AdvisoryPowerShellPreview.TryCreate(
            "WinLogBeat.StartupType",
            "\"Automatic (Delayed Start)\"",
            Options);

        Assert.NotNull(preview);
        Assert.Contains("Set-Service -Name 'winlogbeat' -StartupType Automatic", preview);
        Assert.Contains("DelayedAutoStart", preview);
    }

    [Fact]
    public void DoesNotCreatePreviewForUnknownAttribute()
    {
        var preview = AdvisoryPowerShellPreview.TryCreate(
            "Registry.ArbitraryValue",
            "\"Enabled\"",
            Options);

        Assert.Null(preview);
    }
}
