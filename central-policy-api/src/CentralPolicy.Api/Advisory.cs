using System.Text.Json;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;

public sealed record AdvisoryOptions(
    bool Enabled,
    string Endpoint,
    string ModelId,
    string ApiKey,
    int TimeoutSeconds);

public interface IAdvisoryModelClient
{
    bool IsEnabled { get; }
    string ModelId { get; }

    Task<AdvisoryReadiness> CheckReadinessAsync(
        CancellationToken cancellationToken);

    Task<AdvisoryModelOutput> AnalyzeAsync(
        AdvisoryModelInput input,
        CancellationToken cancellationToken);
}

public sealed class DisabledAdvisoryModelClient(AdvisoryOptions options)
    : IAdvisoryModelClient
{
    public bool IsEnabled => false;
    public string ModelId => options.ModelId;

    public Task<AdvisoryReadiness> CheckReadinessAsync(
        CancellationToken cancellationToken) =>
        Task.FromResult(new AdvisoryReadiness(false, "disabled"));

    public Task<AdvisoryModelOutput> AnalyzeAsync(
        AdvisoryModelInput input,
        CancellationToken cancellationToken) =>
        throw new AdvisoryUnavailableException(
            "The advisory model is not configured or enabled.");
}

public sealed class SemanticKernelAdvisoryModelClient(
    Kernel kernel,
    AdvisoryOptions options,
    IHttpClientFactory httpClientFactory,
    ILogger<SemanticKernelAdvisoryModelClient> logger)
    : IAdvisoryModelClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public bool IsEnabled => true;
    public string ModelId => options.ModelId;

    public async Task<AdvisoryReadiness> CheckReadinessAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient("AdvisoryReadiness");
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{options.Endpoint.TrimEnd('/')}/models");
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer",
                    options.ApiKey);
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            return response.IsSuccessStatusCode
                ? new AdvisoryReadiness(true, "ready")
                : new AdvisoryReadiness(
                    false,
                    $"http-{(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AdvisoryReadiness(false, "timeout");
        }
        catch (HttpRequestException)
        {
            return new AdvisoryReadiness(false, "unreachable");
        }
    }

    public async Task<AdvisoryModelOutput> AnalyzeAsync(
        AdvisoryModelInput input,
        CancellationToken cancellationToken)
    {
        var inputJson = JsonSerializer.Serialize(input);
        var prompt = """
            You are a read-only Windows configuration drift advisor.
            Analyze only the supplied JSON. Do not request credentials, network
            access, WinRM access, or command execution. Do not generate scripts.
            Return exactly one JSON object with these properties:
            diagnosis, likelyCause, riskLevel, impact, recommendation,
            validationSteps.

            riskLevel must be one of: Low, Medium, High, Critical.
            validationSteps must be an array containing 1 to 6 concise strings.
            Every other property must be a concise non-empty string.
            Write every natural-language value in Polish. Preserve technical
            names, service names, attribute names, and quoted configuration
            values exactly as provided.

            Input:
            {{$input}}
            """;
        var settings = new OpenAIPromptExecutionSettings
        {
            Temperature = 0.1,
            MaxTokens = 320,
            ResponseFormat = "json_object"
        };
        var arguments = new KernelArguments(settings)
        {
            ["input"] = inputJson
        };

        try
        {
            var result = await kernel.InvokePromptAsync(
                prompt,
                arguments,
                cancellationToken: cancellationToken);
            return ParseAndValidate(result.ToString());
        }
        catch (AdvisoryValidationException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Advisory model invocation failed for {ComputerName} {AttributeName}.",
                input.ComputerName,
                input.AttributeName);
            throw new AdvisoryUnavailableException(
                "The advisory model did not return a usable response.",
                exception);
        }
    }

    public static AdvisoryModelOutput ParseAndValidate(string content)
    {
        AdvisoryModelOutput? output;
        try
        {
            output = JsonSerializer.Deserialize<AdvisoryModelOutput>(content, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new AdvisoryValidationException(
                "The advisory model response is not valid JSON.",
                exception);
        }

        if (output is null ||
            string.IsNullOrWhiteSpace(output.Diagnosis) ||
            string.IsNullOrWhiteSpace(output.LikelyCause) ||
            string.IsNullOrWhiteSpace(output.Impact) ||
            string.IsNullOrWhiteSpace(output.Recommendation) ||
            !AdvisoryRiskLevels.All.Contains(output.RiskLevel) ||
            output.ValidationSteps is null ||
            output.ValidationSteps.Count is < 1 or > 6 ||
            output.ValidationSteps.Any(string.IsNullOrWhiteSpace))
        {
            throw new AdvisoryValidationException(
                "The advisory model response does not match the required schema.");
        }

        return output;
    }
}

