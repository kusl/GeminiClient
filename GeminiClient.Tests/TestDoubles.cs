using System.Net;
using System.Text;
using GeminiClient;
using GeminiClient.Models;

namespace GeminiClient.Tests;

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;
    private int _calls;

    public StubHttpMessageHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        _responder = responder;

    public int CallCount => _calls;

    public List<Uri?> RequestUris { get; } = [];

    public List<string> RequestBodies { get; } = [];

    public static StubHttpMessageHandler Always(HttpStatusCode status, string body) =>
        new((_, _, _) => Task.FromResult(Json(status, body)));

    public static StubHttpMessageHandler Sequence(params Func<HttpResponseMessage>[] responses) =>
        new((index, _, _) => Task.FromResult(responses[Math.Min(index, responses.Length - 1)]()));

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Sse(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        int index = _calls++;
        RequestUris.Add(request.RequestUri);
        RequestBodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
        return await _responder(index, request, cancellationToken);
    }
}

internal sealed class FixedEnvironmentContext : IEnvironmentContextService
{
    public const string InstructionText = "TEST-ENVIRONMENT-CONTEXT";

    public int CallCount { get; private set; }

    public string? LastModel { get; private set; }

    public ContextSections Sections { get; set; } = ContextSections.Default;

    public Content? GetSystemInstruction(string modelName)
    {
        CallCount++;
        LastModel = modelName;
        return Sections == ContextSections.None
            ? null
            : new Content { Role = null, Parts = [new Part { Text = InstructionText }] };
    }
}

internal sealed class StubModelService : IModelService
{
    public int ListCalls { get; private set; }

    public List<GeminiModel> Models { get; init; } = [];

    public Task<IReadOnlyList<GeminiModel>> GetAvailableModelsAsync(CancellationToken cancellationToken = default)
    {
        ListCalls++;
        return Task.FromResult<IReadOnlyList<GeminiModel>>(Models.AsReadOnly());
    }

    public Task<IReadOnlyList<GeminiModel>> GetModelsByCapabilityAsync(
        ModelCapability capability,
        CancellationToken cancellationToken = default)
    {
        ListCalls++;
        string method = GeminiModelRanking.MethodFor(capability);
        return Task.FromResult<IReadOnlyList<GeminiModel>>(
            Models
                .Where(m => m.SupportedGenerationMethods?.Contains(method, StringComparer.OrdinalIgnoreCase) == true)
                .ToList()
                .AsReadOnly());
    }

    public Task<GeminiModel?> GetModelAsync(string modelName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Models.FirstOrDefault(m =>
            string.Equals(m.GetModelIdentifier(), GeminiModel.NormalizeIdentifier(modelName), StringComparison.OrdinalIgnoreCase)));

    public Task<GeminiModel?> GetRecommendedModelAsync(
        ModelSelectionCriteria? criteria = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(GeminiModelRanking.Recommend(Models, criteria));
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "geminiclient-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

internal static class Responses
{
    public const string BlockedPrompt =
        """{"promptFeedback":{"blockReason":"SAFETY","safetyRatings":[]}}""";

    public const string RateLimited =
        """
        {"error":{"code":429,"message":"Resource has been exhausted. Please retry in 42.4s.","status":"RESOURCE_EXHAUSTED",
        "details":[{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"42s"}]}}
        """;

    public const string QuotaZero =
        """{"error":{"code":429,"message":"You exceeded your current quota. limit: 0.","status":"RESOURCE_EXHAUSTED"}}""";

    public const string Overloaded =
        """{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}""";

    public const string BadRequest =
        """{"error":{"code":400,"message":"Request contains an invalid argument.","status":"INVALID_ARGUMENT"}}""";

    public const string NotFound =
        """{"error":{"code":404,"message":"Model not found.","status":"NOT_FOUND"}}""";

    public static string Text(string text, string finishReason = "STOP") =>
        $$$"""
        {"candidates":[{"content":{"role":"model","parts":[{"text":"{{{text}}}"}]},"finishReason":"{{{finishReason}}}","index":0}],"usageMetadata":{"promptTokenCount":10,"candidatesTokenCount":20,"totalTokenCount":30}}
        """;

    public static string Withheld(string finishReason) =>
        $$$"""{"candidates":[{"content":{"role":"model","parts":[]},"finishReason":"{{{finishReason}}}","index":0}]}""";
}
