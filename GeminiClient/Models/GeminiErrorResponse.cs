using System.Text.Json.Serialization;

namespace GeminiClient.Models;

public sealed class GeminiErrorResponse
{
    [JsonPropertyName("error")]
    public GeminiErrorBody? Error { get; set; }
}

public sealed class GeminiErrorBody
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("details")]
    public List<GeminiErrorDetail>? Details { get; set; }
}

public sealed class GeminiErrorDetail
{
    [JsonPropertyName("@type")]
    public string? Type { get; set; }

    [JsonPropertyName("retryDelay")]
    public string? RetryDelay { get; set; }
}
