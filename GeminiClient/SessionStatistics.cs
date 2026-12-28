namespace GeminiClient;

public enum RequestOutcome
{
    Success,
    Empty,
    Failed,
    Cancelled
}

public sealed record RequestRecord
{
    public static readonly TimeSpan MinimumMeasurableTime = TimeSpan.FromMilliseconds(500);

    public required string Model { get; init; }
    public required bool Streaming { get; init; }
    public required RequestOutcome Outcome { get; init; }
    public required TimeSpan Elapsed { get; init; }
    public TimeSpan? TimeToFirstToken { get; init; }
    public int PromptLength { get; init; }
    public int ResponseLength { get; init; }
    public string? ErrorCategory { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public bool IsSuccess => Outcome == RequestOutcome.Success;
    public bool IsFailure => Outcome == RequestOutcome.Failed;

    public TimeSpan WritingTime => Elapsed - (TimeToFirstToken ?? TimeSpan.Zero);

    public double? TokensPerSecond => WritingTime < MinimumMeasurableTime
        ? null
        : Formatting.EstimateTokens(ResponseLength) / WritingTime.TotalSeconds;
}

public sealed record ModelUsage(string Model, int Attempts, int Successes, TimeSpan? AverageSuccessTime);

public sealed class SessionStatistics
{
    private readonly List<RequestRecord> _records = [];
    private readonly DateTimeOffset _startedAt;

    public SessionStatistics()
        : this(DateTimeOffset.Now)
    {
    }

    public SessionStatistics(DateTimeOffset startedAt) => _startedAt = startedAt;

    public IReadOnlyList<RequestRecord> Records => _records;

    public void Record(RequestRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _records.Add(record);
    }

    public int TotalAttempts => _records.Count;
    public int SuccessCount => _records.Count(r => r.Outcome == RequestOutcome.Success);
    public int FailureCount => _records.Count(r => r.Outcome == RequestOutcome.Failed);
    public int CancelledCount => _records.Count(r => r.Outcome == RequestOutcome.Cancelled);
    public int EmptyCount => _records.Count(r => r.Outcome == RequestOutcome.Empty);

    public double SuccessRate => TotalAttempts == 0 ? 0d : (double)SuccessCount / TotalAttempts;

    public long TotalResponseCharacters => _records.Where(r => r.IsSuccess).Sum(r => (long)r.ResponseLength);

    public long TotalPromptCharacters => _records.Sum(r => (long)r.PromptLength);

    public TimeSpan? AverageSuccessTime => AverageOf(_records.Where(r => r.IsSuccess));
    public TimeSpan? FastestSuccessTime => MinOf(_records.Where(r => r.IsSuccess));
    public TimeSpan? SlowestSuccessTime => MaxOf(_records.Where(r => r.IsSuccess));
    public TimeSpan? AverageFailureTime => AverageOf(_records.Where(r => r.IsFailure));

    public TimeSpan? AverageTimeToFirstToken
    {
        get
        {
            List<TimeSpan> values =
            [
                .. _records
                    .Where(r => r.IsSuccess && r.TimeToFirstToken.HasValue)
                    .Select(r => r.TimeToFirstToken!.Value)
            ];

            return values.Count == 0 ? null : TimeSpan.FromTicks((long)values.Average(t => t.Ticks));
        }
    }

    public TimeSpan SessionDuration => DateTimeOffset.Now - _startedAt;

    public IReadOnlyDictionary<string, int> FailureCategories =>
        _records
            .Where(r => r.IsFailure && !string.IsNullOrEmpty(r.ErrorCategory))
            .GroupBy(r => r.ErrorCategory!)
            .ToDictionary(g => g.Key, g => g.Count());

    public IReadOnlyList<ModelUsage> ModelUsage =>
        [.. _records
            .GroupBy(r => r.Model)
            .Select(g => new ModelUsage(
                g.Key,
                g.Count(),
                g.Count(r => r.Outcome == RequestOutcome.Success),
                AverageOf(g.Where(r => r.IsSuccess))))
            .OrderByDescending(m => m.Attempts)
            .ThenBy(m => m.Model, StringComparer.OrdinalIgnoreCase)];

    private static TimeSpan? AverageOf(IEnumerable<RequestRecord> records)
    {
        List<RequestRecord> list = [.. records];
        return list.Count == 0 ? null : TimeSpan.FromTicks((long)list.Average(r => r.Elapsed.Ticks));
    }

    private static TimeSpan? MinOf(IEnumerable<RequestRecord> records)
    {
        List<RequestRecord> list = [.. records];
        return list.Count == 0 ? null : list.Min(r => r.Elapsed);
    }

    private static TimeSpan? MaxOf(IEnumerable<RequestRecord> records)
    {
        List<RequestRecord> list = [.. records];
        return list.Count == 0 ? null : list.Max(r => r.Elapsed);
    }
}
