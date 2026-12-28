namespace GeminiClient;

[Flags]
public enum ContextSections
{
    None = 0,
    Time = 1,
    System = 2,
    Locale = 4,
    Client = 8,
    Project = 16,
    Hardware = 32,
    Default = Time | System | Locale | Client,
    All = Default | Project | Hardware
}

public static class ContextSectionNames
{
    private static readonly char[] s_separators = [',', ' ', '\t'];

    public static IReadOnlyList<ContextSections> Individual { get; } =
    [
        ContextSections.Time,
        ContextSections.System,
        ContextSections.Locale,
        ContextSections.Client,
        ContextSections.Project,
        ContextSections.Hardware
    ];

    public static string Choices { get; } =
        string.Join(", ", Enum.GetNames<ContextSections>().Select(name => name.ToLowerInvariant()));

    public static bool TryParse(string? text, out ContextSections sections)
    {
        sections = ContextSections.None;

        string[] names = (text ?? string.Empty).Split(s_separators, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            return false;
        }

        ContextSections parsed = ContextSections.None;
        foreach (string name in names)
        {
            string? known = Enum.GetNames<ContextSections>()
                .FirstOrDefault(candidate => candidate.Equals(name, StringComparison.OrdinalIgnoreCase));

            if (known is null)
            {
                return false;
            }

            parsed |= Enum.Parse<ContextSections>(known);
        }

        sections = parsed;
        return true;
    }

    public static string Format(ContextSections sections)
    {
        string joined = string.Join(
            ", ",
            Individual.Where(section => sections.HasFlag(section)).Select(section => section.ToString().ToLowerInvariant()));

        return joined.Length == 0 ? "none" : joined;
    }

    public static string Describe(ContextSections section) => section switch
    {
        ContextSections.Time => "date, time and time zone",
        ContextSections.System => "operating system, architecture and shell",
        ContextSections.Locale => "culture and measurement system",
        ContextSections.Client => "model and client capabilities",
        ContextSections.Project => "working directory, git branch and project files",
        ContextSections.Hardware => "processors, memory and disk",
        _ => Format(section)
    };
}
