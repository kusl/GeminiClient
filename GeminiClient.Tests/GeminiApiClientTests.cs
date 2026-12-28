using System.Net;
using System.Text.Json;
using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiApiClientTests
{
    private const string Model = "gemini-2.5-flash";

    [Fact]
    public void Constructor_Throws_WhenApiKeyMissing()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "{}");
        using HttpClient http = new(handler, disposeHandler: false);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new GeminiApiClient(
            http,
            Options.Create(new GeminiApiOptions { ApiKey = "  ", BaseUrl = "https://gemini.test/" }),
            NullLogger<GeminiApiClient>.Instance,
            new FixedEnvironmentContext()));

        Assert.Contains("ApiKey", error.Message);
    }

    [Fact]
    public void Constructor_Throws_WhenBaseUrlMissing()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "{}");
        using HttpClient http = new(handler, disposeHandler: false);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new GeminiApiClient(
            http,
            Options.Create(new GeminiApiOptions { ApiKey = "key", BaseUrl = null }),
            NullLogger<GeminiApiClient>.Instance,
            new FixedEnvironmentContext()));

        Assert.Contains("BaseUrl", error.Message);
    }

    [Fact]
    public async Task GenerateContent_ReturnsCandidateText()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("hello world"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        string? result = await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        Assert.Equal("hello world", result);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_BuildsExpectedRequestUri()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        Uri uri = Assert.Single(handler.RequestUris)!;
        Assert.Equal("/v1beta/models/gemini-2.5-flash:generateContent", uri.AbsolutePath);
        Assert.Equal("?key=test-key", uri.Query);
    }

    [Fact]
    public async Task GenerateContent_NormalizesModelsPrefix()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await client.GenerateContentAsync("models/gemini-2.5-flash", "hi", TestContext.Current.CancellationToken);

        Assert.Equal("/v1beta/models/gemini-2.5-flash:generateContent", handler.RequestUris[0]!.AbsolutePath);
    }

    [Fact]
    public async Task GenerateContent_SendsSystemInstructionAndHistory()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        FixedEnvironmentContext context = new();
        GeminiApiClient client = Create(http, context: context);

        List<Content> history =
        [
            new Content { Role = "user", Parts = [new Part { Text = "first" }] },
            new Content { Role = "model", Parts = [new Part { Text = "second" }] }
        ];

        await client.GenerateContentAsync(Model, history, TestContext.Current.CancellationToken);

        using JsonDocument document = JsonDocument.Parse(handler.RequestBodies[0]);
        JsonElement root = document.RootElement;

        Assert.Equal(
            FixedEnvironmentContext.InstructionText,
            root.GetProperty("system_instruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(2, root.GetProperty("contents").GetArrayLength());
        Assert.Equal("first", root.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(1, context.CallCount);
        Assert.Equal(Model, context.LastModel);
    }

    [Fact]
    public async Task GenerateContent_OmitsSystemInstruction_WhenContextIsOff()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, context: new FixedEnvironmentContext { Sections = ContextSections.None });

        await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        using JsonDocument document = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.False(document.RootElement.TryGetProperty("system_instruction", out _));
    }

    [Fact]
    public async Task GenerateContent_OmitsRoleFromSystemInstruction()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        using JsonDocument document = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.False(document.RootElement.GetProperty("system_instruction").TryGetProperty("role", out _));
    }

    [Fact]
    public async Task GenerateContent_ReturnsNull_WhenNoCandidates()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "{}");
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        string? result = await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task GenerateContent_Throws_WhenPromptBlocked()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.BlockedPrompt);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.ContentBlocked, error.Kind);
        Assert.Contains("SAFETY", error.Message);
    }

    [Fact]
    public async Task GenerateContent_Throws_WhenCandidateWithheld()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Withheld("RECITATION"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.ContentBlocked, error.Kind);
    }

    [Fact]
    public async Task GenerateContent_ReportsACutOffAnswerWithItsText()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("partial", "MAX_TOKENS"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.Incomplete, error.Kind);
        Assert.Equal("partial", error.PartialText);
    }

    [Fact]
    public async Task GenerateContent_Throws_WhenBodyIsNotJson()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "<html>nope</html>");
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task GenerateContent_RetriesTransientFailureThenSucceeds()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Sequence(
            () => StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, Responses.Overloaded),
            () => StubHttpMessageHandler.Json(HttpStatusCode.ServiceUnavailable, Responses.Overloaded),
            () => StubHttpMessageHandler.Json(HttpStatusCode.OK, Responses.Text("recovered")));

        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 3);

        string? result = await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken);

        Assert.Equal("recovered", result);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_StopsAfterMaxRetries()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.ServiceUnavailable, Responses.Overloaded);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 2);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.ServiceUnavailable, error.Kind);
        Assert.True(error.IsTransient);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_DoesNotRetryBeforeTheServerAllowsIt()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.TooManyRequests, Responses.RateLimited);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetryDelayMilliseconds = 41_000);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.RateLimited, error.Kind);
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter!.Value);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_DoesNotRetryBadRequest()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.BadRequest, Responses.BadRequest);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 3);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.BadRequest, error.Kind);
        Assert.False(error.IsTransient);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_DoesNotRetryZeroQuota()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.TooManyRequests, Responses.QuotaZero);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 3);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.True(error.IsQuotaZero);
        Assert.False(error.IsTransient);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_MapsNotFound()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.NotFound, Responses.NotFound);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.NotFound, error.Kind);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_RetriesNetworkFailures()
    {
        using StubHttpMessageHandler handler = new((index, _, _) => index == 0
            ? throw new HttpRequestException("connection reset")
            : Task.FromResult(StubHttpMessageHandler.Json(HttpStatusCode.OK, Responses.Text("back"))));

        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 1);

        Assert.Equal("back", await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GenerateContent_Throws_WhenTimeoutElapses()
    {
        using StubHttpMessageHandler handler = new(async (_, _, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return StubHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        });

        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o =>
        {
            o.TimeoutSeconds = 1;
            o.MaxRetries = 0;
        });

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.Timeout, error.Kind);
    }

    [Fact]
    public async Task GenerateContent_PropagatesCallerCancellation()
    {
        using CancellationTokenSource cts = new();
        using StubHttpMessageHandler handler = new(async (_, _, token) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return StubHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        });

        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GenerateContentAsync(Model, "hi", cts.Token));
    }

    [Fact]
    public async Task GenerateContent_Throws_WhenAlreadyCancelled()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GenerateContentAsync(Model, "hi", cts.Token));
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GenerateContent_Throws_WhenPromptIsBlank(string prompt)
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("ok"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await Assert.ThrowsAsync<ArgumentException>(
            () => client.GenerateContentAsync(Model, prompt, TestContext.Current.CancellationToken));
    }

    private static async Task<(List<string> Chunks, GeminiApiException? Error)> ReadAsync(
        HttpMessageHandler handler,
        ILogger<GeminiApiClient>? logger = null)
    {
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, logger: logger);
        List<string> chunks = [];

        try
        {
            await foreach (string chunk in client.StreamGenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken))
            {
                chunks.Add(chunk);
            }

            return (chunks, null);
        }
        catch (GeminiApiException ex)
        {
            return (chunks, ex);
        }
    }

    private static async Task<(List<string> Chunks, GeminiApiException? Error)> ReadAsync(string body, ILogger<GeminiApiClient>? logger = null)
    {
        using StubHttpMessageHandler handler = new((_, _, _) => Task.FromResult(StubHttpMessageHandler.Sse(body)));
        return await ReadAsync(handler, logger);
    }

    [Fact]
    public async Task Stream_YieldsChunksAndIgnoresNoise()
    {
        (List<string> chunks, GeminiApiException? error) = await ReadAsync($"""
            : keep-alive
            event: message
            id: 1
            retry: 5

            data: {Responses.Chunk("Hello ")}

            data: {Responses.Chunk("world", "STOP")}

            """);

        Assert.Equal(["Hello ", "world"], chunks);
        Assert.Null(error);
    }

    [Fact]
    public async Task Stream_StopsAtTheDoneMarker()
    {
        (List<string> chunks, GeminiApiException? error) = await ReadAsync($"""
            data: {Responses.Chunk("kept")}

            data: [DONE]

            data: {Responses.Chunk("ignored")}
            """);

        Assert.Equal("kept", Assert.Single(chunks));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("MAX_TOKENS")]
    [InlineData("SAFETY")]
    public async Task Stream_ReportsAnUnfinishedAnswerAfterItsText(string? finishReason)
    {
        (List<string> chunks, GeminiApiException? error) = await ReadAsync(
            $"data: {Responses.Chunk("A 1")}\n\ndata: {Responses.Chunk(string.Empty, finishReason)}\n\n");

        Assert.Equal("A 1", Assert.Single(chunks));
        Assert.Equal(GeminiErrorKind.Incomplete, error!.Kind);
        Assert.Equal("A 1", error.PartialText);
    }

    [Theory]
    [InlineData("data: ")]
    [InlineData("")]
    public async Task Stream_ReportsAnErrorSentAfterTheAnswerStarted(string prefix)
    {
        (List<string> chunks, GeminiApiException? error) = await ReadAsync(
            $"data: {Responses.Chunk("half")}\n\n{prefix}{Responses.Overloaded}");

        Assert.Equal("half", Assert.Single(chunks));
        Assert.Equal(GeminiErrorKind.ServiceUnavailable, error!.Kind);
        Assert.Equal("half", error.PartialText);
    }

    [Fact]
    public async Task Stream_ReadsAnErrorSpreadOverSeveralLines()
    {
        (_, GeminiApiException? error) = await ReadAsync(Responses.RateLimited.Replace(",", ",\n  ", StringComparison.Ordinal));

        Assert.Equal(GeminiErrorKind.RateLimited, error!.Kind);
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter);
    }

    [Theory]
    [InlineData("data: ")]
    [InlineData("")]
    public async Task Stream_ReportsABlockedPrompt(string prefix)
    {
        (List<string> chunks, GeminiApiException? error) = await ReadAsync(prefix + Responses.BlockedPrompt);

        Assert.Empty(chunks);
        Assert.Equal(GeminiErrorKind.ContentBlocked, error!.Kind);
    }

    [Fact]
    public async Task Stream_ReportsUnreadableDataAndLogsIt()
    {
        ListLogger<GeminiApiClient> logger = new();

        (List<string> chunks, GeminiApiException? error) = await ReadAsync(
            $"data: not-json\n\ndata: {Responses.Chunk("rest", "STOP")}\n\n",
            logger);

        Assert.Equal("rest", Assert.Single(chunks));
        Assert.Equal(GeminiErrorKind.Incomplete, error!.Kind);
        Assert.Contains(logger.Lines, line => line.Contains("not-json", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, GeminiErrorKind.Network)]
    [InlineData("STOP", null)]
    public async Task Stream_KeepsTheTextWhenTheConnectionDrops(string? finishReason, GeminiErrorKind? expected)
    {
        using StubHttpMessageHandler handler = new((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new DroppingStream($"data: {Responses.Chunk("half", finishReason)}\n\n"))
        }));

        (List<string> chunks, GeminiApiException? error) = await ReadAsync(handler);

        Assert.Equal("half", Assert.Single(chunks));
        Assert.Equal(expected, error?.Kind);
    }

    [Fact]
    public async Task Stream_LogsHowTheAnswerEnded()
    {
        ListLogger<GeminiApiClient> logger = new();

        await ReadAsync($"data: {Responses.Text("done", "MAX_TOKENS")}\n\n", logger);

        Assert.Contains(logger.Lines, line => line.Contains("First text from gemini-2.5-flash", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("finish reason MAX_TOKENS, 1 chunk(s), 4 character(s)", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("thinking 5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failures_AreLoggedWithTheServerMessageButNotTheKey()
    {
        ListLogger<GeminiApiClient> logger = new();
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(
            HttpStatusCode.Forbidden,
            """{"error":{"code":403,"message":"Consumer 'api_key:test-key' has been suspended.","status":"PERMISSION_DENIED"}}""");

        await ReadAsync(handler, logger);

        Assert.Contains(logger.Lines, line => line.Contains("has been suspended", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Lines, line => line.Contains("test-key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stream_BuildsSseRequestUri()
    {
        using StubHttpMessageHandler handler = new((_, _, _) => Task.FromResult(StubHttpMessageHandler.Sse("data: [DONE]\n\n")));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        await foreach (string _ in client.StreamGenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken))
        {
        }

        Uri uri = handler.RequestUris[0]!;
        Assert.Equal("/v1beta/models/gemini-2.5-flash:streamGenerateContent", uri.AbsolutePath);
        Assert.Contains("alt=sse", uri.Query);
    }

    [Fact]
    public async Task Stream_RetriesTransientFailureBeforeStreaming()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Sequence(
            () => StubHttpMessageHandler.Json(HttpStatusCode.ServiceUnavailable, Responses.Overloaded),
            () => StubHttpMessageHandler.Sse("""
                data: {"candidates":[{"content":{"parts":[{"text":"after retry"}]}}]}

                data: [DONE]
                """));

        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 2);

        List<string> chunks = [];
        await foreach (string chunk in client.StreamGenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("after retry", Assert.Single(chunks));
        Assert.Equal(2, handler.CallCount);
    }

    private static HttpClient Http(HttpMessageHandler handler) =>
        new(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };

    private static GeminiApiClient Create(
        HttpClient http,
        Action<GeminiApiOptions>? configure = null,
        IEnvironmentContextService? context = null,
        ILogger<GeminiApiClient>? logger = null)
    {
        GeminiApiOptions options = new()
        {
            ApiKey = "test-key",
            BaseUrl = "https://gemini.test/",
            TimeoutSeconds = 30,
            MaxRetries = 2,
            RetryBaseDelayMilliseconds = 0,
            MaxRetryDelayMilliseconds = 0
        };

        configure?.Invoke(options);

        return new GeminiApiClient(
            http,
            Options.Create(options),
            logger ?? NullLogger<GeminiApiClient>.Instance,
            context ?? new FixedEnvironmentContext());
    }
}
