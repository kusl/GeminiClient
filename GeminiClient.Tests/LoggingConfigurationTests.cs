using System.Globalization;
using GeminiClientConsole;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GeminiClient.Tests;

public sealed class LoggingConfigurationTests
{
    private static bool IsEnabled(string category, LogLevel level, Dictionary<string, string?> settings)
    {
        using TempDirectory temp = new();
        using FileLoggerProvider files = new(temp.Path, LogLevel.Trace);
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging(logging => Program.ConfigureLogging(logging, configuration, files))
            .BuildServiceProvider();

        return provider.GetRequiredService<ILoggerFactory>().CreateLogger(category).IsEnabled(level);
    }

    [Theory]
    [InlineData("GeminiClient.GeminiApiClient", LogLevel.Debug, true)]
    [InlineData("GeminiClientConsole.AppRunner", LogLevel.Debug, true)]
    [InlineData("GeminiClientConsole.AppRunner", LogLevel.Trace, false)]
    [InlineData("Microsoft.Hosting", LogLevel.Information, false)]
    public void OwnCategories_LogAtDebugEvenWhenTheDefaultIsHigher(string category, LogLevel level, bool expected) =>
        Assert.Equal(expected, IsEnabled(category, level, new() { ["Logging:LogLevel:Default"] = "Warning" }));

    [Fact]
    public void ExplicitConfiguration_CanQuietenOwnCategories() =>
        Assert.False(IsEnabled(
            "GeminiClient.GeminiApiClient",
            LogLevel.Information,
            new() { ["Logging:LogLevel:GeminiClient"] = "Warning" }));

    [Theory]
    [InlineData("GeminiClient.GeminiApiClient")]
    [InlineData("GeminiClientConsole.AppRunner")]
    public void EnableDetailedLogging_OverridesQuieterConfiguration(string category) =>
        Assert.True(IsEnabled(category, LogLevel.Trace, new()
        {
            ["Logging:LogLevel:GeminiClient"] = "Warning",
            ["Logging:LogLevel:GeminiClientConsole"] = "Information",
            ["GeminiSettings:EnableDetailedLogging"] = "true"
        }));

    [Fact]
    public void LogFiles_UseTheGregorianCalendarInEveryCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        using TempDirectory temp = new();

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            using ConversationLogger conversation = new(temp.Path);
            using FileLoggerProvider diagnostics = new(temp.Path);
            string year = DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)[..2];

            Assert.StartsWith($"conversation_{year}", Path.GetFileName(conversation.GetLogFilePath()), StringComparison.Ordinal);
            Assert.StartsWith($"diagnostics_{year}", Path.GetFileName(diagnostics.FilePath!), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
