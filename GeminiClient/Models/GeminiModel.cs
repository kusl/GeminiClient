using System.Text.Json.Serialization;

namespace GeminiClient.Models;

public sealed class GeminiModel
{
    public const string NamePrefix = "models/";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("inputTokenLimit")]
    public int? InputTokenLimit { get; set; }

    [JsonPropertyName("outputTokenLimit")]
    public int? OutputTokenLimit { get; set; }

    [JsonPropertyName("supportedGenerationMethods")]
    public List<string>? SupportedGenerationMethods { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("topP")]
    public double? TopP { get; set; }

    [JsonPropertyName("topK")]
    public int? TopK { get; set; }

    public string GetModelIdentifier() => NormalizeIdentifier(Name);

    public static string NormalizeIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        string trimmed = name.Trim();
        return trimmed.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[NamePrefix.Length..]
            : trimmed;
    }
}

public sealed class ModelsListResponse
{
    [JsonPropertyName("models")]
    public List<GeminiModel>? Models { get; set; }
}
