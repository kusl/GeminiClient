using GeminiClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ServiceCollectionExtensionsTests
{
    private static IConfigurationSection Section(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build()
            .GetSection(ServiceCollectionExtensions.DefaultSectionName);

    private static Dictionary<string, string?> ValidSettings() => new()
    {
        ["GeminiSettings:ApiKey"] = "test-key",
        ["GeminiSettings:BaseUrl"] = "https://example.test/",
        ["GeminiSettings:DefaultModel"] = "gemini-2.5-flash",
        ["GeminiSettings:ModelPreference"] = "Fastest",
        ["GeminiSettings:TimeoutSeconds"] = "42",
        ["GeminiSettings:MaxRetries"] = "5",
        ["GeminiSettings:RetryBaseDelayMilliseconds"] = "250",
        ["GeminiSettings:MaxRetryDelayMilliseconds"] = "30000",
        ["GeminiSettings:EnableDetailedLogging"] = "true",
        ["GeminiSettings:ContextSections"] = "time, project"
    };

    [Fact]
    public void DefaultSectionName_MatchesTheShippedConfiguration() =>
        Assert.Equal("GeminiSettings", ServiceCollectionExtensions.DefaultSectionName);

    [Fact]
    public void Bind_ReadsEveryKnownSetting()
    {
        GeminiApiOptions options = new();

        ServiceCollectionExtensions.Bind(Section(ValidSettings()), options);

        Assert.Equal("test-key", options.ApiKey);
        Assert.Equal("https://example.test/", options.BaseUrl);
        Assert.Equal("gemini-2.5-flash", options.DefaultModel);
        Assert.Equal("Fastest", options.ModelPreference);
        Assert.Equal(42, options.TimeoutSeconds);
        Assert.Equal(5, options.MaxRetries);
        Assert.Equal(250, options.RetryBaseDelayMilliseconds);
        Assert.Equal(30_000, options.MaxRetryDelayMilliseconds);
        Assert.True(options.EnableDetailedLogging);
        Assert.Equal("time, project", options.ContextSections);
    }

    [Fact]
    public void Bind_KeepsDefaultsForMissingKeys()
    {
        GeminiApiOptions options = new();

        ServiceCollectionExtensions.Bind(Section(new Dictionary<string, string?>
        {
            ["GeminiSettings:ApiKey"] = "only-the-key"
        }), options);

        Assert.Equal("only-the-key", options.ApiKey);
        Assert.Equal(GeminiApiOptions.DefaultBaseUrl, options.BaseUrl);
        Assert.Equal(100, options.TimeoutSeconds);
        Assert.Equal(3, options.MaxRetries);
        Assert.Equal(1_000, options.RetryBaseDelayMilliseconds);
        Assert.Equal(60_000, options.MaxRetryDelayMilliseconds);
        Assert.False(options.EnableDetailedLogging);
        Assert.Null(options.ContextSections);
    }

    [Fact]
    public void Bind_AcceptsContextSectionsAsAJsonArray()
    {
        GeminiApiOptions options = new();

        ServiceCollectionExtensions.Bind(Section(new Dictionary<string, string?>
        {
            ["GeminiSettings:ContextSections:0"] = "time",
            ["GeminiSettings:ContextSections:1"] = "locale"
        }), options);

        Assert.Equal("time,locale", options.ContextSections);
    }

    [Fact]
    public void Bind_IgnoresUnparseableNumbers()
    {
        GeminiApiOptions options = new() { TimeoutSeconds = 7, MaxRetries = 2 };

        ServiceCollectionExtensions.Bind(Section(new Dictionary<string, string?>
        {
            ["GeminiSettings:TimeoutSeconds"] = "not-a-number",
            ["GeminiSettings:MaxRetries"] = "",
            ["GeminiSettings:EnableDetailedLogging"] = "maybe"
        }), options);

        Assert.Equal(7, options.TimeoutSeconds);
        Assert.Equal(2, options.MaxRetries);
        Assert.False(options.EnableDetailedLogging);
    }

    [Fact]
    public void Bind_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ServiceCollectionExtensions.Bind(null!, new GeminiApiOptions()));
        Assert.Throws<ArgumentNullException>(() => ServiceCollectionExtensions.Bind(Section([]), null!));
    }

    [Fact]
    public void AddGeminiApiClient_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ServiceCollectionExtensions.AddGeminiApiClient(null!, Section([])));
        Assert.Throws<ArgumentNullException>(() =>
            new ServiceCollection().AddGeminiApiClient(null!));
    }

    [Fact]
    public void AddGeminiApiClient_RegistersEveryService()
    {
        ServiceCollection services = new();
        services.AddGeminiApiClient(Section(ValidSettings()));

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IGeminiApiClient>());
        Assert.NotNull(provider.GetRequiredService<IModelService>());
        Assert.NotNull(provider.GetRequiredService<IEnvironmentContextService>());
        Assert.NotNull(provider.GetRequiredService<IMemoryCache>());
    }

    [Fact]
    public void AddGeminiApiClient_BindsOptionsFromConfiguration()
    {
        ServiceCollection services = new();
        services.AddGeminiApiClient(Section(ValidSettings()));

        using ServiceProvider provider = services.BuildServiceProvider();
        GeminiApiOptions options = provider.GetRequiredService<IOptions<GeminiApiOptions>>().Value;

        Assert.Equal("test-key", options.ApiKey);
        Assert.Equal(42, options.TimeoutSeconds);
        Assert.Equal(TimeSpan.FromMilliseconds(250), options.RetryBaseDelay);
    }

    [Fact]
    public void AddGeminiApiClient_KeepsSingletonsStable()
    {
        ServiceCollection services = new();
        services.AddGeminiApiClient(Section(ValidSettings()));

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(
            provider.GetRequiredService<IEnvironmentContextService>(),
            provider.GetRequiredService<IEnvironmentContextService>());
        Assert.Same(
            provider.GetRequiredService<IMemoryCache>(),
            provider.GetRequiredService<IMemoryCache>());
    }

    [Fact]
    public void AddGeminiApiClient_ValidatesOptionsOnFirstUse()
    {
        ServiceCollection services = new();
        services.AddGeminiApiClient(Section(new Dictionary<string, string?>
        {
            ["GeminiSettings:BaseUrl"] = "https://example.test/"
        }));

        using ServiceProvider provider = services.BuildServiceProvider();

        OptionsValidationException error = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<GeminiApiOptions>>().Value);

        Assert.Contains("ApiKey is required.", error.Failures);
    }

    [Fact]
    public void AddGeminiApiClient_DoesNotReplaceExistingRegistrations()
    {
        ServiceCollection services = new();
        FixedEnvironmentContext stub = new();
        services.AddSingleton<IEnvironmentContextService>(stub);
        services.AddGeminiApiClient(Section(ValidSettings()));

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(stub, provider.GetRequiredService<IEnvironmentContextService>());
    }
}
