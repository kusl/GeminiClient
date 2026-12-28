using System.Net;
using System.Text.Json;
using GeminiClient;
using GeminiClient.Models;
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
    public async Task GenerateContent_AcceptsMaxTokensFinishReason()
    {
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, Responses.Text("partial", "MAX_TOKENS"));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        Assert.Equal("partial", await client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));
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
            () => StubHttpMessageHandler.Json(HttpStatusCode.TooManyRequests, Responses.RateLimited),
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
        using StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.TooManyRequests, Responses.RateLimited);
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http, o => o.MaxRetries = 2);

        GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken));

        Assert.Equal(GeminiErrorKind.RateLimited, error.Kind);
        Assert.True(error.IsTransient);
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter!.Value);
        Assert.Equal(3, handler.CallCount);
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

    [Fact]
    public async Task Stream_YieldsChunksAndIgnoresNoise()
    {
        const string body = """
            : keep-alive

            data: {"candidates":[{"content":{"parts":[{"text":"Hello "}]}}]}

            data: not-json

            data: {"candidates":[{"content":{"parts":[{"text":"world"}]}}]}

            data: [DONE]

            data: {"candidates":[{"content":{"parts":[{"text":"ignored"}]}}]}
            """;

        using StubHttpMessageHandler handler = new((_, _, _) => Task.FromResult(StubHttpMessageHandler.Sse(body)));
        using HttpClient http = Http(handler);
        GeminiApiClient client = Create(http);

        List<string> chunks = [];
        await foreach (string chunk in client.StreamGenerateContentAsync(Model, "hi", TestContext.Current.CancellationToken))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(new[] { "Hello ", "world" }, chunks);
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
        IEnvironmentContextService? context = null)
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
            NullLogger<GeminiApiClient>.Instance,
            context ?? new FixedEnvironmentContext());
    }
}
