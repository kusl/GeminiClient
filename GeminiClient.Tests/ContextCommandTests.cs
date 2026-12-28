using GeminiClient;
using GeminiClientConsole;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ContextCommandTests
{
    [Theory]
    [InlineData("context", ContextAction.Show, ContextSections.None)]
    [InlineData("CONTEXT show", ContextAction.Show, ContextSections.None)]
    [InlineData("context enable hardware", ContextAction.Enable, ContextSections.Hardware)]
    [InlineData("Context  Enable  project, hardware", ContextAction.Enable, ContextSections.Project | ContextSections.Hardware)]
    [InlineData("context disable all", ContextAction.Disable, ContextSections.All)]
    [InlineData("context enable", ContextAction.Invalid, ContextSections.None)]
    [InlineData("context enable disk", ContextAction.Invalid, ContextSections.None)]
    public void TryParse_ReadsCommands(string input, ContextAction action, ContextSections sections)
    {
        Assert.True(ContextCommand.TryParse(input, out ContextCommand command));
        Assert.Equal(new ContextCommand(action, sections), command);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("contextual advertising")]
    [InlineData("context switching in Linux")]
    [InlineData("context show me an example")]
    [InlineData("give me context")]
    public void TryParse_LeavesPromptsAlone(string? input) =>
        Assert.False(ContextCommand.TryParse(input, out _));

    [Fact]
    public void ApplyTo_ChangesOnlyTheNamedSections()
    {
        ContextCommand enable = new(ContextAction.Enable, ContextSections.Hardware);
        ContextCommand disable = new(ContextAction.Disable, ContextSections.Time);
        ContextCommand show = new(ContextAction.Show, ContextSections.None);

        Assert.Equal(ContextSections.Default | ContextSections.Hardware, enable.ApplyTo(ContextSections.Default));
        Assert.Equal(ContextSections.Locale, disable.ApplyTo(ContextSections.Time | ContextSections.Locale));
        Assert.Equal(ContextSections.Default, show.ApplyTo(ContextSections.Default));
    }
}
