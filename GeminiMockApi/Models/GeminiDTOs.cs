namespace GeminiMockApi.Models;

public record ModelListResponse(List<GeminiModel> models);

public record GeminiModel(
    string name,
    string displayName,
    string description,
    string[] supportedGenerationMethods,
    string version = "1.0.0");

public record GeminiRequest(List<Content>? contents);

public record GeminiResponse(List<Candidate> candidates, UsageMetadata? usageMetadata = null);

public record Candidate(Content content, string? finishReason = "STOP", int index = 0);

public record UsageMetadata(int promptTokenCount, int thoughtsTokenCount, int candidatesTokenCount, int totalTokenCount);

public record Content(List<Part>? parts, string role = "model");

public record Part(string text);