public sealed class AdvisoryService(
    AttributePolicyService policies,
    IAdvisoryModelClient modelClient,
    RemediationOptions remediationOptions)
{
    public async Task<AdvisoryStatusResponse> GetStatusAsync(
        CancellationToken cancellationToken)
    {
        var readiness = await modelClient.CheckReadinessAsync(cancellationToken);
        return new(
            modelClient.IsEnabled,
            modelClient.ModelId,
            false,
            readiness.Ready,
            readiness.State);
    }

    public async Task<AdvisoryAnalysisResponse> AnalyzeAsync(
        string computerName,
        AdvisoryAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        if (!modelClient.IsEnabled)
        {
            throw new AdvisoryUnavailableException(
                "The advisory model is not configured or enabled.");
        }

        var drift = await policies.GetEndpointDriftAsync(computerName, cancellationToken)
            ?? throw new AdvisoryValidationException("The endpoint was not found.");
        var item = drift.Attributes.SingleOrDefault(attribute =>
            string.Equals(
                attribute.AttributeName,
                request.AttributeName,
                StringComparison.OrdinalIgnoreCase))
            ?? throw new AdvisoryValidationException(
                "The requested attribute is not part of the active baseline.");
        if (item.State is not ("Drift" or "Missing"))
        {
            throw new AdvisoryValidationException(
                "Advisory analysis is available only for drifted or missing attributes.");
        }

        var input = new AdvisoryModelInput(
            drift.ComputerName,
            drift.PolicyName ?? "NotConfigured",
            drift.EnforcementMode,
            item.AttributeName,
            item.State,
            item.ObservedValue,
            item.ObservedValueType,
            item.ExpectedValue,
            item.ExpectedValueType,
            item.CanRemediate,
            item.ActiveRemediation?.Status,
            item.ActiveRemediation?.ResultMessage);
        var analysis = await modelClient.AnalyzeAsync(input, cancellationToken);
        var preview = item.State == "Drift"
            ? AdvisoryPowerShellPreview.TryCreate(
                item.AttributeName,
                item.ExpectedValue,
                remediationOptions)
            : null;

        return new AdvisoryAnalysisResponse(
            DateTime.UtcNow,
            modelClient.ModelId,
            input,
            analysis,
            preview,
            false);
    }
}

public static class AdvisoryPowerShellPreview
{
    public static string? TryCreate(
        string attributeName,
        string expectedValueJson,
        RemediationOptions options)
    {
        if (!RemediationValidation.TryGetServiceAttribute(
                attributeName,
                options,
                out var service,
                out var attribute))
        {
            return null;
        }

        var desiredValue = RemediationValidation.ReadStringJson(expectedValueJson);
        if (desiredValue is null ||
            !RemediationValidation.IsAllowedValue(attribute, desiredValue))
        {
            return null;
        }

        var serviceName = service.ServiceName.Replace("'", "''", StringComparison.Ordinal);
        return attribute switch
        {
            "Status" when desiredValue == "Running" =>
                $"Start-Service -Name '{serviceName}'",
            "Status" when desiredValue == "Stopped" =>
                $"Stop-Service -Name '{serviceName}'",
            "StartupType" when desiredValue == "Automatic (Delayed Start)" =>
                $"Set-Service -Name '{serviceName}' -StartupType Automatic{Environment.NewLine}" +
                $"Set-ItemProperty -LiteralPath 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{serviceName}' " +
                "-Name DelayedAutoStart -Type DWord -Value 1",
            "StartupType" when desiredValue == "Automatic" =>
                $"Set-Service -Name '{serviceName}' -StartupType Automatic{Environment.NewLine}" +
                $"Set-ItemProperty -LiteralPath 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{serviceName}' " +
                "-Name DelayedAutoStart -Type DWord -Value 0",
            "StartupType" when desiredValue == "Manual" =>
                $"Set-Service -Name '{serviceName}' -StartupType Manual",
            "StartupType" when desiredValue == "Disabled" =>
                $"Set-Service -Name '{serviceName}' -StartupType Disabled",
            _ => null
        };
    }
}

public static class AdvisoryRiskLevels
{
    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "Low",
            "Medium",
            "High",
            "Critical"
        };
}

public sealed record AdvisoryAnalysisRequest(string AttributeName);
public sealed record AdvisoryStatusResponse(
    bool Enabled,
    string ModelId,
    bool AutomaticExecutionEnabled,
    bool Ready,
    string Readiness);
public sealed record AdvisoryReadiness(bool Ready, string State);
public sealed record AdvisoryModelInput(
    string ComputerName,
    string PolicyName,
    string EnforcementMode,
    string AttributeName,
    string State,
    string? ObservedValue,
    string? ObservedValueType,
    string ExpectedValue,
    string ExpectedValueType,
    bool CanRemediate,
    string? LatestRemediationStatus,
    string? LatestRemediationResult);
public sealed record AdvisoryModelOutput(
    string Diagnosis,
    string LikelyCause,
    string RiskLevel,
    string Impact,
    string Recommendation,
    IReadOnlyList<string> ValidationSteps);
public sealed record AdvisoryAnalysisResponse(
    DateTime GeneratedAtUtc,
    string ModelId,
    AdvisoryModelInput Input,
    AdvisoryModelOutput Analysis,
    string? PowerShellPreview,
    bool AutomaticExecutionEnabled);

public sealed class AdvisoryValidationException : InvalidOperationException
{
    public AdvisoryValidationException(string message)
        : base(message)
    {
    }

    public AdvisoryValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class AdvisoryUnavailableException : InvalidOperationException
{
    public AdvisoryUnavailableException(string message)
        : base(message)
    {
    }

    public AdvisoryUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
