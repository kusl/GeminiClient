namespace GeminiClient.Models;

public sealed class ModelSelectionCriteria
{
    public ModelPreference Preference { get; set; } = ModelPreference.Fastest;
    public ModelCapability? RequiredCapability { get; set; }
    public int? MinInputTokens { get; set; }
    public int? MinOutputTokens { get; set; }
    public bool PreferStable { get; set; } = true;

    public static ModelSelectionCriteria Default => new()
    {
        Preference = ModelPreference.Fastest,
        RequiredCapability = ModelCapability.TextGeneration,
        PreferStable = true
    };

    public static ModelSelectionCriteria HighCapacity => new()
    {
        Preference = ModelPreference.MostCapable,
        RequiredCapability = ModelCapability.TextGeneration,
        MinInputTokens = 100_000,
        MinOutputTokens = 8_000,
        PreferStable = true
    };
}

public enum ModelPreference
{
    Fastest,
    MostCapable,
    Balanced
}

public enum ModelCapability
{
    TextGeneration,
    CodeGeneration,
    ChatCompletion,
    ImageGeneration
}
