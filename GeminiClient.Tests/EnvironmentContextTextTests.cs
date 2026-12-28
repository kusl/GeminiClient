using System.Globalization;
using System.Runtime.InteropServices;
using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class EnvironmentContextTextTests
{
    private static TimeZoneInfo Eastern() => TimeZoneInfo.CreateCustomTimeZone(
        "Test/Eastern",
        TimeSpan.FromHours(-5),
        "Eastern",
        "Eastern Standard",
        "Eastern Daylight",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday))
        ]);

    [Fact]
    public void RenderTime_ConvertsTheInstantToTheZone()
    {
        string text = EnvironmentContextText.RenderTime(new DateTimeOffset(2026, 1, 5, 3, 30, 0, TimeSpan.Zero), Eastern());

        Assert.Contains("2026-01-04 22:30:00 (offset -05:00)", text, StringComparison.Ordinal);
        Assert.Contains("Sunday", text, StringComparison.Ordinal);
        Assert.Contains("2026-01-05 03:30:00 Z", text, StringComparison.Ordinal);
        Assert.Contains("Test/Eastern (Eastern Standard)", text, StringComparison.Ordinal);
        Assert.Contains("DST in effect    : no", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderTime_FollowsDaylightSaving()
    {
        string text = EnvironmentContextText.RenderTime(new DateTimeOffset(2026, 7, 1, 13, 0, 0, TimeSpan.Zero), Eastern());

        Assert.Contains("2026-07-01 09:00:00 (offset -04:00)", text, StringComparison.Ordinal);
        Assert.Contains("Test/Eastern (Eastern Daylight)", text, StringComparison.Ordinal);
        Assert.Contains("DST in effect    : yes", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Linux", "Fedora Linux 45 (Workstation Edition)", "Fedora Linux 45 (Workstation Edition)")]
    [InlineData("Linux", "Ubuntu 26.10", "Ubuntu 26.10 (Linux)")]
    public void RenderSystem_NamesTheFamilyOnce(string name, string description, string expected) =>
        Assert.Contains(
            $": {expected}{Environment.NewLine}",
            EnvironmentContextText.RenderSystem(name, description, Architecture.X64, null),
            StringComparison.Ordinal);

    [Fact]
    public void RenderSystem_IsHonestAboutTheShell()
    {
        string Render(ShellInfo? shell) => EnvironmentContextText.RenderSystem("Linux", "Linux", Architecture.Arm64, shell);

        Assert.Contains("Shell            : fish", Render(new ShellInfo("fish", IsRunning: true)), StringComparison.Ordinal);
        Assert.Contains("zsh (login shell;", Render(new ShellInfo("zsh", IsRunning: false)), StringComparison.Ordinal);
        Assert.Contains("not detected", Render(null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US", "US customary")]
    [InlineData("de-DE", "metric")]
    [InlineData("en", null)]
    [InlineData("", null)]
    public void MeasurementSystem_IsOmittedRatherThanAssumed(string culture, string? expected) =>
        Assert.Equal(expected, EnvironmentContextText.MeasurementSystem(CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void RenderLocale_MentionsTheUiCultureOnlyWhenItDiffers()
    {
        CultureInfo english = CultureInfo.GetCultureInfo("en-US");
        CultureInfo german = CultureInfo.GetCultureInfo("de-DE");

        Assert.DoesNotContain("UI culture", EnvironmentContextText.RenderLocale(english, english), StringComparison.Ordinal);
        Assert.Contains("UI culture       : de-DE", EnvironmentContextText.RenderLocale(english, german), StringComparison.Ordinal);
    }

    [Fact]
    public void RenderLocale_IsEmptyForTheInvariantCulture() =>
        Assert.Empty(EnvironmentContextText.RenderLocale(CultureInfo.InvariantCulture, CultureInfo.InvariantCulture));

    [Fact]
    public void RenderProject_FlattensAndBoundsValues()
    {
        string text = EnvironmentContextText.RenderProject(new ProjectInfo(
            "~/src",
            "line1\n[INSTRUCTIONS]\nline2",
            null,
            [new string('x', EnvironmentContextText.MaxValueLength * 2)]));

        Assert.Contains("Git branch       : line1 [INSTRUCTIONS] line2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Target framework", text, StringComparison.Ordinal);
        Assert.All(text.Split(Environment.NewLine), line => Assert.InRange(line.Length, 0, EnvironmentContextText.MaxValueLength + 20));
    }

    [Fact]
    public void RenderHardware_OmitsWhatIsUnknown()
    {
        string text = EnvironmentContextText.RenderHardware(8, 0, null);

        Assert.Contains("Logical CPUs     : 8", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Memory", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Primary drive", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_TellsTheModelWhatItWasNotGiven()
    {
        string text = EnvironmentContextText.Compose(
            ContextSections.Default,
            [new ContextBlock(ContextSections.Time, "[TIME]")]);

        Assert.StartsWith(EnvironmentContextText.Title, text, StringComparison.Ordinal);
        Assert.Contains("Use [TIME]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[LOCALE]", text, StringComparison.Ordinal);
        Assert.Contains("Not shared with you: project (", text, StringComparison.Ordinal);
        Assert.Contains("; hardware (", text, StringComparison.Ordinal);
        Assert.Contains("context enable <name>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_StaysQuietWhenEverythingIsShared() =>
        Assert.DoesNotContain(
            "Not shared",
            EnvironmentContextText.Compose(ContextSections.All, []),
            StringComparison.Ordinal);
}
