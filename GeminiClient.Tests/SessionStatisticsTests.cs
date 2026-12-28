using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class SessionStatisticsTests
{
    private static RequestRecord Record(
        RequestOutcome outcome,
        double seconds = 1,
        string model = "gemini-2.5-flash",
        int responseLength = 0,
        int promptLength = 0,
        double? firstToken = null,
        string? errorCategory = null) =>
        new()
        {
            Model = model,
            Streaming = false,
            Outcome = outcome,
            Elapsed = TimeSpan.FromSeconds(seconds),
            TimeToFirstToken = firstToken is null ? null : TimeSpan.FromSeconds(firstToken.Value),
            ResponseLength = responseLength,
            PromptLength = promptLength,
            ErrorCategory = errorCategory
        };

    [Fact]
    public void EmptySession_ReportsNoActivity()
    {
        SessionStatistics stats = new();

        Assert.Equal(0, stats.TotalAttempts);
        Assert.Equal(0d, stats.SuccessRate);
        Assert.Equal(0L, stats.TotalResponseCharacters);
        Assert.Null(stats.AverageSuccessTime);
        Assert.Null(stats.FastestSuccessTime);
        Assert.Null(stats.SlowestSuccessTime);
        Assert.Null(stats.AverageFailureTime);
        Assert.Null(stats.AverageTimeToFirstToken);
        Assert.Empty(stats.FailureCategories);
        Assert.Empty(stats.ModelUsage);
    }

    [Fact]
    public void Record_RejectsNull() =>
        Assert.Throws<ArgumentNullException>(() => new SessionStatistics().Record(null!));

    [Fact]
    public void Counts_AreTrackedPerOutcome()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Success));
        stats.Record(Record(RequestOutcome.Success));
        stats.Record(Record(RequestOutcome.Failed));
        stats.Record(Record(RequestOutcome.Cancelled));
        stats.Record(Record(RequestOutcome.Empty));

        Assert.Equal(5, stats.TotalAttempts);
        Assert.Equal(2, stats.SuccessCount);
        Assert.Equal(1, stats.FailureCount);
        Assert.Equal(1, stats.CancelledCount);
        Assert.Equal(1, stats.EmptyCount);
        Assert.Equal(0.4d, stats.SuccessRate, 6);
        Assert.Equal(5, stats.Records.Count);
    }

    [Fact]
    public void CharacterTotals_CountSuccessfulResponsesAndAllPrompts()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Success, responseLength: 100, promptLength: 10));
        stats.Record(Record(RequestOutcome.Failed, responseLength: 999, promptLength: 5));

        Assert.Equal(100L, stats.TotalResponseCharacters);
        Assert.Equal(15L, stats.TotalPromptCharacters);
    }

    [Fact]
    public void SuccessTimings_UseOnlySuccessfulAttempts()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Success, seconds: 2));
        stats.Record(Record(RequestOutcome.Success, seconds: 4));
        stats.Record(Record(RequestOutcome.Failed, seconds: 30));

        Assert.Equal(TimeSpan.FromSeconds(3), stats.AverageSuccessTime!.Value);
        Assert.Equal(TimeSpan.FromSeconds(2), stats.FastestSuccessTime!.Value);
        Assert.Equal(TimeSpan.FromSeconds(4), stats.SlowestSuccessTime!.Value);
        Assert.Equal(TimeSpan.FromSeconds(30), stats.AverageFailureTime!.Value);
    }

    [Fact]
    public void AverageTimeToFirstToken_IgnoresMissingAndFailedSamples()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Success, firstToken: 1));
        stats.Record(Record(RequestOutcome.Success, firstToken: 3));
        stats.Record(Record(RequestOutcome.Success));
        stats.Record(Record(RequestOutcome.Failed, firstToken: 100));

        Assert.Equal(TimeSpan.FromSeconds(2), stats.AverageTimeToFirstToken!.Value);
    }

    [Fact]
    public void FailureCategories_GroupOnlyFailuresWithACategory()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Failed, errorCategory: "RateLimited"));
        stats.Record(Record(RequestOutcome.Failed, errorCategory: "RateLimited"));
        stats.Record(Record(RequestOutcome.Failed, errorCategory: "Network"));
        stats.Record(Record(RequestOutcome.Failed));
        stats.Record(Record(RequestOutcome.Cancelled, errorCategory: "Cancelled"));

        Assert.Equal(2, stats.FailureCategories.Count);
        Assert.Equal(2, stats.FailureCategories["RateLimited"]);
        Assert.Equal(1, stats.FailureCategories["Network"]);
    }

    [Fact]
    public void ModelUsage_IsOrderedByAttemptsThenName()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Success, model: "gemini-2.5-flash", seconds: 2));
        stats.Record(Record(RequestOutcome.Failed, model: "gemini-2.5-flash", seconds: 6));
        stats.Record(Record(RequestOutcome.Success, model: "alpha", seconds: 5));

        IReadOnlyList<ModelUsage> usage = stats.ModelUsage;

        Assert.Equal(2, usage.Count);
        Assert.Equal("gemini-2.5-flash", usage[0].Model);
        Assert.Equal(2, usage[0].Attempts);
        Assert.Equal(1, usage[0].Successes);
        Assert.Equal(TimeSpan.FromSeconds(2), usage[0].AverageSuccessTime!.Value);
        Assert.Equal("alpha", usage[1].Model);
    }

    [Fact]
    public void ModelUsage_ReportsNullAverageWhenNoSuccesses()
    {
        SessionStatistics stats = new();
        stats.Record(Record(RequestOutcome.Failed, model: "gemini-2.5-pro"));

        Assert.Null(Assert.Single(stats.ModelUsage).AverageSuccessTime);
    }

    [Fact]
    public void SessionDuration_CountsFromTheStartOfTheSession()
    {
        SessionStatistics stats = new(DateTimeOffset.Now.AddMinutes(-5));
        stats.Record(Record(RequestOutcome.Success));

        Assert.InRange(stats.SessionDuration, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(6));
    }

    [Fact]
    public void TokensPerSecond_LeavesTheWaitForTheFirstTokenOut()
    {
        RequestRecord record = Record(RequestOutcome.Success, seconds: 626, firstToken: 624, responseLength: 1_565);

        Assert.Equal(TimeSpan.FromSeconds(2), record.WritingTime);
        Assert.Equal(195.5d, record.TokensPerSecond!.Value, 3);
    }

    [Fact]
    public void TokensPerSecond_IsUnknownWhenTheAnswerArrivesAtOnce() =>
        Assert.Null(Record(RequestOutcome.Success, seconds: 171.01, firstToken: 171, responseLength: 724).TokensPerSecond);

    [Fact]
    public void TokensPerSecond_UsesTheWholeTimeWithoutStreaming() =>
        Assert.Equal(25d, Record(RequestOutcome.Success, seconds: 4, responseLength: 400).TokensPerSecond!.Value, 3);
}
