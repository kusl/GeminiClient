using System.Net;
using System.Text;
using GeminiClient;
using GeminiClientConsole;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ConversationLoggerTests
{
    private static string ReadAll(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Constructor_CreatesDirectoryAndHeader()
    {
        using TempDirectory temp = new();
        string nested = Path.Combine(temp.Path, "nested", "logs");

        using ConversationLogger logger = new(nested);

        Assert.True(Directory.Exists(nested));
        Assert.Equal(nested, logger.GetLogDirectory());
        Assert.True(File.Exists(logger.GetLogFilePath()));

        string text = ReadAll(logger.GetLogFilePath());
        Assert.Contains("GEMINI CONVERSATION LOG", text, StringComparison.Ordinal);
        Assert.Contains("Session Started:", text, StringComparison.Ordinal);
        Assert.Contains(logger.GetLogFilePath(), text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogFilePath_LivesInsideTheRequestedDirectory()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        Assert.Equal(temp.Path, Path.GetDirectoryName(logger.GetLogFilePath()));
        Assert.StartsWith("conversation_", Path.GetFileName(logger.GetLogFilePath()), StringComparison.Ordinal);
        Assert.EndsWith(".txt", logger.GetLogFilePath(), StringComparison.Ordinal);
    }

    [Fact]
    public void LogPrompt_RecordsModelModeAndText()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogPrompt("what is the time", "gemini-2.5-flash", isStreaming: true);
        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("] PROMPT", text, StringComparison.Ordinal);
        Assert.Contains("Model: gemini-2.5-flash", text, StringComparison.Ordinal);
        Assert.Contains("Mode: Streaming", text, StringComparison.Ordinal);
        Assert.Contains("what is the time", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "gemini-2.5-flash")]
    [InlineData("prompt", "")]
    public void LogPrompt_IgnoresIncompleteEntries(string prompt, string model)
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogPrompt(prompt, model, isStreaming: false);

        Assert.DoesNotContain("] PROMPT", ReadAll(logger.GetLogFilePath()), StringComparison.Ordinal);
    }

    [Fact]
    public void LogResponse_RecordsTimingAndCounts()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogResponse(
            "hello there friend",
            TimeSpan.FromSeconds(1.5),
            "gemini-2.5-flash",
            TimeSpan.FromMilliseconds(250),
            streaming: true);

        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("] RESPONSE", text, StringComparison.Ordinal);
        Assert.Contains("Time to First Token: 250ms", text, StringComparison.Ordinal);
        Assert.Contains("Elapsed Time: 1.50s", text, StringComparison.Ordinal);
        Assert.Contains("Characters: 18", text, StringComparison.Ordinal);
        Assert.Contains("Words: 3", text, StringComparison.Ordinal);
        Assert.Contains("hello there friend", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogResponse_OmitsFirstTokenLineWhenUnknown()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogResponse("body", TimeSpan.FromSeconds(2), "gemini-2.5-flash");

        Assert.DoesNotContain("Time to First Token", ReadAll(logger.GetLogFilePath()), StringComparison.Ordinal);
    }

    [Fact]
    public void LogFailure_RecordsTypedErrorDetail()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        GeminiApiException error = new(
            "Rate limit reached.",
            GeminiErrorKind.RateLimited,
            HttpStatusCode.TooManyRequests,
            "RESOURCE_EXHAUSTED",
            TimeSpan.FromSeconds(42),
            isTransient: true,
            isQuotaZero: false,
            new InvalidOperationException("inner detail"));

        logger.LogFailure(error, "gemini-2.5-flash", "the prompt", TimeSpan.FromSeconds(3));
        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("] FAILURE", text, StringComparison.Ordinal);
        Assert.Contains("Error Type: GeminiApiException", text, StringComparison.Ordinal);
        Assert.Contains("Kind: RateLimited", text, StringComparison.Ordinal);
        Assert.Contains("HTTP Status: 429 TooManyRequests", text, StringComparison.Ordinal);
        Assert.Contains("API Status: RESOURCE_EXHAUSTED", text, StringComparison.Ordinal);
        Assert.Contains("Retry After: 42.00s", text, StringComparison.Ordinal);
        Assert.Contains("Transient: True | QuotaZero: False", text, StringComparison.Ordinal);
        Assert.Contains("Inner Exception: InvalidOperationException: inner detail", text, StringComparison.Ordinal);
        Assert.Contains("Original Prompt:", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogFailure_HandlesPlainExceptions()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogFailure(new InvalidOperationException("boom"), "gemini-2.5-flash", null, TimeSpan.FromSeconds(1));
        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("Error Type: InvalidOperationException", text, StringComparison.Ordinal);
        Assert.Contains("Message: boom", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Kind:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Original Prompt:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Partial Response", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogCancellation_RecordsElapsedAndPrompt()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogCancellation("gemini-2.5-flash", "abandoned prompt", TimeSpan.FromMilliseconds(750), "half an answer");
        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("] CANCELLED", text, StringComparison.Ordinal);
        Assert.Contains("Elapsed Before Cancel: 750ms", text, StringComparison.Ordinal);
        Assert.Contains("abandoned prompt", text, StringComparison.Ordinal);
        Assert.Contains("half an answer", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogCommand_RecordsTheCommand()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        logger.LogCommand("model");
        logger.LogCommand("");

        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("COMMAND: model", text, StringComparison.Ordinal);
        Assert.Equal(1, text.Split("COMMAND:").Length - 1);
    }

    [Fact]
    public void LogSessionStats_SummarisesTheSession()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        SessionStatistics stats = new();
        stats.Record(new RequestRecord
        {
            Model = "gemini-2.5-flash",
            Streaming = true,
            Outcome = RequestOutcome.Success,
            Elapsed = TimeSpan.FromSeconds(2),
            TimeToFirstToken = TimeSpan.FromMilliseconds(300),
            ResponseLength = 1234
        });
        stats.Record(new RequestRecord
        {
            Model = "gemini-2.5-pro",
            Streaming = false,
            Outcome = RequestOutcome.Failed,
            Elapsed = TimeSpan.FromSeconds(5),
            ErrorCategory = "RateLimited"
        });

        logger.LogSessionStats(stats);
        string text = ReadAll(logger.GetLogFilePath());

        Assert.Contains("] SESSION STATISTICS", text, StringComparison.Ordinal);
        Assert.Contains("Attempts: 2 (success 1, failed 1, cancelled 0, empty 0)", text, StringComparison.Ordinal);
        Assert.Contains("Avg Time to First Token: 300ms", text, StringComparison.Ordinal);
        Assert.Contains("Avg Time to Failure: 5.00s", text, StringComparison.Ordinal);
        Assert.Contains("Failures by type:", text, StringComparison.Ordinal);
        Assert.Contains("- RateLimited: 1", text, StringComparison.Ordinal);
        Assert.Contains("Model usage:", text, StringComparison.Ordinal);
        Assert.Contains("- gemini-2.5-flash: 1 attempt(s), 1 ok", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogSessionStats_RejectsNull()
    {
        using TempDirectory temp = new();
        using ConversationLogger logger = new(temp.Path);

        Assert.Throws<ArgumentNullException>(() => logger.LogSessionStats(null!));
    }

    [Fact]
    public void Dispose_WritesFooterAndStopsFurtherWrites()
    {
        using TempDirectory temp = new();
        ConversationLogger logger = new(temp.Path);
        string path = logger.GetLogFilePath();

        logger.Dispose();
        logger.Dispose();
        logger.LogCommand("after-dispose");

        string text = ReadAll(path);

        Assert.Contains("Session Ended:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("after-dispose", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_ReportsUnusableDirectories()
    {
        using TempDirectory temp = new();
        string blocker = Path.Combine(temp.Path, "not-a-directory");
        File.WriteAllText(blocker, "x");

        Assert.Throws<InvalidOperationException>(() => new ConversationLogger(blocker));
    }
}
