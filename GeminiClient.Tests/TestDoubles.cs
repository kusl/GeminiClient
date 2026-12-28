using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using GeminiClient;
using GeminiClient.Models;
using GeminiClientConsole;
using Microsoft.Extensions.Logging;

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

internal sealed class StubGeminiApiClient : IGeminiApiClient
{
    public List<string> Prompts { get; } = [];

    public List<int> HistoryLengths { get; } = [];

    public Exception? FailureAfterAnswer { get; set; }

    public Func<string, CancellationToken, Task> BeforeAnswer { get; set; } = (_, _) => Task.CompletedTask;

    public Task<string?> GenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public IAsyncEnumerable<string> StreamGenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public async Task<string?> GenerateContentAsync(string modelName, List<Content> history, CancellationToken cancellationToken = default)
    {
        await RecordAsync(history, cancellationToken);
        return FailureAfterAnswer is null ? "answer" : throw FailureAfterAnswer;
    }

    public async IAsyncEnumerable<string> StreamGenerateContentAsync(
        string modelName,
        List<Content> history,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await RecordAsync(history, cancellationToken);
        yield return "answer";

        if (FailureAfterAnswer is not null)
        {
            throw FailureAfterAnswer;
        }
    }

    private Task RecordAsync(List<Content> history, CancellationToken cancellationToken)
    {
        string prompt = history[^1].Parts[0].Text!;
        Prompts.Add(prompt);
        HistoryLengths.Add(history.Count);
        return BeforeAnswer(prompt, cancellationToken);
    }
}

internal sealed class ScriptedConsoleInput : IConsoleInput
{
    private readonly BlockingCollection<string> _later = [];
    private readonly ConcurrentQueue<char> _waiting = new();
    private readonly StringBuilder _echoed = new();

    public bool IsInteractive { get; set; } = true;

    public bool HasWaitingInput => !_waiting.IsEmpty;

    public string Echoed => _echoed.ToString();

    public static ScriptedConsoleInput Script(params string[] bursts)
    {
        ScriptedConsoleInput input = new();
        foreach (string burst in bursts)
        {
            input.Enqueue(burst);
        }

        input.Close();
        return input;
    }

    public void Enqueue(string burst) => _later.Add(burst);

    public void Close() => _later.CompleteAdding();

    public void Press(string keys)
    {
        foreach (char key in keys)
        {
            _waiting.Enqueue(key);
        }
    }

    public string? ReadLine()
    {
        StringBuilder line = new();
        while (true)
        {
            while (_waiting.TryDequeue(out char key))
            {
                if (key == '\n')
                {
                    return line.ToString();
                }

                line.Append(key);
            }

            if (!_later.TryTake(out string? burst, Timeout.Infinite))
            {
                return null;
            }

            Press(burst);
        }
    }

    public ConsoleKeyInfo ReadKey()
    {
        if (!_waiting.TryDequeue(out char key))
        {
            throw new InvalidOperationException("No key is waiting.");
        }

        ConsoleKey name = key switch
        {
            '\n' => ConsoleKey.Enter,
            '\b' => ConsoleKey.Backspace,
            _ => ConsoleKey.None
        };

        return new ConsoleKeyInfo(key, name, shift: false, alt: false, control: false);
    }

    public void Echo(string text) => _echoed.Append(text);
}

internal sealed class ListLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception));
}

internal sealed class DroppingStream(string content) : MemoryStream(Encoding.UTF8.GetBytes(content))
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await base.ReadAsync(buffer, cancellationToken);
        return read > 0 ? read : throw new HttpIOException(HttpRequestError.ResponseEnded);
    }
}

internal sealed class QuietConsole : IDisposable
{
    public const string Collection = "Console output";

    private readonly TextWriter _original = Console.Out;

    public QuietConsole() => Console.SetOut(TextWriter.Null);

    public void Dispose() => Console.SetOut(_original);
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
        {"candidates":[{"content":{"role":"model","parts":[{"text":"{{{text}}}"}]},"finishReason":"{{{finishReason}}}","index":0}],"usageMetadata":{"promptTokenCount":10,"thoughtsTokenCount":5,"candidatesTokenCount":20,"totalTokenCount":35}}
        """;

    public static string Chunk(string text, string? finishReason = null) =>
        finishReason is null
            ? $$$"""{"candidates":[{"content":{"role":"model","parts":[{"text":"{{{text}}}"}]},"index":0}]}"""
            : $$$"""{"candidates":[{"content":{"role":"model","parts":[{"text":"{{{text}}}"}]},"finishReason":"{{{finishReason}}}","index":0}]}""";

    public static string Withheld(string finishReason) =>
        $$$"""{"candidates":[{"content":{"role":"model","parts":[]},"finishReason":"{{{finishReason}}}","index":0}]}""";
}
