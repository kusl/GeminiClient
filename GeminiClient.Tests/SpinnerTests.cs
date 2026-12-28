using GeminiClientConsole;
using Xunit;

namespace GeminiClient.Tests;

public sealed class SpinnerTests
{
    [Theory]
    [InlineData(0, 1.25, "⠋ Waiting [00:01.2]")]
    [InlineData(11, 624, "⠙ Waiting [10:24.0]")]
    [InlineData(0, 4_503, "⠋ Waiting [75:03.0]")]
    public void Render_ShowsMinutesAndSeconds(int frame, double seconds, string expected) =>
        Assert.Equal(expected, Spinner.Render(frame, "Waiting", TimeSpan.FromSeconds(seconds), 80));

    [Fact]
    public void Render_LeavesTheTimeOutUnlessAsked() =>
        Assert.Equal("⠋ Waiting", Spinner.Render(0, "Waiting", null, 80));

    [Theory]
    [InlineData(5)]
    [InlineData(30)]
    [InlineData(50)]
    public void Render_StaysOnOneLine(int width)
    {
        string line = Spinner.Render(0, "Waiting for the model… (Ctrl+C cancels)", TimeSpan.FromSeconds(1), width);

        Assert.InRange(line.Length, 0, Math.Max(width - 1, 14));
    }
}
