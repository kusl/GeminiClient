using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class SseEventReaderTests
{
    [Fact]
    public void TryGetData_ReadsPayloadAfterPrefix()
    {
        Assert.True(SseEventReader.TryGetData("""data: {"a":1}""", out string data));
        Assert.Equal("""{"a":1}""", data);
    }

    [Fact]
    public void TryGetData_TrimsOnlyLeadingWhitespace()
    {
        Assert.True(SseEventReader.TryGetData("data:      payload  ", out string data));
        Assert.Equal("payload  ", data);
    }

    [Fact]
    public void TryGetData_AcceptsPayloadWithoutSpace()
    {
        Assert.True(SseEventReader.TryGetData("data:payload", out string data));
        Assert.Equal("payload", data);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(": keep-alive")]
    [InlineData("event: message")]
    [InlineData("id: 7")]
    [InlineData("DATA: wrong-case")]
    [InlineData("data:")]
    [InlineData("data:    ")]
    public void TryGetData_RejectsNonDataLines(string? line)
    {
        Assert.False(SseEventReader.TryGetData(line, out string data));
        Assert.Equal(string.Empty, data);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(": keep-alive", true)]
    [InlineData("data:", true)]
    [InlineData("event: message", true)]
    [InlineData("id: 7", true)]
    [InlineData("retry: 100", true)]
    [InlineData("{", false)]
    [InlineData("  \"id\": 7", false)]
    [InlineData("<html>", false)]
    public void IsField_TellsSseLinesFromOtherContent(string? line, bool expected) =>
        Assert.Equal(expected, SseEventReader.IsField(line));

    [Theory]
    [InlineData("[DONE]", true)]
    [InlineData("  [DONE]  ", true)]
    [InlineData("[done]", false)]
    [InlineData("{}", false)]
    [InlineData(null, false)]
    public void IsDone_RecognisesTerminator(string? data, bool expected) =>
        Assert.Equal(expected, SseEventReader.IsDone(data));
}
