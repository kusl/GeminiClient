using Microsoft.Extensions.Options;

namespace GeminiClient;

public sealed class GeminiApiOptionsValidator : IValidateOptions<GeminiApiOptions>
{
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 3_600;
    public const int MaxRetryCount = 10;
    public const int MaxRetryDelayCeilingMilliseconds = 600_000;

    public ValidateOptionsResult Validate(string? name, GeminiApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];

        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            failures.Add("ApiKey is required.");
        }

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add("BaseUrl is required.");
        }
        else if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out Uri? parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("BaseUrl must be an absolute http or https URL.");
        }

        if (options.TimeoutSeconds < MinTimeoutSeconds || options.TimeoutSeconds > MaxTimeoutSeconds)
        {
            failures.Add($"TimeoutSeconds must be between {MinTimeoutSeconds} and {MaxTimeoutSeconds}.");
        }

        if (options.MaxRetries < 0 || options.MaxRetries > MaxRetryCount)
        {
            failures.Add($"MaxRetries must be between 0 and {MaxRetryCount}.");
        }

        if (options.RetryBaseDelayMilliseconds < 0 || options.RetryBaseDelayMilliseconds > MaxRetryDelayCeilingMilliseconds)
        {
            failures.Add($"RetryBaseDelayMilliseconds must be between 0 and {MaxRetryDelayCeilingMilliseconds}.");
        }

        if (options.MaxRetryDelayMilliseconds < 0 || options.MaxRetryDelayMilliseconds > MaxRetryDelayCeilingMilliseconds)
        {
            failures.Add($"MaxRetryDelayMilliseconds must be between 0 and {MaxRetryDelayCeilingMilliseconds}.");
        }

        if (!string.IsNullOrWhiteSpace(options.ContextSections)
            && !ContextSectionNames.TryParse(options.ContextSections, out _))
        {
            failures.Add($"ContextSections must list only: {ContextSectionNames.Choices}.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
