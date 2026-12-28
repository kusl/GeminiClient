using GeminiClient;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiApiOptionsValidatorTests
{
    private static readonly GeminiApiOptionsValidator s_validator = new();

    private static GeminiApiOptions Valid() => new()
    {
        ApiKey = "test-key",
        BaseUrl = "https://generativelanguage.googleapis.com/",
        TimeoutSeconds = 100,
        MaxRetries = 3,
        RetryBaseDelayMilliseconds = 1_000,
        MaxRetryDelayMilliseconds = 60_000
    };

    private static ValidateOptionsResult Validate(Action<GeminiApiOptions> mutate)
    {
        GeminiApiOptions options = Valid();
        mutate(options);
        return s_validator.Validate(null, options);
    }

    [Fact]
    public void Defaults_AreValidOnceAnApiKeyIsPresent() =>
        Assert.True(s_validator.Validate(null, Valid()).Succeeded);

    [Fact]
    public void Validate_RejectsNullOptions() =>
        Assert.Throws<ArgumentNullException>(() => s_validator.Validate(null, null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ApiKey_IsRequired(string? apiKey)
    {
        ValidateOptionsResult result = Validate(o => o.ApiKey = apiKey);

        Assert.True(result.Failed);
        Assert.Contains("ApiKey is required.", result.Failures!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void BaseUrl_IsRequired(string? baseUrl)
    {
        ValidateOptionsResult result = Validate(o => o.BaseUrl = baseUrl);

        Assert.True(result.Failed);
        Assert.Contains("BaseUrl is required.", result.Failures!);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("/relative/path")]
    [InlineData("ftp://example.test")]
    [InlineData("file:///tmp/x")]
    public void BaseUrl_MustBeAbsoluteHttp(string baseUrl)
    {
        ValidateOptionsResult result = Validate(o => o.BaseUrl = baseUrl);

        Assert.True(result.Failed);
        Assert.Contains("BaseUrl must be an absolute http or https URL.", result.Failures!);
    }

    [Theory]
    [InlineData("http://localhost:5000/")]
    [InlineData("https://example.test")]
    public void BaseUrl_AcceptsHttpAndHttps(string baseUrl) =>
        Assert.True(Validate(o => o.BaseUrl = baseUrl).Succeeded);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3_601)]
    public void TimeoutSeconds_IsRangeChecked(int timeout)
    {
        ValidateOptionsResult result = Validate(o => o.TimeoutSeconds = timeout);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("TimeoutSeconds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3_600)]
    public void TimeoutSeconds_AcceptsBoundaries(int timeout) =>
        Assert.True(Validate(o => o.TimeoutSeconds = timeout).Succeeded);

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void MaxRetries_IsRangeChecked(int retries)
    {
        ValidateOptionsResult result = Validate(o => o.MaxRetries = retries);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("MaxRetries", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void MaxRetries_AcceptsBoundaries(int retries) =>
        Assert.True(Validate(o => o.MaxRetries = retries).Succeeded);

    [Theory]
    [InlineData(-1)]
    [InlineData(600_001)]
    public void RetryBaseDelay_IsRangeChecked(int delay)
    {
        ValidateOptionsResult result = Validate(o => o.RetryBaseDelayMilliseconds = delay);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("RetryBaseDelayMilliseconds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(600_001)]
    public void MaxRetryDelay_IsRangeChecked(int delay)
    {
        ValidateOptionsResult result = Validate(o => o.MaxRetryDelayMilliseconds = delay);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("MaxRetryDelayMilliseconds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("none")]
    [InlineData("time, hardware")]
    public void ContextSections_AcceptsKnownNames(string? sections) =>
        Assert.True(Validate(o => o.ContextSections = sections).Succeeded);

    [Fact]
    public void ContextSections_RejectsTyposInsteadOfFallingBackToTheDefault()
    {
        ValidateOptionsResult result = Validate(o => o.ContextSections = "tme");

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith("ContextSections", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ReportsEveryFailureAtOnce()
    {
        ValidateOptionsResult result = Validate(o =>
        {
            o.ApiKey = null;
            o.BaseUrl = "nope";
            o.TimeoutSeconds = 0;
            o.MaxRetries = 99;
            o.RetryBaseDelayMilliseconds = -1;
            o.MaxRetryDelayMilliseconds = -1;
            o.ContextSections = "nope";
        });

        Assert.True(result.Failed);
        Assert.Equal(7, result.Failures!.Count());
    }

    [Fact]
    public void RetryDelayProperties_ClampNegativeValues()
    {
        GeminiApiOptions options = new() { RetryBaseDelayMilliseconds = -5, MaxRetryDelayMilliseconds = -5 };

        Assert.Equal(TimeSpan.Zero, options.RetryBaseDelay);
        Assert.Equal(TimeSpan.Zero, options.MaxRetryDelay);
    }

    [Fact]
    public void RetryDelayProperties_ConvertMilliseconds()
    {
        GeminiApiOptions options = new() { RetryBaseDelayMilliseconds = 1_500, MaxRetryDelayMilliseconds = 45_000 };

        Assert.Equal(TimeSpan.FromMilliseconds(1_500), options.RetryBaseDelay);
        Assert.Equal(TimeSpan.FromSeconds(45), options.MaxRetryDelay);
    }
}
