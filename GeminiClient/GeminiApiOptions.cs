namespace GeminiClient;

public sealed class GeminiApiOptions
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/";

    public string? BaseUrl { get; set; } = DefaultBaseUrl;

    public string? ApiKey { get; set; }

    public string? DefaultModel { get; set; }

    public string? ModelPreference { get; set; }

    public int TimeoutSeconds { get; set; } = 100;

    public int MaxRetries { get; set; } = 3;

    public int RetryBaseDelayMilliseconds { get; set; } = 1_000;

    public int MaxRetryDelayMilliseconds { get; set; } = 60_000;

    public bool EnableDetailedLogging { get; set; }

    public string? ContextSections { get; set; }

    public TimeSpan RetryBaseDelay => TimeSpan.FromMilliseconds(Math.Max(0, RetryBaseDelayMilliseconds));

    public TimeSpan MaxRetryDelay => TimeSpan.FromMilliseconds(Math.Max(0, MaxRetryDelayMilliseconds));
}
