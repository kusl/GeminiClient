using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ContextSectionNamesTests
{
    [Theory]
    [InlineData("time", ContextSections.Time)]
    [InlineData("Time, LOCALE", ContextSections.Time | ContextSections.Locale)]
    [InlineData("time system", ContextSections.Time | ContextSections.System)]
    [InlineData(" project ,, hardware ", ContextSections.Project | ContextSections.Hardware)]
    [InlineData("default", ContextSections.Default)]
    [InlineData("all", ContextSections.All)]
    [InlineData("none", ContextSections.None)]
    public void TryParse_ReadsNames(string text, ContextSections expected)
    {
        Assert.True(ContextSectionNames.TryParse(text, out ContextSections sections));
        Assert.Equal(expected, sections);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    [InlineData("disk")]
    [InlineData("time, disk")]
    [InlineData("7")]
    [InlineData("-1")]
    public void TryParse_RejectsAnythingElse(string? text)
    {
        Assert.False(ContextSectionNames.TryParse(text, out ContextSections sections));
        Assert.Equal(ContextSections.None, sections);
    }

    [Fact]
    public void Default_LeavesOutProjectAndHardware()
    {
        Assert.False(ContextSections.Default.HasFlag(ContextSections.Project));
        Assert.False(ContextSections.Default.HasFlag(ContextSections.Hardware));
        Assert.Equal("time, system, locale, client", ContextSectionNames.Format(ContextSections.Default));
    }

    [Fact]
    public void Individual_CoversEverySection() =>
        Assert.Equal(
            ContextSections.All,
            ContextSectionNames.Individual.Aggregate(ContextSections.None, (all, section) => all | section));

    [Fact]
    public void Format_NamesTheEmptySet() =>
        Assert.Equal("none", ContextSectionNames.Format(ContextSections.None));

    [Fact]
    public void Format_RoundTrips()
    {
        Assert.True(ContextSectionNames.TryParse(ContextSectionNames.Format(ContextSections.All), out ContextSections sections));
        Assert.Equal(ContextSections.All, sections);
    }
}
