namespace GeminiClient;

public static class GeminiRetryPolicy
{
    public const int MaxExponent = 16;
    public const double MaxJitterFraction = 0.5;

    public static bool CanWaitFor(TimeSpan? serverSuggested, TimeSpan maxDelay) =>
        serverSuggested is not { } suggested || suggested <= maxDelay;

    public static TimeSpan ComputeDelay(
        int attempt,
        TimeSpan? serverSuggested,
        TimeSpan baseDelay,
        TimeSpan maxDelay,
        double jitter)
    {
        TimeSpan ceiling = maxDelay > TimeSpan.Zero ? maxDelay : TimeSpan.Zero;

        if (serverSuggested is { } suggested && suggested > TimeSpan.Zero)
        {
            return suggested < ceiling ? suggested : ceiling;
        }

        if (baseDelay <= TimeSpan.Zero || ceiling == TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        int exponent = Math.Clamp(attempt - 1, 0, MaxExponent);
        double seconds = baseDelay.TotalSeconds * Math.Pow(2, exponent);
        double capped = Math.Min(seconds, ceiling.TotalSeconds);
        double jittered = capped * (1 + (Math.Clamp(jitter, 0d, 1d) * MaxJitterFraction));

        return TimeSpan.FromSeconds(Math.Min(jittered, ceiling.TotalSeconds));
    }
}
