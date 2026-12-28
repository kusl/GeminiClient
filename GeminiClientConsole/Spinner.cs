using System.Diagnostics;
using System.Globalization;
using GeminiClient;

namespace GeminiClientConsole;

public sealed class Spinner : IAsyncDisposable
{
    private static readonly TimeSpan s_frameInterval = TimeSpan.FromMilliseconds(100);
    private static readonly string[] s_frames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];

    private readonly CancellationTokenSource _stop = new();
    private readonly Task _drawing;
    private bool _stopped;

    private Spinner(string label, bool showElapsed) =>
        _drawing = ConsoleSafe.CanStyle ? DrawAsync(label, showElapsed, _stop.Token) : Task.CompletedTask;

    public static Spinner Start(string label, bool showElapsed = false) => new(label, showElapsed);

    public static string Render(int frame, string label, TimeSpan? elapsed, int width)
    {
        string suffix = elapsed is { } time
            ? string.Create(CultureInfo.InvariantCulture, $" [{(int)time.TotalMinutes:D2}:{time:ss\\.f}]")
            : string.Empty;

        int room = Math.Max(0, width - suffix.Length - 4);
        return $"{s_frames[frame % s_frames.Length]} {Formatting.Truncate(label, room)}{suffix}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _drawing.ConfigureAwait(false);
        _stop.Dispose();
        ConsoleSafe.ClearLine();
    }

    private static async Task DrawAsync(string label, bool showElapsed, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();

        for (int frame = 0; !cancellationToken.IsCancellationRequested; frame++)
        {
            TimeSpan? elapsed = showElapsed ? Stopwatch.GetElapsedTime(started) : null;
            ConsoleSafe.WriteColored($"\r{Render(frame, label, elapsed, ConsoleSafe.Width)}", ConsoleColor.DarkCyan);
            await Task.Delay(s_frameInterval, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
