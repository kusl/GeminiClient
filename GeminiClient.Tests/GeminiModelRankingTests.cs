using GeminiClient;
using GeminiClient.Models;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiModelRankingTests
{
    private static GeminiModel Model(string id, int? input = null, int? output = null, string[]? methods = null)
    {
        List<string> supported = [];
        supported.AddRange(methods ?? ["generateContent"]);

        return new GeminiModel
        {
            Name = $"models/{id}",
            InputTokenLimit = input,
            OutputTokenLimit = output,
            SupportedGenerationMethods = supported
        };
    }

    [Theory]
    [InlineData("gemini-2.5-flash-image", true)]
    [InlineData("gemini-2.5-flash-tts", true)]
    [InlineData("text-embedding-004", true)]
    [InlineData("gemini-robotics-er", true)]
    [InlineData("gemini-3.5-transcribe", true)]
    [InlineData("gemini-omni-1.2-flash", true)]
    [InlineData("gemini-2.5-flash", false)]
    [InlineData("gemma-3-27b-it", false)]
    public void IsSpecialised_FlagsNonTextModels(string id, bool expected) =>
        Assert.Equal(expected, GeminiModelRanking.IsSpecialised(id));

    [Theory]
    [InlineData("gemini-2.5-flash-preview-05-20", true)]
    [InlineData("gemini-2.0-flash-exp", true)]
    [InlineData("learnlm-2.0-flash-experimental", true)]
    [InlineData("gemini-2.5-flash", false)]
    public void IsUnstable_FlagsPreviewModels(string id, bool expected) =>
        Assert.Equal(expected, GeminiModelRanking.IsUnstable(id));

    [Theory]
    [InlineData("gemini-2.5-flash", true)]
    [InlineData("gemma-3-27b-it", true)]
    [InlineData("text-embedding-004", false)]
    [InlineData("imagen-4.0-generate", false)]
    public void IsGeneralPurposeText_RecognisesChatModels(string id, bool expected) =>
        Assert.Equal(expected, GeminiModelRanking.IsGeneralPurposeText(id));

    [Fact]
    public void ForInteractiveChat_PutsStableTextModelsFirst()
    {
        List<GeminiModel> models =
        [
            Model("text-embedding-004"),
            Model("gemini-2.5-flash-preview-09-2025"),
            Model("gemini-2.5-flash"),
            Model("gemini-1.5-pro")
        ];

        IReadOnlyList<GeminiModel> ordered = GeminiModelRanking.ForInteractiveChat(models);

        Assert.Equal("gemini-2.5-flash", ordered[0].GetModelIdentifier());
        Assert.Equal("text-embedding-004", ordered[^1].GetModelIdentifier());
    }

    [Fact]
    public void ForInteractiveChat_RanksNewerVersionsFirst()
    {
        string[] expected =
        [
            "gemini-3.8-flash", "gemini-3.7-flash", "gemini-3.6-flash", "gemini-3.5-flash", "gemini-3.5-flash-lite",
            "gemini-3.1-flash-lite", "gemini-2.5-flash", "gemini-2.5-flash-lite", "gemini-flash-latest",
            "gemini-4-hydrogen", "gemini-2.5-pro", "gemma-4-31b-it", "gemini-3-flash-preview",
            "gemini-omni-1.2-flash", "gemini-3.5-transcribe"
        ];

        Assert.Equal(
            expected,
            GeminiModelRanking.ForInteractiveChat(expected.Order(StringComparer.Ordinal).Select(id => Model(id)))
                .Select(m => m.GetModelIdentifier()));
    }

    [Fact]
    public void ForInteractiveChat_DropsModelsWithoutNames()
    {
        IReadOnlyList<GeminiModel> ordered = GeminiModelRanking.ForInteractiveChat(
        [
            new GeminiModel { Name = "  " },
            Model("gemini-2.5-flash")
        ]);

        Assert.Equal("gemini-2.5-flash", Assert.Single(ordered).GetModelIdentifier());
    }

    [Fact]
    public void ForInteractiveChat_IsDeterministic()
    {
        List<GeminiModel> models = [Model("gemini-2.0-flash"), Model("gemini-2.5-flash"), Model("gemini-2.5-pro")];

        Assert.Equal(
            GeminiModelRanking.ForInteractiveChat(models).Select(m => m.GetModelIdentifier()),
            GeminiModelRanking.ForInteractiveChat(models).Select(m => m.GetModelIdentifier()));
    }

    [Fact]
    public void RecommendDefault_PrefersStableFlash() =>
        Assert.Equal(
            "gemini-2.5-flash",
            GeminiModelRanking.RecommendDefault(
            [
                Model("gemini-1.5-pro"),
                Model("gemini-2.5-flash"),
                Model("gemini-2.5-flash-preview-09-2025")
            ]));

    [Fact]
    public void RecommendDefault_ReturnsNullForEmptyInput() =>
        Assert.Null(GeminiModelRanking.RecommendDefault([]));

    [Fact]
    public void Score_RanksFlashAboveProAndPenalisesLite()
    {
        Assert.True(GeminiModelRanking.Score("gemini-2.5-flash") > GeminiModelRanking.Score("gemini-2.5-pro"));
        Assert.True(GeminiModelRanking.Score("gemini-2.5-flash") > GeminiModelRanking.Score("gemini-2.5-flash-lite"));
        Assert.True(GeminiModelRanking.Score("gemini-2.5-flash") > GeminiModelRanking.Score("gemini-2.0-flash"));
    }

    [Theory]
    [InlineData("gemini-4-hydrogen", 70)]
    [InlineData("gemini-3.8-flash", 66)]
    [InlineData("gemini-3.5-pro", 60)]
    [InlineData("gemini-3-flash-preview", 50)]
    [InlineData("gemini-2.5-flash", 40)]
    [InlineData("gemini-2.0-flash", 30)]
    [InlineData("gemini-1.5-pro", 20)]
    [InlineData("gemini-2.5-computer-use-preview-10-2025", 40)]
    [InlineData("gemini-exp-1206", 0)]
    [InlineData("gemini-flash-latest", 0)]
    [InlineData("gemma-4-31b-it", 0)]
    public void VersionScore_WeightsNewerFamiliesHigher(string id, int expected) =>
        Assert.Equal(expected, GeminiModelRanking.VersionScore(id));

    [Theory]
    [InlineData(ModelCapability.TextGeneration, "generateContent")]
    [InlineData(ModelCapability.ChatCompletion, "generateContent")]
    [InlineData(ModelCapability.CodeGeneration, "generateContent")]
    [InlineData(ModelCapability.ImageGeneration, "predict")]
    public void MethodFor_MapsCapabilities(ModelCapability capability, string expected) =>
        Assert.Equal(expected, GeminiModelRanking.MethodFor(capability));

    [Fact]
    public void MethodFor_RejectsUndefinedCapability() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GeminiModelRanking.MethodFor((ModelCapability)999));

    [Fact]
    public void Recommend_HonoursCapabilityFilter()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("imagen-4.0-generate", methods: ["predict"]), Model("gemini-2.5-flash")],
            ModelSelectionCriteria.Default);

        Assert.Equal("gemini-2.5-flash", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_ExcludesPreviewsWhenStabilityPreferred()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-3.0-flash-preview"), Model("gemini-2.5-flash")],
            ModelSelectionCriteria.Default);

        Assert.Equal("gemini-2.5-flash", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_AllowsPreviewsWhenStabilityNotRequired()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-3.0-flash-preview")],
            new ModelSelectionCriteria { Preference = ModelPreference.Fastest, PreferStable = false });

        Assert.Equal("gemini-3.0-flash-preview", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_MostCapablePrefersLargestContext()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-2.5-flash", input: 1_000_000), Model("gemini-2.5-pro", input: 2_000_000)],
            new ModelSelectionCriteria { Preference = ModelPreference.MostCapable });

        Assert.Equal("gemini-2.5-pro", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_AppliesTokenFloors()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-2.5-flash", input: 1_000, output: 1_000), Model("gemini-2.5-pro", input: 2_000_000, output: 64_000)],
            ModelSelectionCriteria.HighCapacity);

        Assert.Equal("gemini-2.5-pro", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_ReturnsNullWhenNothingMatches() =>
        Assert.Null(GeminiModelRanking.Recommend(
            [Model("gemini-2.5-flash", input: 10, output: 10)],
            ModelSelectionCriteria.HighCapacity));

    [Fact]
    public void Recommend_FallsBackWhenNoFastModelExists()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-2.5-pro")],
            new ModelSelectionCriteria { Preference = ModelPreference.Fastest });

        Assert.Equal("gemini-2.5-pro", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_BalancedUsesInteractiveOrdering()
    {
        GeminiModel? chosen = GeminiModelRanking.Recommend(
            [Model("gemini-2.0-flash"), Model("gemini-2.5-flash")],
            new ModelSelectionCriteria { Preference = ModelPreference.Balanced });

        Assert.Equal("gemini-2.5-flash", chosen!.GetModelIdentifier());
    }

    [Fact]
    public void Recommend_RejectsNullCollection() =>
        Assert.Throws<ArgumentNullException>(() => GeminiModelRanking.Recommend(null!));
}
