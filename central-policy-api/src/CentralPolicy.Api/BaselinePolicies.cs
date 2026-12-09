using System.Text.Json;

public sealed class BaselinePolicyStore(string directory)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<BaselinePolicyDocument?> TryLoadAsync(
        string targetFqdn,
        CancellationToken cancellationToken)
    {
        var normalizedFqdn = NormalizeFqdn(targetFqdn);
        if (normalizedFqdn is null)
        {
            return null;
        }

        var path = Path.Combine(directory, $"{normalizedFqdn}.json");
        if (!File.Exists(path))
        {
            return null;
        }

        var content = await File.ReadAllTextAsync(path, cancellationToken);
        BaselinePolicyDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<BaselinePolicyDocument>(
                content,
                SerializerOptions);
        }
        catch (JsonException exception)
        {
            throw new BaselinePolicyLoadException(path, "The baseline file is not valid JSON.", exception);
        }

        if (document is null)
        {
            throw new BaselinePolicyLoadException(path, "The baseline file is empty.");
        }

        Validate(document, normalizedFqdn, path);
        return document;
    }

    public static string? NormalizeFqdn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalized.Length > 255 ||
            normalized.Contains("..", StringComparison.Ordinal) ||
            normalized.Any(character => char.IsWhiteSpace(character) ||
                Path.GetInvalidFileNameChars().Contains(character)) ||
            normalized.Contains("/", StringComparison.Ordinal) ||
            normalized.Contains("\\", StringComparison.Ordinal))
        {
            return null;
        }

        return normalized;
    }

    private static void Validate(
        BaselinePolicyDocument document,
        string normalizedFqdn,
        string path)
    {
        if (document.SchemaVersion != "1.0")
        {
            throw new BaselinePolicyLoadException(
                path,
                $"Unsupported baseline schema version '{document.SchemaVersion}'.");
        }

        if (!string.Equals(
                NormalizeFqdn(document.TargetFqdn),
                normalizedFqdn,
                StringComparison.Ordinal))
        {
            throw new BaselinePolicyLoadException(
                path,
                "The targetFqdn does not match the baseline file name or endpoint identity.");
        }

        if (document.Revision < 1 ||
            string.IsNullOrWhiteSpace(document.EnforcementMode) ||
            document.Attributes is null ||
            document.Attributes.Count == 0)
        {
            throw new BaselinePolicyLoadException(
                path,
                "A baseline must contain a positive revision, enforcement mode, and attributes.");
        }

        foreach (var (name, attribute) in document.Attributes)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                name.Length > 200 ||
                attribute is null ||
                attribute.Type is not ("string" or "boolean" or "json"))
            {
                throw new BaselinePolicyLoadException(
                    path,
                    $"Attribute '{name}' has an invalid name, type, or value.");
            }

            if (attribute.Type == "string" &&
                attribute.Value.ValueKind != JsonValueKind.String)
            {
                throw new BaselinePolicyLoadException(
                    path,
                    $"Attribute '{name}' must contain a JSON string value.");
            }

            if (attribute.Type == "boolean" &&
                attribute.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new BaselinePolicyLoadException(
                    path,
                    $"Attribute '{name}' must contain a JSON boolean value.");
            }
        }
    }
}

public sealed record BaselinePolicyDocument(
    string SchemaVersion,
    string TargetFqdn,
    int Revision,
    string? Description,
    string EnforcementMode,
    IReadOnlyDictionary<string, BaselineAttributeDocument> Attributes)
{
    public IReadOnlyList<BaselineExpectedAttribute> ExpectedAttributes =>
        Attributes
            .Select(item => new BaselineExpectedAttribute(
                item.Key,
                item.Value.Value.GetRawText(),
                item.Value.Type))
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ToArray();
}

public sealed record BaselineAttributeDocument(string Type, JsonElement Value);
public sealed record BaselineExpectedAttribute(
    string Name,
    string ExpectedValueJson,
    string ValueType);

public sealed class BaselinePolicyLoadException : InvalidOperationException
{
    public BaselinePolicyLoadException(string path, string message, Exception? innerException = null)
        : base($"{message} Path: {path}", innerException)
    {
    }
}
