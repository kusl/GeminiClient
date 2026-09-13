namespace GeminiClientConsole;

internal static class ConsoleSafe
{
    public const int FallbackWidth = 80;

    public static bool CanStyle => !Console.IsOutputRedirected;

    public static int Width
    {
        get
        {
            if (Console.IsOutputRedirected)
            {
                return FallbackWidth;
            }

            try
            {
                int width = Console.WindowWidth;
                return width > 0 ? width : FallbackWidth;
            }
            catch (IOException)
            {
                return FallbackWidth;
            }
        }
    }

    public static void SetColor(ConsoleColor color)
    {
        if (!CanStyle)
        {
            return;
        }

        try
        {
            Console.ForegroundColor = color;
        }
        catch (IOException)
        {
        }
    }

    public static void ResetColor()
    {
        if (!CanStyle)
        {
            return;
        }

        try
        {
            Console.ResetColor();
        }
        catch (IOException)
        {
        }
    }

    public static void ClearLine()
    {
        if (!CanStyle)
        {
            return;
        }

        try
        {
            Console.Write('\r' + new string(' ', Math.Max(0, Width - 1)) + '\r');
        }
        catch (IOException)
        {
        }
    }

    public static void WriteColored(string text, ConsoleColor color)
    {
        SetColor(color);
        Console.Write(text);
        ResetColor();
    }

    public static void WriteLineColored(string text, ConsoleColor color)
    {
        SetColor(color);
        Console.WriteLine(text);
        ResetColor();
    }
}
