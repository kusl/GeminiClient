using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiRetryPolicyTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OneMinute = TimeSpan.FromSeconds(60);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    public void ComputeDelay_BacksOffExponentially(int attempt, double expectedSeconds) =>
        Assert.Equal(
            TimeSpan.FromSeconds(expectedSeconds),
            GeminiRetryPolicy.ComputeDelay(attempt, null, OneSecond, OneMinute, jitter: 0));

    [Fact]
    public void ComputeDelay_CapsExponentialGrowth() =>
        Assert.Equal(OneMinute, GeminiRetryPolicy.ComputeDelay(20, null, OneSecond, OneMinute, jitter: 0));

    [Theory]
    [InlineData(null, true)]
    [InlineData(42d, true)]
    [InlineData(60d, true)]
    [InlineData(61d, false)]
    [InlineData(63_863d, false)]
    public void CanWaitFor_RejectsWaitsBeyondTheCeiling(double? suggestedSeconds, bool expected) =>
        Assert.Equal(
            expected,
            GeminiRetryPolicy.CanWaitFor(suggestedSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null, OneMinute));

    [Fact]
    public void ComputeDelay_AddsBoundedJitter()
    {
        TimeSpan delay = GeminiRetryPolicy.ComputeDelay(1, null, OneSecond, OneMinute, jitter: 1);
        Assert.Equal(TimeSpan.FromSeconds(1.5), delay);
    }

    [Fact]
    public void ComputeDelay_ClampsJitterToUnitRange()
    {
        Assert.Equal(OneSecond, GeminiRetryPolicy.ComputeDelay(1, null, OneSecond, OneMinute, jitter: -5));
        Assert.Equal(TimeSpan.FromSeconds(1.5), GeminiRetryPolicy.ComputeDelay(1, null, OneSecond, OneMinute, jitter: 5));
    }

    [Fact]
    public void ComputeDelay_PrefersServerSuggestedDelay() =>
        Assert.Equal(
            TimeSpan.FromSeconds(42),
            GeminiRetryPolicy.ComputeDelay(1, TimeSpan.FromSeconds(42), OneSecond, OneMinute, jitter: 0));

    [Fact]
    public void ComputeDelay_CapsServerSuggestedDelay() =>
        Assert.Equal(
            OneMinute,
            GeminiRetryPolicy.ComputeDelay(1, TimeSpan.FromSeconds(600), OneSecond, OneMinute, jitter: 0));

    [Fact]
    public void ComputeDelay_IgnoresNonPositiveServerDelay() =>
        Assert.Equal(
            OneSecond,
            GeminiRetryPolicy.ComputeDelay(1, TimeSpan.Zero, OneSecond, OneMinute, jitter: 0));

    [Fact]
    public void ComputeDelay_ReturnsZeroWhenBaseDelayIsZero() =>
        Assert.Equal(TimeSpan.Zero, GeminiRetryPolicy.ComputeDelay(3, null, TimeSpan.Zero, OneMinute, jitter: 0));

    [Fact]
    public void ComputeDelay_ReturnsZeroWhenCeilingIsZero() =>
        Assert.Equal(
            TimeSpan.Zero,
            GeminiRetryPolicy.ComputeDelay(3, TimeSpan.FromSeconds(42), OneSecond, TimeSpan.Zero, jitter: 0));

    [Fact]
    public void ComputeDelay_TreatsNegativeCeilingAsZero() =>
        Assert.Equal(
            TimeSpan.Zero,
            GeminiRetryPolicy.ComputeDelay(1, null, OneSecond, TimeSpan.FromSeconds(-5), jitter: 0));

    [Fact]
    public void ComputeDelay_HandlesAttemptZeroLikeFirstAttempt() =>
        Assert.Equal(OneSecond, GeminiRetryPolicy.ComputeDelay(0, null, OneSecond, OneMinute, jitter: 0));
}
