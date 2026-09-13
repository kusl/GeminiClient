using System.Net;
using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ModelServiceTests
{
    private const string ModelListJson = """
        {"models":[
          {"name":"models/gemini-2.5-flash","displayName":"Gemini 2.5 Flash","inputTokenLimit":1048576,"outputTokenLimit":65536,"supportedGenerationMethods":["generateContent","streamGenerateContent"]},
          {"name":"models/gemini-2.5-pro","displayName":"Gemini 2.5 Pro","inputTokenLimit":2097152,"outputTokenLimit":65536,"supportedGenerationMethods":["generateContent"]},
          {"name":"models/imagen-4.0-generate","displayName":"Imagen 4","supportedGenerationMethods":["predict"]}
        ]}
        """;

    private static ModelService Create(
        StubHttpMessageHandler handler,
        out MemoryCache cache,
        GeminiApiOptions? options = null)
    {
        cache = new MemoryCache(new MemoryCacheOptions());
        HttpClient client = new(handler);
        return new ModelService(
            client,
            Options.Create(options ?? new GeminiApiOptions { ApiKey = "test-key", BaseUrl = "https://example.test/" }),
            NullLogger<ModelService>.Instance,
            cache);
    }

    [Fact]
    public async Task GetAvailableModelsAsync_ParsesTheModelList()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            IReadOnlyList<GeminiModel> models = await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(3, models.Count);
            Assert.Equal("gemini-2.5-flash", models[0].GetModelIdentifier());
            Assert.Equal(1_048_576, models[0].InputTokenLimit);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_SendsKeyAndVersionedPath()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken);

            string uri = handler.RequestUris[0]!.AbsoluteUri;
            Assert.Equal("https://example.test/v1beta/models?key=test-key", uri);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_EscapesTheApiKey()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(
            handler,
            out MemoryCache cache,
            new GeminiApiOptions { ApiKey = "a b&c", BaseUrl = "https://example.test" });

        using (cache)
        {
            await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken);

            Assert.Contains("key=a%20b%26c", handler.RequestUris[0]!.AbsoluteUri, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_CachesTheFirstResult()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken);
            await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken);
            await service.GetModelAsync("gemini-2.5-pro", TestContext.Current.CancellationToken);

            Assert.Equal(1, handler.CallCount);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_TranslatesHttpFailures()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.TooManyRequests, Responses.RateLimited);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
                () => service.GetAvailableModelsAsync(TestContext.Current.CancellationToken));

            Assert.Equal(GeminiErrorKind.RateLimited, error.Kind);
            Assert.True(error.IsTransient);
            Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_ReportsNetworkFailures()
    {
        StubHttpMessageHandler handler = new((_, _, _) => throw new HttpRequestException("dns"));
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
                () => service.GetAvailableModelsAsync(TestContext.Current.CancellationToken));

            Assert.Equal(GeminiErrorKind.Network, error.Kind);
            Assert.True(error.IsTransient);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_ReportsUnparseableBodies()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "not json at all");
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            GeminiApiException error = await Assert.ThrowsAsync<GeminiApiException>(
                () => service.GetAvailableModelsAsync(TestContext.Current.CancellationToken));

            Assert.Equal(GeminiErrorKind.InvalidResponse, error.Kind);
        }
    }

    [Fact]
    public async Task GetAvailableModelsAsync_HandlesAnEmptyPayload()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, "{}");
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            Assert.Empty(await service.GetAvailableModelsAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task GetModelsByCapabilityAsync_FiltersBySupportedMethod()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            IReadOnlyList<GeminiModel> text = await service.GetModelsByCapabilityAsync(
                ModelCapability.TextGeneration,
                TestContext.Current.CancellationToken);

            IReadOnlyList<GeminiModel> images = await service.GetModelsByCapabilityAsync(
                ModelCapability.ImageGeneration,
                TestContext.Current.CancellationToken);

            Assert.Equal(2, text.Count);
            Assert.Equal("imagen-4.0-generate", Assert.Single(images).GetModelIdentifier());
        }
    }

    [Theory]
    [InlineData("gemini-2.5-pro")]
    [InlineData("models/gemini-2.5-pro")]
    [InlineData("GEMINI-2.5-PRO")]
    public async Task GetModelAsync_MatchesNormalizedIdentifiers(string requested)
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            GeminiModel? model = await service.GetModelAsync(requested, TestContext.Current.CancellationToken);

            Assert.Equal("gemini-2.5-pro", model!.GetModelIdentifier());
        }
    }

    [Fact]
    public async Task GetModelAsync_DoesNotMatchOnSubstrings()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            Assert.Null(await service.GetModelAsync("gemini-2.5", TestContext.Current.CancellationToken));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetModelAsync_RejectsBlankNames(string name)
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.GetModelAsync(name, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task GetModelAsync_RejectsNullName()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => service.GetModelAsync(null!, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task GetRecommendedModelAsync_UsesTheSharedRanking()
    {
        StubHttpMessageHandler handler = StubHttpMessageHandler.Always(HttpStatusCode.OK, ModelListJson);
        ModelService service = Create(handler, out MemoryCache cache);
        using (cache)
        {
            GeminiModel? balanced = await service.GetRecommendedModelAsync(
                cancellationToken: TestContext.Current.CancellationToken);

            GeminiModel? capable = await service.GetRecommendedModelAsync(
                ModelSelectionCriteria.HighCapacity,
                TestContext.Current.CancellationToken);

            Assert.Equal("gemini-2.5-flash", balanced!.GetModelIdentifier());
            Assert.Equal("gemini-2.5-pro", capable!.GetModelIdentifier());
        }
    }

    [Fact]
    public void Constructor_RejectsMissingDependencies()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        using HttpClient client = new(StubHttpMessageHandler.Always(HttpStatusCode.OK, "{}"));
        IOptions<GeminiApiOptions> options = Options.Create(new GeminiApiOptions { ApiKey = "k" });

        Assert.Throws<ArgumentNullException>(() => new ModelService(null!, options, NullLogger<ModelService>.Instance, cache));
        Assert.Throws<ArgumentNullException>(() => new ModelService(client, null!, NullLogger<ModelService>.Instance, cache));
        Assert.Throws<ArgumentNullException>(() => new ModelService(client, options, null!, cache));
        Assert.Throws<ArgumentNullException>(() => new ModelService(client, options, NullLogger<ModelService>.Instance, null!));
    }
}
