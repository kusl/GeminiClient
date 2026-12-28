using GeminiClient;
using GeminiClient.Models;
using GeminiClientConsole;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

[Collection(QuietConsole.Collection)]
public sealed class ConsoleModelSelectorTests
{
    private static PromptReader Reader(params string[] bursts) =>
        new(ScriptedConsoleInput.Script(bursts), TimeSpan.Zero);

    private static ConsoleModelSelector Create(StubModelService models, GeminiApiOptions options, params string[] bursts) =>
        new(models, Options.Create(options), NullLogger<ConsoleModelSelector>.Instance, Reader(bursts));

    [Fact]
    public void Constructor_RejectsMissingDependencies()
    {
        StubModelService models = new();
        IOptions<GeminiApiOptions> options = Options.Create(new GeminiApiOptions());

        Assert.Throws<ArgumentNullException>(() =>
            new ConsoleModelSelector(null!, options, NullLogger<ConsoleModelSelector>.Instance, Reader()));
        Assert.Throws<ArgumentNullException>(() =>
            new ConsoleModelSelector(models, null!, NullLogger<ConsoleModelSelector>.Instance, Reader()));
        Assert.Throws<ArgumentNullException>(() =>
            new ConsoleModelSelector(models, options, null!, Reader()));
        Assert.Throws<ArgumentNullException>(() =>
            new ConsoleModelSelector(models, options, NullLogger<ConsoleModelSelector>.Instance, null!));
    }

    [Theory]
    [InlineData("Fastest", ModelPreference.Fastest)]
    [InlineData("mostcapable", ModelPreference.MostCapable)]
    [InlineData("BALANCED", ModelPreference.Balanced)]
    [InlineData("nonsense", ModelPreference.Fastest)]
    [InlineData("", ModelPreference.Fastest)]
    [InlineData(null, ModelPreference.Fastest)]
    [InlineData("7", ModelPreference.Fastest)]
    public void CriteriaFor_ParsesThePreferenceLeniently(string? preference, ModelPreference expected)
    {
        ModelSelectionCriteria criteria = ConsoleModelSelector.CriteriaFor(preference);

        Assert.Equal(expected, criteria.Preference);
        Assert.Equal(ModelCapability.TextGeneration, criteria.RequiredCapability);
        Assert.True(criteria.PreferStable);
    }

    [Theory]
    [InlineData("gemini-2.5-pro", "gemini-2.5-pro")]
    [InlineData("models/gemini-2.5-pro", "gemini-2.5-pro")]
    public async Task SelectInitialModelAsync_UsesTheConfiguredModel(string configured, string expected)
    {
        StubModelService models = new();
        ConsoleModelSelector selector = Create(models, new GeminiApiOptions { DefaultModel = configured });

        string selected = await selector.SelectInitialModelAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, selected);
        Assert.Equal(0, models.ListCalls);
    }

    [Fact]
    public async Task SelectModelInteractivelyAsync_TreatsAPasteAsOneInvalidChoice()
    {
        using QuietConsole quiet = new();
        ConsoleModelSelector selector = Create(new StubModelService(), new GeminiApiOptions(), "1\n2\n3\n", "2\n");

        string selected = await selector.SelectModelInteractivelyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(GeminiModelRanking.ForInteractiveChat(ConsoleModelSelector.FallbackModels())[1].GetModelIdentifier(), selected);
    }

    [Fact]
    public void FallbackModels_AreStableTextModels()
    {
        IReadOnlyList<GeminiModel> fallback = ConsoleModelSelector.FallbackModels();

        Assert.NotEmpty(fallback);
        Assert.All(fallback, m => Assert.False(GeminiModelRanking.IsUnstable(m.GetModelIdentifier())));
        Assert.All(fallback, m => Assert.True(GeminiModelRanking.IsGeneralPurposeText(m.GetModelIdentifier())));
        Assert.Contains(fallback, m => m.GetModelIdentifier() == ConsoleModelSelector.FallbackDefault);
    }
}
