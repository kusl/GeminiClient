using System.Diagnostics;
using System.Globalization;
using System.Text;
using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;

namespace GeminiClientConsole;

public sealed class AppRunner : IDisposable
{
    public const string DefaultModel = "gemini-2.5-flash";

    private readonly IGeminiApiClient _geminiClient;
    private readonly IEnvironmentContextService _contextService;
    private readonly ILogger<AppRunner> _logger;
    private readonly ConsoleModelSelector _modelSelector;
    private readonly ConversationLogger _conversationLogger;
    private readonly PromptReader _promptReader;

    private readonly SessionStatistics _stats = new();
    private readonly List<Content> _chatHistory = [];
    private readonly CancellationTokenSource _appCts = new();

    private volatile CancellationTokenSource? _requestCts;
    private bool _streamingEnabled = true;
    private bool _disposed;
    private string _selectedModel = DefaultModel;

    public AppRunner(
        IGeminiApiClient geminiClient,
        IEnvironmentContextService contextService,
        ILogger<AppRunner> logger,
        ConsoleModelSelector modelSelector,
        ConversationLogger conversationLogger,
        PromptReader promptReader)
    {
        _geminiClient = geminiClient ?? throw new ArgumentNullException(nameof(geminiClient));
        _contextService = contextService ?? throw new ArgumentNullException(nameof(contextService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _modelSelector = modelSelector ?? throw new ArgumentNullException(nameof(modelSelector));
        _conversationLogger = conversationLogger ?? throw new ArgumentNullException(nameof(conversationLogger));
        _promptReader = promptReader ?? throw new ArgumentNullException(nameof(promptReader));
    }

    public async Task RunAsync()
    {
        _logger.LogInformation("Application starting");
        Console.CancelKeyPress += OnCancelKeyPress;

        try
        {
            PrintBanner();
            _selectedModel = await _modelSelector.SelectInitialModelAsync(_appCts.Token);
            ConsoleSafe.WriteLineColored($"\n✓ Using model: {_selectedModel}", ConsoleColor.Green);
            _logger.LogInformation(
                "Session ready: model {Model}, context sections {Sections}",
                _selectedModel, ContextSectionNames.Format(_contextService.Sections));

            while (!_appCts.IsCancellationRequested)
            {
                if (await ReadPromptAsync() is not { } prompt)
                {
                    break;
                }

                string input = prompt.Text;
                if (input.Length == 0)
                {
                    ConsoleSafe.WriteLineColored("⚠ Prompt cannot be empty. Type a message or 'help'.", ConsoleColor.Yellow);
                    continue;
                }

                (bool handled, bool exit) = prompt.IsBlock ? (false, false) : await HandleCommandAsync(input);
                if (handled)
                {
                    if (exit)
                    {
                        break;
                    }

                    continue;
                }

                await SendAsync(input);
            }
        }
        finally
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
            DisplaySessionSummary();
            Console.WriteLine("\nGoodbye! 👋");
            _logger.LogInformation("Application finished");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        TryCancel(_appCts);
        _appCts.Dispose();
    }

    public bool Interrupt()
    {
        if (_appCts.IsCancellationRequested)
        {
            return false;
        }

        if (_requestCts is { IsCancellationRequested: false } requestCts)
        {
            ConsoleSafe.WriteLineColored("\n⏹ Cancelling current request… (press Ctrl+C again to exit)", ConsoleColor.Yellow);
            TryCancel(requestCts);
            return true;
        }

        ConsoleSafe.WriteLineColored("\n⏹ Shutting down…", ConsoleColor.Yellow);
        TryCancel(_appCts);
        return true;
    }

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e) => e.Cancel = Interrupt();

    private static void TryCancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<PromptInput?> ReadPromptAsync()
    {
        PrintPrompt();
        PromptInput? input = await _promptReader.ReadAsync(_appCts.Token);

        while (input is { IsBlock: true } block)
        {
            PrintBlockPrompt(block);
            if (await _promptReader.ReadAsync(_appCts.Token) is not { } reply)
            {
                return null;
            }

            switch (reply.AsBlockReply())
            {
                case BlockReply.Send:
                    return block;

                case BlockReply.Exit:
                    return reply;

                case BlockReply.Discard:
                    _conversationLogger.LogCommand($"cancel ({block.LineCount} lines discarded)");
                    ConsoleSafe.WriteLineColored($"🗑 Discarded {block.LineCount:N0} lines. Nothing was sent.", ConsoleColor.Yellow);
                    PrintPrompt();
                    input = await _promptReader.ReadAsync(_appCts.Token);
                    break;

                default:
                    input = block.Append(reply);
                    break;
            }
        }

        return input;
    }

    private async Task<(bool Handled, bool Exit)> HandleCommandAsync(string input)
    {
        if (ContextCommand.TryParse(input, out ContextCommand contextCommand))
        {
            HandleContextCommand(contextCommand, input);
            return (true, false);
        }

        switch (input.ToLowerInvariant())
        {
            case "exit":
            case "quit":
                _conversationLogger.LogCommand("exit");
                return (true, true);

            case "reset":
                _conversationLogger.LogCommand("reset");
                _chatHistory.Clear();
                ConsoleSafe.WriteLineColored("✨ Conversation context cleared. Starting fresh.", ConsoleColor.Green);
                return (true, false);

            case "model":
                _conversationLogger.LogCommand("model");
                _selectedModel = await _modelSelector.SelectModelInteractivelyAsync(_appCts.Token);
                ConsoleSafe.WriteLineColored($"✓ Using model: {_selectedModel}", ConsoleColor.Green);
                return (true, false);

            case "stats":
                _conversationLogger.LogCommand("stats");
                DisplaySessionSummary();
                return (true, false);

            case "log":
                _conversationLogger.LogCommand("log");
                OpenLogLocation();
                return (true, false);

            case "stream":
                _streamingEnabled = !_streamingEnabled;
                _conversationLogger.LogCommand($"stream ({(_streamingEnabled ? "on" : "off")})");
                ConsoleSafe.WriteLineColored($"✓ Streaming {(_streamingEnabled ? "enabled" : "disabled")}.", ConsoleColor.Green);
                return (true, false);

            case "help":
            case "?":
                _conversationLogger.LogCommand("help");
                PrintHelp();
                return (true, false);

            default:
                return (false, false);
        }
    }

    private void HandleContextCommand(ContextCommand command, string input)
    {
        if (command.Action == ContextAction.Invalid)
        {
            _conversationLogger.LogCommand($"{input} (not understood)");
            ConsoleSafe.WriteLineColored(
                $"❌ Use 'context enable <section>' or 'context disable <section>' with: {ContextSectionNames.Choices}.",
                ConsoleColor.Red);
            return;
        }

        _contextService.Sections = command.ApplyTo(_contextService.Sections);

        string enabled = ContextSectionNames.Format(_contextService.Sections);
        _conversationLogger.LogCommand($"context {command.Action.ToString().ToLowerInvariant()} (sending: {enabled})");
        _logger.LogInformation("Context {Action}: now sending {Sections}", command.Action, enabled);

        if (command.Action == ContextAction.Show)
        {
            ShowContext();
        }
        else
        {
            ConsoleSafe.WriteLineColored($"✓ Sent with every prompt: {enabled}.", ConsoleColor.Green);
        }
    }

    private void ShowContext()
    {
        ConsoleSafe.WriteLineColored("\n🧭 Environment context sections:", ConsoleColor.Cyan);
        foreach (ContextSections section in ContextSectionNames.Individual)
        {
            string state = _contextService.Sections.HasFlag(section) ? "on " : "off";
            Console.WriteLine($"  [{state}] {ContextSectionNames.Format(section),-8} — {ContextSectionNames.Describe(section)}");
        }

        string? instruction = _contextService.GetSystemInstruction(_selectedModel)?.Parts.FirstOrDefault()?.Text;
        ConsoleSafe.WriteLineColored(
            instruction is null
                ? "\nNothing about your environment is sent."
                : "\nThis is the text sent with your next prompt; the time is read again when it is sent:\n",
            ConsoleColor.Cyan);

        if (instruction is not null)
        {
            Console.WriteLine(instruction);
        }

        ConsoleSafe.WriteLineColored("Change it with: context enable <section> · context disable <section>", ConsoleColor.DarkGray);
    }

    private async Task SendAsync(string prompt)
    {
        _chatHistory.Add(new Content { Role = "user", Parts = [new Part { Text = prompt }] });

        using CancellationTokenSource requestCts = CancellationTokenSource.CreateLinkedTokenSource(_appCts.Token);
        _requestCts = requestCts;

        try
        {
            await _promptReader.BufferWhileAsync(
                _streamingEnabled
                    ? ProcessStreamingAsync(prompt, requestCts.Token)
                    : ProcessStandardAsync(prompt, requestCts.Token));
        }
        finally
        {
            _requestCts = null;
        }

        if (requestCts.IsCancellationRequested)
        {
            await DiscardTypedAheadAsync();
        }
    }

    private async Task DiscardTypedAheadAsync()
    {
        int discarded = await _promptReader.DiscardWaitingAsync(_appCts.Token);
        if (discarded == 0)
        {
            return;
        }

        _conversationLogger.LogCommand($"(discarded {discarded} characters entered during the cancelled request)");
        _logger.LogInformation("Discarded {Characters} characters entered during the cancelled request", discarded);
        ConsoleSafe.WriteLineColored("🗑 Discarded what was typed or pasted during the request.", ConsoleColor.Yellow);
    }

    private async Task ProcessStreamingAsync(string prompt, CancellationToken cancellationToken)
    {
        _conversationLogger.LogPrompt(prompt, _selectedModel, isStreaming: true);

        Stopwatch timer = Stopwatch.StartNew();
        StringBuilder buffer = new();
        TimeSpan? timeToFirstToken = null;
        bool anyChunk = false;

        ConsoleSafe.WriteLineColored("\nWaiting for the model… (Ctrl+C cancels)", ConsoleColor.DarkGray);
        ConsoleSafe.WriteLineColored("╭─── Streaming Response ───╮", ConsoleColor.Cyan);

        try
        {
            await foreach (string chunk in _geminiClient.StreamGenerateContentAsync(_selectedModel, _chatHistory, cancellationToken))
            {
                if (!anyChunk)
                {
                    anyChunk = true;
                    timeToFirstToken = timer.Elapsed;
                    ConsoleSafe.WriteLineColored($"⚡ First token in {Formatting.Elapsed(timeToFirstToken.Value)}", ConsoleColor.DarkGreen);
                }

                Console.Write(chunk);
                buffer.Append(chunk);
            }

            timer.Stop();
            EndStreamFrame();

            string complete = buffer.ToString();
            if (!anyChunk || complete.Length == 0)
            {
                RollbackLastUserTurn();
                RecordEmpty(prompt, timer.Elapsed, streaming: true);
                return;
            }

            _chatHistory.Add(new Content { Role = "model", Parts = [new Part { Text = complete }] });
            _conversationLogger.LogResponse(complete, timer.Elapsed, _selectedModel, timeToFirstToken, streaming: true);

            RequestRecord record = new()
            {
                Model = _selectedModel,
                Streaming = true,
                Outcome = RequestOutcome.Success,
                Elapsed = timer.Elapsed,
                TimeToFirstToken = timeToFirstToken,
                PromptLength = prompt.Length,
                ResponseLength = complete.Length
            };

            _stats.Record(record);
            DisplayMetrics("Streaming Performance", record, complete);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            timer.Stop();
            EndStreamFrame();
            HandleCancellation(prompt, timer.Elapsed, buffer, timeToFirstToken, streaming: true, anyChunk);
        }
        catch (GeminiApiException ex)
        {
            timer.Stop();
            EndStreamFrame();
            HandleApiFailure(ex, prompt, timer.Elapsed, streaming: true);
        }
        catch (Exception ex)
        {
            timer.Stop();
            EndStreamFrame();
            HandleUnexpectedFailure(ex, prompt, timer.Elapsed, streaming: true);
        }
    }

    private async Task ProcessStandardAsync(string prompt, CancellationToken cancellationToken)
    {
        _conversationLogger.LogPrompt(prompt, _selectedModel, isStreaming: false);

        using CancellationTokenSource spinnerCts = new();
        Task spinner = Spinner.RunAsync("Generating… (Ctrl+C cancels)", spinnerCts.Token, showElapsed: true);
        Stopwatch timer = Stopwatch.StartNew();

        try
        {
            string? result = await _geminiClient.GenerateContentAsync(_selectedModel, _chatHistory, cancellationToken);
            timer.Stop();
            await Spinner.StopAsync(spinnerCts, spinner);

            if (string.IsNullOrEmpty(result))
            {
                RollbackLastUserTurn();
                RecordEmpty(prompt, timer.Elapsed, streaming: false);
                return;
            }

            _chatHistory.Add(new Content { Role = "model", Parts = [new Part { Text = result }] });
            _conversationLogger.LogResponse(result, timer.Elapsed, _selectedModel);

            RequestRecord record = new()
            {
                Model = _selectedModel,
                Streaming = false,
                Outcome = RequestOutcome.Success,
                Elapsed = timer.Elapsed,
                PromptLength = prompt.Length,
                ResponseLength = result.Length
            };

            _stats.Record(record);
            DisplayResponse(result, record);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            timer.Stop();
            await Spinner.StopAsync(spinnerCts, spinner);
            HandleCancellation(prompt, timer.Elapsed, new StringBuilder(), null, streaming: false, anyChunk: false);
        }
        catch (GeminiApiException ex)
        {
            timer.Stop();
            await Spinner.StopAsync(spinnerCts, spinner);
            HandleApiFailure(ex, prompt, timer.Elapsed, streaming: false);
        }
        catch (Exception ex)
        {
            timer.Stop();
            await Spinner.StopAsync(spinnerCts, spinner);
            HandleUnexpectedFailure(ex, prompt, timer.Elapsed, streaming: false);
        }
    }

    private void HandleCancellation(
        string prompt,
        TimeSpan elapsed,
        StringBuilder partial,
        TimeSpan? timeToFirstToken,
        bool streaming,
        bool anyChunk)
    {
        if (streaming && anyChunk && partial.Length > 0)
        {
            _chatHistory.Add(new Content { Role = "model", Parts = [new Part { Text = partial.ToString() }] });
        }
        else
        {
            RollbackLastUserTurn();
        }

        ConsoleSafe.WriteLineColored($"⏹ Request cancelled after {Formatting.Elapsed(elapsed)}.", ConsoleColor.Yellow);
        _conversationLogger.LogCancellation(_selectedModel, prompt, elapsed);

        _stats.Record(new RequestRecord
        {
            Model = _selectedModel,
            Streaming = streaming,
            Outcome = RequestOutcome.Cancelled,
            Elapsed = elapsed,
            TimeToFirstToken = timeToFirstToken,
            PromptLength = prompt.Length,
            ResponseLength = partial.Length
        });
    }

    private void HandleApiFailure(GeminiApiException exception, string prompt, TimeSpan elapsed, bool streaming)
    {
        RollbackLastUserTurn();

        ConsoleSafe.WriteLineColored($"{IconFor(exception.Kind)} {exception.Message}", ConsoleColor.Red);

        if (exception.RetryAfter is { } retry
            && exception.Kind is GeminiErrorKind.RateLimited or GeminiErrorKind.ServiceUnavailable
            && !exception.IsQuotaZero)
        {
            ConsoleSafe.WriteLineColored(
                string.Create(CultureInfo.InvariantCulture, $"   ↻ Suggested wait: ~{Math.Ceiling(retry.TotalSeconds):0}s"),
                ConsoleColor.DarkYellow);
        }

        if (exception.Kind is GeminiErrorKind.RateLimited
            or GeminiErrorKind.ServiceUnavailable
            or GeminiErrorKind.Unauthorized
            or GeminiErrorKind.NotFound)
        {
            ConsoleSafe.WriteLineColored("   💡 Tip: use the 'model' command to switch to a different model.", ConsoleColor.DarkGray);
        }

        _conversationLogger.LogFailure(exception, _selectedModel, prompt, elapsed);
        _logger.LogWarning(exception, "Request to {Model} failed ({Kind})", _selectedModel, exception.Kind);

        _stats.Record(new RequestRecord
        {
            Model = _selectedModel,
            Streaming = streaming,
            Outcome = RequestOutcome.Failed,
            Elapsed = elapsed,
            PromptLength = prompt.Length,
            ResponseLength = 0,
            ErrorCategory = exception.Kind.ToString()
        });
    }

    private void HandleUnexpectedFailure(Exception exception, string prompt, TimeSpan elapsed, bool streaming)
    {
        RollbackLastUserTurn();
        ConsoleSafe.WriteLineColored($"❌ Unexpected error: {exception.Message}", ConsoleColor.Red);
        _conversationLogger.LogFailure(exception, _selectedModel, prompt, elapsed);
        _logger.LogError(exception, "Unexpected error during generation for {Model}", _selectedModel);

        _stats.Record(new RequestRecord
        {
            Model = _selectedModel,
            Streaming = streaming,
            Outcome = RequestOutcome.Failed,
            Elapsed = elapsed,
            PromptLength = prompt.Length,
            ResponseLength = 0,
            ErrorCategory = exception.GetType().Name
        });
    }

    private void RecordEmpty(string prompt, TimeSpan elapsed, bool streaming)
    {
        ConsoleSafe.WriteLineColored(
            $"⚠ No content returned (took {Formatting.Elapsed(elapsed)}). It may have been empty or filtered.",
            ConsoleColor.Yellow);
        _conversationLogger.LogResponse("(no content returned)", elapsed, _selectedModel, null, streaming);

        _stats.Record(new RequestRecord
        {
            Model = _selectedModel,
            Streaming = streaming,
            Outcome = RequestOutcome.Empty,
            Elapsed = elapsed,
            PromptLength = prompt.Length,
            ResponseLength = 0
        });
    }

    private static string IconFor(GeminiErrorKind kind) => kind switch
    {
        GeminiErrorKind.RateLimited => "⏳",
        GeminiErrorKind.ServiceUnavailable => "🟠",
        GeminiErrorKind.Unauthorized => "🔑",
        GeminiErrorKind.NotFound => "🔍",
        GeminiErrorKind.ContentBlocked => "🚫",
        GeminiErrorKind.Timeout => "⌛",
        GeminiErrorKind.Network => "📡",
        GeminiErrorKind.BadRequest => "✋",
        _ => "❌"
    };

    private static void EndStreamFrame()
    {
        Console.WriteLine();
        ConsoleSafe.WriteLineColored("╰──────────────────────────╯", ConsoleColor.Cyan);
    }

    private void DisplayResponse(string response, RequestRecord record)
    {
        ConsoleSafe.WriteLineColored($"\n╭─── Response ── ⏱ {Formatting.Elapsed(record.Elapsed)} ──╮", ConsoleColor.Cyan);
        Console.WriteLine(response);
        ConsoleSafe.WriteLineColored("╰──────────────────────────╯", ConsoleColor.Cyan);
        DisplayMetrics("Performance", record, response);
    }

    private void DisplayMetrics(string title, RequestRecord record, string responseText)
    {
        int words = Formatting.CountWords(responseText);
        int tokens = Formatting.EstimateTokens(record.ResponseLength);
        double seconds = Math.Max(record.Elapsed.TotalSeconds, 0.001);
        double tokensPerSecond = tokens / seconds;

        ConsoleSafe.SetColor(ConsoleColor.DarkGray);
        Console.WriteLine($"📊 {title}:");

        if (record.Streaming && record.TimeToFirstToken is { } ttft)
        {
            Console.WriteLine($"   └─ Time to first token : {Formatting.Elapsed(ttft)}");
        }

        Console.WriteLine($"   └─ Total time          : {Formatting.Elapsed(record.Elapsed)}");
        Console.WriteLine($"   └─ Words / characters  : {words} / {record.ResponseLength:N0}");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"   └─ Est. tokens / speed : ~{tokens} / {tokensPerSecond:F1} tok/s {SpeedBar(tokensPerSecond)}"));

