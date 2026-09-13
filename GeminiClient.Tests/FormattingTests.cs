using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class FormattingTests
{
    [Theory]
    [InlineData(0, "0ms")]
    [InlineData(500, "500ms")]
    [InlineData(999, "999ms")]
    [InlineData(1000, "1.00s")]
    [InlineData(1500, "1.50s")]
    [InlineData(90_000, "1m 30s")]
    [InlineData(3_661_000, "1h 01m 01s")]
    [InlineData(-5000, "0ms")]
    public void Elapsed_FormatsByMagnitude(int milliseconds, string expected) =>
        Assert.Equal(expected, Formatting.Elapsed(TimeSpan.FromMilliseconds(milliseconds)));

    [Theory]
    [InlineData(90, "1m 30s")]
    [InlineData(5_400, "1h 30m")]
    [InlineData(90_000, "1d 1h 0m")]
    [InlineData(-60, "0m 0s")]
    public void Duration_FormatsCoarseSpans(int seconds, string expected) =>
        Assert.Equal(expected, Formatting.Duration(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(-5L, "0 B")]
    [InlineData(512L, "512 B")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1_048_576L, "1 MB")]
    [InlineData(1_073_741_824L, "1 GB")]
    public void Bytes_ScalesToUnits(long bytes, string expected) =>
        Assert.Equal(expected, Formatting.Bytes(bytes));

    [Theory]
    [InlineData(0d, "+00:00")]
    [InlineData(5.5d, "+05:30")]
    [InlineData(-4d, "-04:00")]
    [InlineData(-5.5d, "-05:30")]
    [InlineData(13d, "+13:00")]
    public void Offset_AlwaysCarriesSignAndPadding(double hours, string expected) =>
        Assert.Equal(expected, Formatting.Offset(TimeSpan.FromHours(hours)));

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData("hello", 1)]
    [InlineData("hello world", 2)]
    [InlineData("  a  b\tc\n d ", 4)]
    public void CountWords_IgnoresWhitespaceRuns(string? text, int expected) =>
        Assert.Equal(expected, Formatting.CountWords(text));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    [InlineData(10, 2)]
    [InlineData(-8, 0)]
    public void EstimateTokens_NeverGoesNegative(int characters, int expected) =>
        Assert.Equal(expected, Formatting.EstimateTokens(characters));

    [Theory]
    [InlineData(null, 10, "")]
    [InlineData("", 10, "")]
    [InlineData("abc", 10, "abc")]
    [InlineData("  padded  ", 20, "padded")]
    [InlineData("hello world", 5, "hello\u2026")]
    public void Truncate_CollapsesAndTrims(string? text, int maxLength, string expected) =>
        Assert.Equal(expected, Formatting.Truncate(text, maxLength));

    [Fact]
    public void Truncate_FlattensLineEndings() =>
        Assert.Equal("line1 line2", Formatting.Truncate("line1\nline2", 50));
}
