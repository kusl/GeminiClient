namespace GeminiClient;

public static class SseEventReader
{
    public const string DataPrefix = "data:";
    public const string DoneMarker = "[DONE]";

    private static readonly string[] s_fields = [DataPrefix, "event:", "id:", "retry:"];

    public static bool TryGetData(string? line, out string data)
    {
        data = string.Empty;

        if (string.IsNullOrWhiteSpace(line) || line.StartsWith(':'))
        {
            return false;
        }

        if (!line.StartsWith(DataPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        data = line[DataPrefix.Length..].TrimStart();
        return data.Length > 0;
    }

    public static bool IsField(string? line) =>
        string.IsNullOrWhiteSpace(line)
        || line.StartsWith(':')
        || s_fields.Any(field => line.StartsWith(field, StringComparison.Ordinal));

    public static bool IsDone(string? data) =>
        string.Equals(data?.Trim(), DoneMarker, StringComparison.Ordinal);
}
