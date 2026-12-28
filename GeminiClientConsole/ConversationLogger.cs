using System.Globalization;
using System.Text;
using GeminiClient;

namespace GeminiClientConsole;

public sealed class ConversationLogger : IDisposable
{
    public const string Rule = "────────────────────────────────────────────────────────────";
    public const string Banner = "════════════════════════════════════════════════════════════";

    private readonly string _logDirectory;
    private readonly string _sessionLogPath;
    private readonly StreamWriter _logWriter;
    private readonly Lock _gate = new();
    private bool _disposed;

    public ConversationLogger(string? customDirectory = null)
    {
        _logDirectory = customDirectory ?? AppPaths.LogDirectory();

        try
        {
            Directory.CreateDirectory(_logDirectory);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to create log directory: {_logDirectory}", ex);
        }

        _sessionLogPath = Path.Combine(
            _logDirectory,
            string.Create(CultureInfo.InvariantCulture, $"conversation_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.txt"));

        try
        {
            _logWriter = new StreamWriter(_sessionLogPath, append: true, Encoding.UTF8) { AutoFlush = true };
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to create log file: {_sessionLogPath}", ex);
        }

        WriteSessionHeader();
    }

    public string GetLogFilePath() => _sessionLogPath;

    public string GetLogDirectory() => _logDirectory;

    public void LogPrompt(string prompt, string modelName, bool isStreaming)
    {
        if (string.IsNullOrEmpty(prompt) || string.IsNullOrEmpty(modelName))
        {
            return;
        }

        StringBuilder entry = new();
        entry.AppendLine(CultureInfo.InvariantCulture, $"[{Now()}] PROMPT");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Model: {modelName}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Mode: {(isStreaming ? "Streaming" : "Standard")}");
        entry.AppendLine(Rule);
        entry.AppendLine(prompt);
        entry.AppendLine(Rule);
        entry.AppendLine();
        Write(entry.ToString());
    }

    public void LogResponse(
        string response,
        TimeSpan elapsed,
        string modelName,
        TimeSpan? timeToFirstToken = null,
        bool streaming = false)
    {
        if (string.IsNullOrEmpty(response) || string.IsNullOrEmpty(modelName))
        {
            return;
        }

        StringBuilder entry = new();
        entry.AppendLine(CultureInfo.InvariantCulture, $"[{Now()}] RESPONSE");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Model: {modelName}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Mode: {(streaming ? "Streaming" : "Standard")}");

        if (timeToFirstToken is { } ttft)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Time to First Token: {Formatting.Elapsed(ttft)}");
        }

