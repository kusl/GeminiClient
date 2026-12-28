using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

public sealed class EnvironmentContextServiceTests
{
    private const string Model = "models/gemini-2.5-flash";

    private static EnvironmentContextService Create(string? sections = null) =>
        new(NullLogger<EnvironmentContextService>.Instance, Options.Create(new GeminiApiOptions { ContextSections = sections }));

    private static string TextFor(string? sections) =>
        Assert.Single(Create(sections).GetSystemInstruction(Model)!.Parts).Text;

    [Fact]
    public void Constructor_RejectsMissingDependencies()
    {
        IOptions<GeminiApiOptions> options = Options.Create(new GeminiApiOptions());

        Assert.Throws<ArgumentNullException>(() => new EnvironmentContextService(null!, options));
        Assert.Throws<ArgumentNullException>(() =>
            new EnvironmentContextService(NullLogger<EnvironmentContextService>.Instance, null!));
    }

    [Theory]
    [InlineData(null, ContextSections.Default)]
    [InlineData("  ", ContextSections.Default)]
    [InlineData("time", ContextSections.Time)]
    [InlineData("none", ContextSections.None)]
    public void Sections_StartFromConfiguration(string? configured, ContextSections expected) =>
        Assert.Equal(expected, Create(configured).Sections);

    [Fact]
    public void GetSystemInstruction_ProducesSinglePartWithoutRole()
    {
        Content content = Create().GetSystemInstruction(Model)!;

        Assert.Null(content.Role);
        Assert.StartsWith(EnvironmentContextText.Title, Assert.Single(content.Parts).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void GetSystemInstruction_NamesTheRequestedModel() =>
        Assert.Contains("Model            : gemini-2.5-flash", TextFor(null), StringComparison.Ordinal);

    [Fact]
    public void GetSystemInstruction_KeepsProjectAndHardwareBackByDefault()
    {
        string text = TextFor(null);

        Assert.Contains("[TIME]", text, StringComparison.Ordinal);
        Assert.Contains("[SYSTEM]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[PROJECT]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[HARDWARE]", text, StringComparison.Ordinal);
    }

    [Fact]
    public void GetSystemInstruction_SharesProjectAndHardwareOnRequest()
    {
        string text = TextFor("all");

        Assert.Contains("[PROJECT]", text, StringComparison.Ordinal);
        Assert.Contains("[HARDWARE]", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Machine name")]
    [InlineData("User name")]
    [InlineData("Uptime")]
    [InlineData(".NET runtime")]
    public void GetSystemInstruction_NeverCarriesIdentifiers(string label) =>
        Assert.DoesNotContain(label, TextFor("all"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void GetSystemInstruction_ReturnsNothingWhenEverySectionIsOff() =>
        Assert.Null(Create("none").GetSystemInstruction(Model));

    [Fact]
    public void Sections_CanChangeBetweenRequests()
    {
        EnvironmentContextService service = Create("none");
        service.Sections = ContextSections.Hardware;

        Assert.Contains("[HARDWARE]", Assert.Single(service.GetSystemInstruction(Model)!.Parts).Text, StringComparison.Ordinal);
    }
}
