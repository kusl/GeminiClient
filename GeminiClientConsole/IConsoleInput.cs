namespace GeminiClientConsole;

public interface IConsoleInput
{
    bool IsInteractive { get; }

    bool HasWaitingInput { get; }

    string? ReadLine();

    ConsoleKeyInfo ReadKey();

    void Echo(string text);
}
