using GeminiClient;

namespace GeminiClientConsole;

public enum ContextAction
{
    Show,
    Enable,
    Disable,
    Invalid
}

public readonly record struct ContextCommand(ContextAction Action, ContextSections Sections)
{
    public static bool TryParse(string? input, out ContextCommand command)
    {
        command = default;

        string[] words = (input ?? string.Empty).Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !Is(words[0], "context"))
        {
            return false;
        }

        if (words.Length == 1 || (words.Length == 2 && Is(words[1], "show")))
        {
            return true;
        }

        ContextAction action = Is(words[1], "enable") ? ContextAction.Enable
            : Is(words[1], "disable") ? ContextAction.Disable
            : ContextAction.Invalid;

        if (action == ContextAction.Invalid)
        {
            return false;
        }

        command = ContextSectionNames.TryParse(words.Length == 3 ? words[2] : null, out ContextSections sections)
            ? new ContextCommand(action, sections)
            : new ContextCommand(ContextAction.Invalid, ContextSections.None);
        return true;
    }

    public ContextSections ApplyTo(ContextSections current) => Action switch
    {
        ContextAction.Enable => current | Sections,
        ContextAction.Disable => current & ~Sections,
        _ => current
    };

    private static bool Is(string word, string expected) => word.Equals(expected, StringComparison.OrdinalIgnoreCase);
}
