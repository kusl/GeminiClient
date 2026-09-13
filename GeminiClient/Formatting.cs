using System.Globalization;

namespace GeminiClient;

public static class Formatting
{
    private static readonly string[] s_byteUnits = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Elapsed(TimeSpan value)
    {
        TimeSpan span = value < TimeSpan.Zero ? TimeSpan.Zero : value;

        if (span.TotalMilliseconds < 1000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{span.TotalMilliseconds:F0}ms");
        }

        if (span.TotalSeconds < 60)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{span.TotalSeconds:F2}s");
        }

        if (span.TotalMinutes < 60)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}m {span.Seconds:D2}s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h {span.Minutes:D2}m {span.Seconds:D2}s");
    }

    public static string Duration(TimeSpan value)
    {
        TimeSpan span = value < TimeSpan.Zero ? TimeSpan.Zero : value;

        if (span.TotalDays >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m");
        }

        if (span.TotalHours >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{span.Hours}h {span.Minutes}m");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}m {span.Seconds}s");
    }

    public static string Bytes(long bytes)
    {
        if (bytes < 0)
        {
            return "0 B";
        }

        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < s_byteUnits.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {s_byteUnits[unit]}");
    }

    public static string Offset(TimeSpan offset)
    {
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan absolute = offset < TimeSpan.Zero ? offset.Negate() : offset;
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{(int)absolute.TotalHours:D2}:{absolute.Minutes:D2}");
    }

    public static int CountWords(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    public static int EstimateTokens(int characterCount) => Math.Max(0, characterCount / 4);

    public static string Truncate(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string oneLine = text.ReplaceLineEndings(" ").Trim();
        return oneLine.Length <= maxLength ? oneLine : oneLine[..maxLength] + "…";
    }
}