        if (_stats.SuccessCount > 1 && _stats.AverageSuccessTime is { } average)
        {
            string comparison = record.Elapsed < average ? "🟢 faster than avg" : "🔴 slower than avg";
            Console.WriteLine($"   └─ Session avg         : {Formatting.Elapsed(average)} ({comparison})");
        }

        ConsoleSafe.ResetColor();
    }

    private void DisplaySessionSummary()
    {
        if (_stats.TotalAttempts == 0)
        {
            Console.WriteLine("\n📈 No requests were made this session.");
            return;
        }

        ConsoleSafe.WriteLineColored("\n╔══════ Session Statistics ══════╗", ConsoleColor.Cyan);
        Console.WriteLine($"  📊 Attempts: {_stats.TotalAttempts}  (✅ {_stats.SuccessCount}  ❌ {_stats.FailureCount}  ⏹ {_stats.CancelledCount}  ⚠ {_stats.EmptyCount})");
        Console.WriteLine($"  🎯 Success rate: {_stats.SuccessRate:P0}");

        if (_stats.AverageSuccessTime is { } average)
        {
            Console.WriteLine($"  ⏱  Success time: avg {Formatting.Elapsed(average)} · 🚀 {Formatting.Elapsed(_stats.FastestSuccessTime!.Value)} · 🐌 {Formatting.Elapsed(_stats.SlowestSuccessTime!.Value)}");
        }

        if (_stats.AverageTimeToFirstToken is { } ttft)
        {
            Console.WriteLine($"  ⚡ Avg time to first token: {Formatting.Elapsed(ttft)}");
        }

        if (_stats.FailureCount > 0 && _stats.AverageFailureTime is { } averageFailure)
        {
            Console.WriteLine($"  💥 Avg time to failure: {Formatting.Elapsed(averageFailure)}");
        }

        Console.WriteLine($"  📝 Total output: {_stats.TotalResponseCharacters:N0} characters");
        Console.WriteLine($"  ⏰ Session duration: {Formatting.Elapsed(_stats.SessionDuration)}");
        Console.WriteLine($"  🌊 Streaming: {(_streamingEnabled ? "enabled" : "disabled")}");
        Console.WriteLine($"  💭 Context depth: {CountTurns()} turn(s)");

        IReadOnlyDictionary<string, int> failures = _stats.FailureCategories;
        if (failures.Count > 0)
        {
            Console.WriteLine("\n  ⚠ Failures by type:");
            foreach (KeyValuePair<string, int> failure in failures.OrderByDescending(x => x.Value))
            {
                Console.WriteLine($"     └─ {failure.Key}: {failure.Value}");
            }
        }

        Console.WriteLine("\n  🤖 Models used:");
        foreach (ModelUsage usage in _stats.ModelUsage)
        {
            string suffix = usage.AverageSuccessTime is { } value ? $", avg {Formatting.Elapsed(value)}" : string.Empty;
            Console.WriteLine($"     └─ {usage.Model}: {usage.Attempts} attempt(s), {usage.Successes} ok{suffix}");
        }

        ConsoleSafe.WriteLineColored("╚════════════════════════════════╝", ConsoleColor.Cyan);
        _conversationLogger.LogSessionStats(_stats);
    }

    private void PrintBanner()
    {
        ConsoleSafe.WriteLineColored("╔════════════════════════════════════════╗", ConsoleColor.Cyan);
        ConsoleSafe.WriteLineColored("║        Gemini Client Console           ║", ConsoleColor.Cyan);
        ConsoleSafe.WriteLineColored("╚════════════════════════════════════════╝", ConsoleColor.Cyan);
        ConsoleSafe.WriteLineColored($"📝 Conversation log: {_conversationLogger.GetLogFilePath()}", ConsoleColor.DarkCyan);
    }

    private void PrintPrompt()
    {
        Console.WriteLine();
        ConsoleSafe.WriteLineColored(
            $"Enter a prompt or command (exit · reset · model · context · stats · log · stream[{(_streamingEnabled ? "ON" : "OFF")}] · help):",
            ConsoleColor.DarkGray);

        if (_chatHistory.Count > 0)
        {
            ConsoleSafe.WriteLineColored($"(context: {CountTurns()} turn(s))", ConsoleColor.DarkGray);
        }

        Console.Write("> ");
    }

    private void PrintBlockPrompt(PromptInput block)
    {
        _logger.LogInformation("Holding a block of {Lines} lines, {Characters} characters", block.LineCount, block.Text.Length);
        ConsoleSafe.WriteLineColored(
            $"\n📋 {block.LineCount:N0} lines, {block.Text.Length:N0} characters. Enter sends them as one prompt · type or paste to add more · cancel · exit",
            ConsoleColor.Cyan);
        Console.Write("+ ");
    }

    private static void PrintHelp()
    {
        ConsoleSafe.WriteLineColored("\nAvailable commands:", ConsoleColor.Cyan);
        Console.WriteLine("  exit / quit  — end the session (a summary is printed)");
        Console.WriteLine("  reset        — clear the conversation context");
        Console.WriteLine("  model        — choose a different model");
        Console.WriteLine("  context      — show what is sent about your environment");
        Console.WriteLine("                 (context enable|disable <section> changes it)");
        Console.WriteLine("  stats        — show session statistics so far");
        Console.WriteLine("  log          — open the folder containing the conversation log");
        Console.WriteLine("  stream       — toggle streaming vs. standard responses");
        Console.WriteLine("  help / ?     — show this help");
        Console.WriteLine("Anything else is sent to the model as a prompt.");
        Console.WriteLine("Pasted lines are held as one prompt: Enter sends, 'cancel' discards.");
        Console.WriteLine("Tip: press Ctrl+C to cancel a running request; again to exit.");
    }

    private void OpenLogLocation()
    {
        string directory = _conversationLogger.GetLogDirectory();
        ConsoleSafe.WriteLineColored($"📁 Log folder: {directory}", ConsoleColor.Cyan);
        ConsoleSafe.WriteLineColored($"📝 Current log: {_conversationLogger.GetLogFilePath()}", ConsoleColor.DarkCyan);

        try
        {
            ProcessStartInfo startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true }
                : OperatingSystem.IsMacOS()
                    ? new ProcessStartInfo("open", directory) { UseShellExecute = false }
                    : new ProcessStartInfo("xdg-open", directory) { UseShellExecute = false };

            using Process? process = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not open the log folder");
        }
    }

    private void RollbackLastUserTurn()
    {
        if (_chatHistory.Count > 0 && _chatHistory[^1].Role == "user")
        {
            _chatHistory.RemoveAt(_chatHistory.Count - 1);
        }
    }

    private int CountTurns() => _chatHistory.Count(c => c.Role == "user");

    private static string SpeedBar(double tokensPerSecond)
    {
        int bars = Math.Clamp((int)(tokensPerSecond / 10), 0, 10);
        return "[" + new string('█', bars) + new string('░', 10 - bars) + "]";
    }
}
