using GeminiClientConsole;
using Xunit;

namespace GeminiClient.Tests;

public sealed class PromptInputTests
{
    [Theory]
    [InlineData("", "", 0)]
    [InlineData("  \n\n ", "", 0)]
    [InlineData("  hello  ", "hello", 1)]
    [InlineData("\nhello\n\n", "hello", 1)]
    [InlineData("one\ntwo", "one\ntwo", 2)]
    [InlineData("\n    if x:\n        y\n\n", "    if x:\n        y", 2)]
    [InlineData("one\n\nthree\n", "one\n\nthree", 3)]
    public void From_TrimsTheEdgesAndKeepsIndentation(string raw, string expected, int lines)
    {
        PromptInput input = PromptInput.From(raw);

        Assert.Equal(expected, input.Text);
        Assert.Equal(lines, input.LineCount);
        Assert.Equal(lines > 1, input.IsBlock);
    }

    [Fact]
    public void From_RejectsNull() =>
        Assert.Throws<ArgumentNullException>(() => PromptInput.From(null!));

    [Theory]
    [InlineData("", BlockReply.Send)]
    [InlineData("cancel", BlockReply.Discard)]
    [InlineData(" CANCEL ", BlockReply.Discard)]
    [InlineData("exit", BlockReply.Exit)]
    [InlineData("Quit", BlockReply.Exit)]
    [InlineData("cancel the order", BlockReply.Append)]
    [InlineData("exit\ncancel", BlockReply.Append)]
    public void AsBlockReply_ReadsTheAnswer(string raw, BlockReply expected) =>
        Assert.Equal(expected, PromptInput.From(raw).AsBlockReply());

    [Fact]
    public void Append_AddsANewLine() =>
        Assert.Equal("one\ntwo\nthree", PromptInput.From("one\ntwo").Append(PromptInput.From("three")).Text);
}
