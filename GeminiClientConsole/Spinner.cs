using System.Diagnostics;
using System.Globalization;

namespace GeminiClientConsole;

internal static class Spinner
{
    private static readonly string[] s_frames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];

    public static async Task RunAsync(string label, CancellationToken cancellationToken, bool showElapsed = false)
    {
        if (Console.IsOutputRedirected)
        {
            return;
        }

        int index = 0;
        Stopwatch timer = Stopwatch.StartNew();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string suffix = showElapsed
                    ? string.Create(CultureInfo.InvariantCulture, $" [{timer.Elapsed:mm\\:ss\\.f}]")
                    : string.Empty;

                ConsoleSafe.SetColor(ConsoleColor.DarkCyan);
                Console.Write($"\r{s_frames[index]} {label}{suffix}");
                ConsoleSafe.ResetColor();

                index = (index + 1) % s_frames.Length;
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public static async Task StopAsync(CancellationTokenSource source, Task spinner)
    {
        await source.CancelAsync().ConfigureAwait(false);

        try
        {
            await spinner.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        ConsoleSafe.ClearLine();
    }
}
