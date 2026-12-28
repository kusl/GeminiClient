using System.Diagnostics;
using System.Globalization;
using System.Text;
using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;

namespace GeminiClientConsole;

public sealed class AppRunner : IDisposable
{
    private const string WaitingLabel = "Waiting for the model… (Ctrl+C cancels)";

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
    private string _selectedModel = ConsoleModelSelector.FallbackDefault;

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
        ConsoleSafe.WriteLineColored("\n╭─── Streaming Response ───╮", ConsoleColor.Cyan);

        Stopwatch timer = Stopwatch.StartNew();
        StringBuilder buffer = new();
        TimeSpan? timeToFirstToken = null;
        Exception? failure = null;

        await using (Spinner spinner = Spinner.Start(WaitingLabel, showElapsed: true))
        {
            try
            {
                await foreach (string chunk in _geminiClient.StreamGenerateContentAsync(_selectedModel, _chatHistory, cancellationToken))
                {
                    if (timeToFirstToken is null)
                    {
                        timeToFirstToken = timer.Elapsed;
                        await spinner.DisposeAsync();
                        ConsoleSafe.WriteLineColored($"⚡ First token in {Formatting.Elapsed(timeToFirstToken.Value)}", ConsoleColor.DarkGreen);
                    }

                    Console.Write(chunk);
                    buffer.Append(chunk);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }

        timer.Stop();
        Console.WriteLine();
        ConsoleSafe.WriteLineColored("╰──────────────────────────╯", ConsoleColor.Cyan);

        Complete(prompt, buffer.ToString(), timer.Elapsed, timeToFirstToken, streaming: true, failure, cancellationToken);
    }

    private async Task ProcessStandardAsync(string prompt, CancellationToken cancellationToken)
    {
        _conversationLogger.LogPrompt(prompt, _selectedModel, isStreaming: false);

        Stopwatch timer = Stopwatch.StartNew();
        string? answer = null;
        Exception? failure = null;

        await using (Spinner.Start(WaitingLabel, showElapsed: true))
        {
            try
            {
                answer = await _geminiClient.GenerateContentAsync(_selectedModel, _chatHistory, cancellationToken);
            }
            catch (Exception ex)
            {
                answer = (ex as GeminiApiException)?.PartialText;
                failure = ex;
            }
        }

        timer.Stop();

        if (!string.IsNullOrEmpty(answer))
        {
            ConsoleSafe.WriteLineColored($"\n╭─── Response ── ⏱ {Formatting.Elapsed(timer.Elapsed)} ──╮", ConsoleColor.Cyan);
            Console.WriteLine(answer);
            ConsoleSafe.WriteLineColored("╰──────────────────────────╯", ConsoleColor.Cyan);
        }

        Complete(prompt, answer ?? string.Empty, timer.Elapsed, timeToFirstToken: null, streaming: false, failure, cancellationToken);
    }

    private void Complete(
        string prompt,
        string answer,
        TimeSpan elapsed,
        TimeSpan? timeToFirstToken,
        bool streaming,
        Exception? failure,
        CancellationToken cancellationToken)
    {
        if (answer.Length > 0)
        {
            _chatHistory.Add(new Content { Role = "model", Parts = [new Part { Text = answer }] });
        }
        else
        {
            RollbackLastUserTurn();
        }

        RequestRecord record = new()
        {
            Model = _selectedModel,
            Streaming = streaming,
            Outcome = answer.Length > 0 ? RequestOutcome.Success : RequestOutcome.Empty,
            Elapsed = elapsed,
            TimeToFirstToken = timeToFirstToken,
            PromptLength = prompt.Length,
            ResponseLength = answer.Length
        };

        switch (failure)
        {
            case null when answer.Length == 0:
                ReportEmpty(record);
                break;

            case null:
                _conversationLogger.LogResponse(answer, elapsed, _selectedModel, timeToFirstToken, streaming);
                break;

            case OperationCanceledException when cancellationToken.IsCancellationRequested:
                record = record with { Outcome = RequestOutcome.Cancelled };
                ConsoleSafe.WriteLineColored($"⏹ Request cancelled after {Formatting.Elapsed(elapsed)}.", ConsoleColor.Yellow);
                _conversationLogger.LogCancellation(_selectedModel, prompt, elapsed, answer);
                break;

            default:
                record = record with { Outcome = RequestOutcome.Failed, ErrorCategory = CategoryOf(failure) };
                ReportFailure(failure, prompt, answer, elapsed);
                break;
        }

        _stats.Record(record);

        if (answer.Length > 0 && record.Outcome != RequestOutcome.Cancelled)
        {
            DisplayMetrics(record, answer);
        }
    }

    private static string CategoryOf(Exception failure) =>
        failure is GeminiApiException exception ? exception.Kind.ToString() : failure.GetType().Name;

    private void ReportEmpty(RequestRecord record)
    {
        ConsoleSafe.WriteLineColored(
            $"⚠ No content returned (took {Formatting.Elapsed(record.Elapsed)}). It may have been empty or filtered.",
            ConsoleColor.Yellow);
        _conversationLogger.LogResponse("(no content returned)", record.Elapsed, record.Model, null, record.Streaming);
    }

    private void ReportFailure(Exception failure, string prompt, string partial, TimeSpan elapsed)
    {
        _conversationLogger.LogFailure(failure, _selectedModel, prompt, elapsed, partial);

        if (failure is GeminiApiException exception)
        {
            _logger.LogWarning(exception, "Request to {Model} failed ({Kind})", _selectedModel, exception.Kind);
            ConsoleSafe.WriteLineColored($"{IconFor(exception.Kind)} {exception.Message}", ConsoleColor.Red);

            if (exception.Kind is GeminiErrorKind.RateLimited
                or GeminiErrorKind.ServiceUnavailable
                or GeminiErrorKind.Unauthorized
                or GeminiErrorKind.NotFound)
            {
                ConsoleSafe.WriteLineColored("   💡 Tip: use the 'model' command to switch to a different model.", ConsoleColor.DarkGray);
            }
        }
        else
        {
            _logger.LogError(failure, "Unexpected error during generation for {Model}", _selectedModel);
            ConsoleSafe.WriteLineColored($"❌ Unexpected error: {failure.Message}", ConsoleColor.Red);
        }

        if (partial.Length > 0)
        {
            ConsoleSafe.WriteLineColored(
                "   💡 This answer is incomplete. It stays in the conversation, so you can ask the model to continue.",
                ConsoleColor.DarkGray);
        }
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
        GeminiErrorKind.Incomplete => "✂",
        _ => "❌"
    };

    private void DisplayMetrics(RequestRecord record, string answer)
    {
        int tokens = Formatting.EstimateTokens(record.ResponseLength);

        ConsoleSafe.SetColor(ConsoleColor.DarkGray);
        Console.WriteLine(record.Streaming ? "📊 Streaming Performance:" : "📊 Performance:");

        if (record.TimeToFirstToken is { } ttft)
        {
            Console.WriteLine($"   └─ Time to first token : {Formatting.Elapsed(ttft)}");
        }

        Console.WriteLine($"   └─ Total time          : {Formatting.Elapsed(record.Elapsed)}");
        Console.WriteLine($"   └─ Words / characters  : {Formatting.CountWords(answer)} / {record.ResponseLength:N0}");
        Console.WriteLine(record.TokensPerSecond is { } speed
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"   └─ Est. tokens / speed : ~{tokens} / {speed:F1} tok/s{(record.Streaming ? " after the first token" : string.Empty)} {SpeedBar(speed)}")
            : $"   └─ Est. tokens         : ~{tokens}");

        if (record.IsSuccess && _stats.SuccessCount > 1 && _stats.AverageSuccessTime is { } average)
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

        ConsoleSafe.WriteLineColored(
            _chatHistory.Count > 0
                ? $"(model: {_selectedModel} · context: {CountTurns()} turn(s))"
                : $"(model: {_selectedModel})",
            ConsoleColor.DarkGray);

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
