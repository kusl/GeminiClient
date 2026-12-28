using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace GeminiClient;

public sealed record ContextBlock(ContextSections Section, string Text);

public static class EnvironmentContextText
{
    public const string Title = "### ENVIRONMENT CONTEXT ###";
    public const int MaxValueLength = 200;

    public static string Compose(ContextSections enabled, IReadOnlyList<ContextBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);

        StringBuilder builder = new();
        builder.AppendLine(Title);
        builder.AppendLine("The user reaches you through a client running on their own machine. The facts below were read from");
        builder.AppendLine("that machine for this request. Prefer them over your training data.");
        builder.AppendLine();

        foreach (ContextBlock block in blocks)
        {
            builder.AppendLine(block.Text);
        }

        builder.AppendLine("[INSTRUCTIONS]");

        foreach (ContextBlock block in blocks)
        {
            if (InstructionFor(block.Section) is { } instruction)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"- {instruction}");
            }
        }

        string withheld = string.Join(
            "; ",
            ContextSectionNames.Individual
                .Where(section => !enabled.HasFlag(section))
                .Select(section => $"{ContextSectionNames.Format(section)} ({ContextSectionNames.Describe(section)})"));

        if (withheld.Length > 0)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"- Not shared with you: {withheld}.");
            builder.AppendLine("  Only if an answer depends on one of these, say so and mention that the command");
            builder.AppendLine("  'context enable <name>' shares it.");
        }

        builder.AppendLine("- Do not repeat this block unless the user asks what you know about their system.");

        return builder.ToString();
    }

    public static string RenderTime(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        DateTimeOffset local = TimeZoneInfo.ConvertTime(now, zone);
        bool daylight = zone.IsDaylightSavingTime(now);

        return Block(
            "TIME",
            ("Local date/time", $"{Timestamp(local.DateTime)} (offset {Formatting.Offset(local.Offset)})"),
            ("Day of week", local.DayOfWeek.ToString()),
            ("UTC date/time", $"{Timestamp(now.UtcDateTime)} Z"),
            ("Time zone", $"{zone.Id} ({(daylight ? zone.DaylightName : zone.StandardName)})"),
            ("DST in effect", daylight ? "yes" : "no"));
    }

    public static string RenderSystem(string name, string description, Architecture architecture, ShellInfo? shell) => Block(
        "SYSTEM",
        ("OS", description.Contains(name, StringComparison.OrdinalIgnoreCase) ? description : $"{description} ({name})"),
        ("Architecture", architecture.ToString()),
        ("Shell", shell switch
        {
            null => "not detected; say which shell each command is for",
            { IsRunning: true } => shell.Name,
            _ => $"{shell.Name} (login shell; the running shell was not detected)"
        }));

    public static string RenderLocale(CultureInfo culture, CultureInfo uiCulture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentNullException.ThrowIfNull(uiCulture);

        return Block(
            "LOCALE",
            ("Culture", culture.Name.Length == 0 ? null : $"{culture.Name} ({culture.EnglishName})"),
            ("UI culture", uiCulture.Name == culture.Name ? null : uiCulture.Name),
            ("Measurement", MeasurementSystem(culture)));
    }

    public static string RenderClient(string application, string modelName) => Block(
        "CLIENT",
        ("Application", application),
        ("Model", modelName),
        ("Input/output", "text only; no images, audio or files"),
        ("Tools", "none; you cannot run commands, read files or browse the web"),
        ("Memory", "the turns in this conversation only"));

    public static string RenderProject(ProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return Block(
            "PROJECT",
            ("Working dir", project.Directory),
            ("Git branch", project.GitBranch),
            ("Target framework", project.TargetFramework),
            ("Project files", string.Join(", ", project.Files)));
    }

    public static string RenderHardware(int processors, long memoryBytes, DriveSpace? drive) => Block(
        "HARDWARE",
        ("Logical CPUs", processors.ToString(CultureInfo.InvariantCulture)),
        ("Memory", memoryBytes > 0 ? $"{Formatting.Bytes(memoryBytes)} (available to the client process)" : null),
        ("Primary drive", drive is null ? null : $"{Formatting.Bytes(drive.FreeBytes)} free of {Formatting.Bytes(drive.TotalBytes)}"));

    public static string? MeasurementSystem(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        try
        {
            return new RegionInfo(culture.Name).IsMetric ? "metric" : "US customary";
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? InstructionFor(ContextSections section) => section switch
    {
        ContextSections.Time => "Use [TIME] for anything about 'now', 'today' or the current time; do not guess the date.",
        ContextSections.System => "Fit commands, paths and package managers to [SYSTEM].",
        ContextSections.Locale => "Format dates, numbers and units per [LOCALE].",
        ContextSections.Client => "Do not offer anything [CLIENT] rules out.",
        ContextSections.Project => "Assume [PROJECT] describes the code the user is asking about unless they say otherwise.",
        _ => null
    };

    private static string Timestamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Block(string header, params ReadOnlySpan<(string Label, string? Value)> facts)
    {
        StringBuilder builder = new();

        foreach ((string label, string? value) in facts)
        {
            string clean = Formatting.Truncate(value, MaxValueLength);
            if (clean.Length > 0)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"{label,-16} : {clean}");
            }
        }

        return builder.Length == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"[{header}]{Environment.NewLine}{builder}");
    }
}

public sealed record DriveSpace(long FreeBytes, long TotalBytes);
