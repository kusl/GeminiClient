using System.Text;
using GeminiClientConsole;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GeminiClient.Tests;

public sealed class FileLoggerProviderTests
{
    private static string ReadAll(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Constructor_CreatesTheDiagnosticsFile()
    {
        using TempDirectory temp = new();
        string nested = Path.Combine(temp.Path, "logs");

        using FileLoggerProvider provider = new(nested);

        Assert.NotNull(provider.FilePath);
        Assert.True(File.Exists(provider.FilePath));
        Assert.Equal(nested, Path.GetDirectoryName(provider.FilePath));
        Assert.StartsWith("diagnostics_", Path.GetFileName(provider.FilePath!), StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_DegradesQuietlyWhenTheDirectoryIsUnusable()
    {
        using TempDirectory temp = new();
        string blocker = Path.Combine(temp.Path, "not-a-directory");
        File.WriteAllText(blocker, "x");

        using FileLoggerProvider provider = new(blocker);

        Assert.Null(provider.FilePath);
        provider.CreateLogger("test").LogError("this must not throw");
    }

    [Fact]
    public void Logger_WritesEntriesAboveTheMinimumLevel()
    {
        using TempDirectory temp = new();
        using FileLoggerProvider provider = new(temp.Path, LogLevel.Information);
        ILogger logger = provider.CreateLogger("GeminiClient.Tests.Category");

        logger.LogTrace("trace-message");
        logger.LogDebug("debug-message");
        logger.LogInformation("info-message");
        logger.LogWarning("warn-message");

        string text = ReadAll(provider.FilePath!);

        Assert.DoesNotContain("trace-message", text, StringComparison.Ordinal);
        Assert.DoesNotContain("debug-message", text, StringComparison.Ordinal);
        Assert.Contains("INFORMATION GeminiClient.Tests.Category — info-message", text, StringComparison.Ordinal);
        Assert.Contains("WARNING GeminiClient.Tests.Category — warn-message", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Logger_IncludesExceptionDetail()
    {
        using TempDirectory temp = new();
        using FileLoggerProvider provider = new(temp.Path, LogLevel.Trace);
        ILogger logger = provider.CreateLogger("cat");

        logger.LogError(new InvalidOperationException("kaboom"), "operation failed");

        string text = ReadAll(provider.FilePath!);

        Assert.Contains("ERROR cat — operation failed", text, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: kaboom", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LogLevel.Trace, LogLevel.Trace, true)]
    [InlineData(LogLevel.Information, LogLevel.Debug, false)]
    [InlineData(LogLevel.Information, LogLevel.Critical, true)]
    [InlineData(LogLevel.Trace, LogLevel.None, false)]
    public void IsEnabled_RespectsTheMinimumLevel(LogLevel minimum, LogLevel requested, bool expected)
    {
        using TempDirectory temp = new();
        using FileLoggerProvider provider = new(temp.Path, minimum);

        Assert.Equal(expected, provider.CreateLogger("cat").IsEnabled(requested));
    }

    [Fact]
    public void BeginScope_IsANoOp()
    {
        using TempDirectory temp = new();
        using FileLoggerProvider provider = new(temp.Path);

        Assert.Null(provider.CreateLogger("cat").BeginScope("state"));
    }

    [Fact]
    public void Dispose_StopsFurtherWrites()
    {
        using TempDirectory temp = new();
        FileLoggerProvider provider = new(temp.Path, LogLevel.Trace);
        ILogger logger = provider.CreateLogger("cat");
        string path = provider.FilePath!;

        logger.LogInformation("before-dispose");
        provider.Dispose();
        provider.Dispose();
        logger.LogInformation("after-dispose");

        string text = ReadAll(path);

        Assert.Contains("before-dispose", text, StringComparison.Ordinal);
        Assert.DoesNotContain("after-dispose", text, StringComparison.Ordinal);
    }
}
