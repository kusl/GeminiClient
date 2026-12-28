using System.Text.Json.Serialization;

namespace GeminiClient.Models;

public sealed class GeminiRequest
{
    [JsonPropertyName("system_instruction")]
    public Content? SystemInstruction { get; set; }

    [JsonPropertyName("contents")]
    public List<Content> Contents { get; set; } = [];
}

public sealed class Content
{
    [JsonPropertyName("role")]
    public string? Role { get; set; }

    [JsonPropertyName("parts")]
    public List<Part> Parts { get; set; } = [];
}

public sealed class Part
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("thought")]
    public bool? Thought { get; set; }
}
