using System.Text.Json.Serialization;
using GeminiClient.Models;

namespace GeminiClient;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GeminiRequest))]
[JsonSerializable(typeof(GeminiResponse))]
[JsonSerializable(typeof(Content))]
[JsonSerializable(typeof(Part))]
[JsonSerializable(typeof(Candidate))]
[JsonSerializable(typeof(SafetyRating))]
[JsonSerializable(typeof(PromptFeedback))]
[JsonSerializable(typeof(UsageMetadata))]
[JsonSerializable(typeof(GeminiErrorResponse))]
[JsonSerializable(typeof(GeminiErrorBody))]
[JsonSerializable(typeof(GeminiErrorDetail))]
[JsonSerializable(typeof(ModelsListResponse))]
[JsonSerializable(typeof(GeminiModel))]
[JsonSerializable(typeof(List<GeminiModel>))]
[JsonSerializable(typeof(List<Content>))]
[JsonSerializable(typeof(List<Part>))]
[JsonSerializable(typeof(List<Candidate>))]
[JsonSerializable(typeof(List<SafetyRating>))]
[JsonSerializable(typeof(List<GeminiErrorDetail>))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class GeminiJsonContext : JsonSerializerContext
{
}