        entry.AppendLine(CultureInfo.InvariantCulture, $"Elapsed Time: {Formatting.Elapsed(elapsed)}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Characters: {response.Length:N0}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Words: {Formatting.CountWords(response):N0}");
        entry.AppendLine(Rule);
        entry.AppendLine(response);
        entry.AppendLine(Rule);
        entry.AppendLine();
        Write(entry.ToString());
    }

    public void LogFailure(
        Exception exception,
        string modelName,
        string? prompt,
        TimeSpan elapsed,
        string? partialResponse = null)
    {
        if (exception is null || string.IsNullOrEmpty(modelName))
        {
            return;
        }

        StringBuilder entry = new();
        entry.AppendLine(CultureInfo.InvariantCulture, $"[{Now()}] FAILURE");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Model: {modelName}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Time to Failure: {Formatting.Elapsed(elapsed)}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Error Type: {exception.GetType().Name}");

        if (exception is GeminiApiException apiException)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Kind: {apiException.Kind}");

            if (apiException.StatusCode is { } status)
            {
                entry.AppendLine(CultureInfo.InvariantCulture, $"HTTP Status: {(int)status} {status}");
            }

            if (!string.IsNullOrEmpty(apiException.ApiStatus))
            {
                entry.AppendLine(CultureInfo.InvariantCulture, $"API Status: {apiException.ApiStatus}");
            }

            if (apiException.RetryAfter is { } retry)
            {
                entry.AppendLine(CultureInfo.InvariantCulture, $"Retry After: {Formatting.Elapsed(retry)}");
            }

            entry.AppendLine(CultureInfo.InvariantCulture, $"Transient: {apiException.IsTransient} | QuotaZero: {apiException.IsQuotaZero}");
        }

        entry.AppendLine(CultureInfo.InvariantCulture, $"Message: {exception.Message}");

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            entry.AppendLine("Original Prompt:");
            entry.AppendLine(prompt);
        }

        AppendPartialResponse(entry, partialResponse);

        if (exception.InnerException is not null)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Inner Exception: {exception.InnerException.GetType().Name}: {exception.InnerException.Message}");
        }

        entry.AppendLine("Stack Trace:");
        entry.AppendLine(exception.StackTrace ?? "(none)");
        entry.AppendLine(Rule);
        entry.AppendLine();
        Write(entry.ToString());
    }

    public void LogCancellation(string modelName, string? prompt, TimeSpan elapsed, string? partialResponse = null)
    {
        StringBuilder entry = new();
        entry.AppendLine(CultureInfo.InvariantCulture, $"[{Now()}] CANCELLED");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Model: {modelName}");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Elapsed Before Cancel: {Formatting.Elapsed(elapsed)}");

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            entry.AppendLine("Original Prompt:");
            entry.AppendLine(prompt);
        }

        AppendPartialResponse(entry, partialResponse);
        entry.AppendLine(Rule);
        entry.AppendLine();
        Write(entry.ToString());
    }

    public void LogCommand(string command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return;
        }

        Write($"[{Now()}] COMMAND: {command}{Environment.NewLine}{Environment.NewLine}");
    }

    public void LogSessionStats(SessionStatistics stats)
    {
        ArgumentNullException.ThrowIfNull(stats);

        StringBuilder entry = new();
        entry.AppendLine(CultureInfo.InvariantCulture, $"[{Now()}] SESSION STATISTICS");
        entry.AppendLine(Rule);
        entry.AppendLine(CultureInfo.InvariantCulture, $"Attempts: {stats.TotalAttempts} (success {stats.SuccessCount}, failed {stats.FailureCount}, cancelled {stats.CancelledCount}, empty {stats.EmptyCount})");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Success Rate: {stats.SuccessRate:P0}");

        if (stats.AverageSuccessTime is { } average)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Response Time (success): avg {Formatting.Elapsed(average)}, fastest {Formatting.Elapsed(stats.FastestSuccessTime!.Value)}, slowest {Formatting.Elapsed(stats.SlowestSuccessTime!.Value)}");
        }

        if (stats.AverageTimeToFirstToken is { } ttft)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Avg Time to First Token: {Formatting.Elapsed(ttft)}");
        }

        if (stats.FailureCount > 0 && stats.AverageFailureTime is { } averageFailure)
        {
            entry.AppendLine(CultureInfo.InvariantCulture, $"Avg Time to Failure: {Formatting.Elapsed(averageFailure)}");
        }

        entry.AppendLine(CultureInfo.InvariantCulture, $"Total Output: {stats.TotalResponseCharacters:N0} characters");
        entry.AppendLine(CultureInfo.InvariantCulture, $"Session Duration: {Formatting.Elapsed(stats.SessionDuration)}");

        if (stats.FailureCategories.Count > 0)
        {
            entry.AppendLine();
            entry.AppendLine("Failures by type:");
            foreach (KeyValuePair<string, int> failure in stats.FailureCategories.OrderByDescending(x => x.Value))
            {
                entry.AppendLine(CultureInfo.InvariantCulture, $"  - {failure.Key}: {failure.Value}");
            }
        }

        entry.AppendLine();
        entry.AppendLine("Model usage:");
        foreach (ModelUsage usage in stats.ModelUsage)
        {
            string suffix = usage.AverageSuccessTime is { } value ? $", avg {Formatting.Elapsed(value)}" : string.Empty;
            entry.AppendLine(CultureInfo.InvariantCulture, $"  - {usage.Model}: {usage.Attempts} attempt(s), {usage.Successes} ok{suffix}");
        }

        entry.AppendLine(Rule);
        entry.AppendLine();
        Write(entry.ToString());
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _logWriter.WriteLine();
                _logWriter.WriteLine(Banner);
                _logWriter.WriteLine($"Session Ended: {Now()}");
                _logWriter.WriteLine(Banner);
                _logWriter.Flush();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error writing session footer: {ex.Message}");
            }
            finally
            {
                _logWriter.Dispose();
                _disposed = true;
            }
        }
    }

    private static void AppendPartialResponse(StringBuilder entry, string? partialResponse)
    {
        if (string.IsNullOrEmpty(partialResponse))
        {
            return;
        }

        entry.AppendLine(CultureInfo.InvariantCulture, $"Partial Response ({partialResponse.Length:N0} characters):");
        entry.AppendLine(partialResponse);
    }

    private void WriteSessionHeader()
    {
        StringBuilder header = new();
        header.AppendLine(Banner);
        header.AppendLine("           GEMINI CONVERSATION LOG");
        header.AppendLine(Banner);
        header.AppendLine(CultureInfo.InvariantCulture, $"Session Started: {Now()}");
        header.AppendLine(CultureInfo.InvariantCulture, $"Log File: {_sessionLogPath}");
        header.AppendLine(Banner);
        header.AppendLine();
        Write(header.ToString());
    }

    private void Write(string content)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _logWriter.Write(content);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to write to log file: {ex.Message}");
            }
        }
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
