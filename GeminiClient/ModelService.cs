using System.Text.Json;
using GeminiClient.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClient;

public sealed class ModelService : IModelService
{
    public const string CacheKey = "gemini.models.list";

    private static readonly TimeSpan s_cacheExpiration = TimeSpan.FromHours(1);

    private readonly HttpClient _httpClient;
    private readonly GeminiApiOptions _options;
    private readonly ILogger<ModelService> _logger;
    private readonly IMemoryCache _cache;

    public ModelService(
        HttpClient httpClient,
        IOptions<GeminiApiOptions> options,
        ILogger<ModelService> logger,
        IMemoryCache cache)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    public async Task<IReadOnlyList<GeminiModel>> GetAvailableModelsAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(CacheKey, out List<GeminiModel>? cached) && cached is not null)
        {
            _logger.LogDebug("Returning {Count} cached model(s)", cached.Count);
            return cached.AsReadOnly();
        }

        Uri requestUri = BuildModelsUri();
        _logger.LogInformation("Fetching model list from the Gemini API");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.GetAsync(requestUri, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new GeminiApiException(
                "Could not reach the Gemini API to list models. Check your internet connection.",
                GeminiErrorKind.Network,
                isTransient: true,
                innerException: ex);
        }

        using (response)
        {
            string body = await ReadBodyAsync(response, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw GeminiErrorParser.FromHttpResponse(response.StatusCode, body);
            }

            ModelsListResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize(body, GeminiJsonContext.Default.ModelsListResponse);
            }
            catch (JsonException ex)
            {
                throw new GeminiApiException(
                    "The model list could not be parsed.",
                    GeminiErrorKind.InvalidResponse,
                    innerException: ex);
            }

            List<GeminiModel> models = parsed?.Models ?? [];
            _cache.Set(CacheKey, models, s_cacheExpiration);
            _logger.LogInformation("Fetched {Count} model(s)", models.Count);

            return models.AsReadOnly();
        }
    }

    public async Task<IReadOnlyList<GeminiModel>> GetModelsByCapabilityAsync(
        ModelCapability capability,
        CancellationToken cancellationToken = default)
    {
        string method = GeminiModelRanking.MethodFor(capability);
        IReadOnlyList<GeminiModel> all = await GetAvailableModelsAsync(cancellationToken);

        return [.. all.Where(m => m.SupportedGenerationMethods?.Contains(method, StringComparer.OrdinalIgnoreCase) == true)];
    }

    public async Task<GeminiModel?> GetModelAsync(string modelName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);

        string wanted = GeminiModel.NormalizeIdentifier(modelName);
        IReadOnlyList<GeminiModel> models = await GetAvailableModelsAsync(cancellationToken);

        return models.FirstOrDefault(m => string.Equals(m.GetModelIdentifier(), wanted, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<GeminiModel?> GetRecommendedModelAsync(
        ModelSelectionCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<GeminiModel> models = await GetAvailableModelsAsync(cancellationToken);
        return GeminiModelRanking.Recommend(models, criteria);
    }

    private Uri BuildModelsUri()
    {
        string baseUrl = (_options.BaseUrl ?? GeminiApiOptions.DefaultBaseUrl).TrimEnd('/');
        string key = Uri.EscapeDataString(_options.ApiKey ?? string.Empty);
        return new Uri($"{baseUrl}/v1beta/models?key={key}", UriKind.Absolute);
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return string.Empty;
        }
    }
}
