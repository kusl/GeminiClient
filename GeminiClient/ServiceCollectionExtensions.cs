using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace GeminiClient;

public static class ServiceCollectionExtensions
{
    public const string DefaultSectionName = "GeminiSettings";

    public static IServiceCollection AddGeminiApiClient(
        this IServiceCollection services,
        IConfigurationSection configurationSection)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configurationSection);

        services.Configure<GeminiApiOptions>(options => Bind(configurationSection, options));

        services.AddSingleton<IValidateOptions<GeminiApiOptions>, GeminiApiOptionsValidator>();
        services.TryAddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions()));
        services.TryAddSingleton<IEnvironmentContextService, EnvironmentContextService>();

        services.AddHttpClient<IModelService, ModelService>((provider, client) =>
        {
            GeminiApiOptions options = provider.GetRequiredService<IOptions<GeminiApiOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl ?? GeminiApiOptions.DefaultBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 1, 3_600));
        });

        services.AddHttpClient<IGeminiApiClient, GeminiApiClient>((provider, client) =>
        {
            GeminiApiOptions options = provider.GetRequiredService<IOptions<GeminiApiOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl ?? GeminiApiOptions.DefaultBaseUrl);
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        return services;
    }

    public static void Bind(IConfiguration section, GeminiApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(options);

        options.ApiKey = section["ApiKey"] ?? options.ApiKey;
        options.BaseUrl = section["BaseUrl"] ?? options.BaseUrl ?? GeminiApiOptions.DefaultBaseUrl;
        options.DefaultModel = section["DefaultModel"] ?? options.DefaultModel;
        options.ModelPreference = section["ModelPreference"] ?? options.ModelPreference;
        options.TimeoutSeconds = ParseInt(section["TimeoutSeconds"], options.TimeoutSeconds);
        options.MaxRetries = ParseInt(section["MaxRetries"], options.MaxRetries);
        options.RetryBaseDelayMilliseconds = ParseInt(section["RetryBaseDelayMilliseconds"], options.RetryBaseDelayMilliseconds);
        options.MaxRetryDelayMilliseconds = ParseInt(section["MaxRetryDelayMilliseconds"], options.MaxRetryDelayMilliseconds);
        options.EnableDetailedLogging = ParseBool(section["EnableDetailedLogging"], options.EnableDetailedLogging);
        options.ContextSections = ReadList(section.GetSection("ContextSections")) ?? options.ContextSections;
    }

    private static string? ReadList(IConfigurationSection section) =>
        section.Value ?? (section.Exists() ? string.Join(',', section.GetChildren().Select(item => item.Value)) : null);

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, out int parsed) ? parsed : fallback;

    private static bool ParseBool(string? value, bool fallback) =>
        bool.TryParse(value, out bool parsed) ? parsed : fallback;
}
