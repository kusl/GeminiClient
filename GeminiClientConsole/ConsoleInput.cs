namespace GeminiClientConsole;

public sealed class ConsoleInput : IConsoleInput
{
    public bool IsInteractive => !Console.IsInputRedirected;

    public bool HasWaitingInput => Console.KeyAvailable;

    public string? ReadLine() => Console.ReadLine();

    public ConsoleKeyInfo ReadKey() => Console.ReadKey(intercept: true);

    public void Echo(string text) => Console.Write(text);
}
