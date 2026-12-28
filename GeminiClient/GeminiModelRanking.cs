using System.Globalization;
using System.Text.RegularExpressions;
using GeminiClient.Models;

namespace GeminiClient;

public static partial class GeminiModelRanking
{
    public const string GenerateContentMethod = "generateContent";
    public const string PredictMethod = "predict";

    private static readonly string[] s_specialisedMarkers =
    [
        "image", "vision", "tts", "audio", "speech", "embedding", "aqa",
        "robotics", "computer-use", "lyria", "music", "deep-research", "antigravity", "nano-banana",
        "omni", "transcribe"
    ];

    private static readonly string[] s_unstableMarkers =
    [
        "preview", "experimental", "-exp", "learnlm"
    ];

    public static bool IsSpecialised(string identifier) => ContainsAny(identifier, s_specialisedMarkers);

    public static bool IsUnstable(string identifier) => ContainsAny(identifier, s_unstableMarkers);

    public static bool IsFast(string identifier) =>
        identifier.Contains("flash", StringComparison.OrdinalIgnoreCase)
        || identifier.Contains("lite", StringComparison.OrdinalIgnoreCase);

    public static bool IsHighCapability(string identifier) =>
        identifier.Contains("pro", StringComparison.OrdinalIgnoreCase)
        || identifier.Contains("ultra", StringComparison.OrdinalIgnoreCase);

    public static bool IsGeneralPurposeText(string identifier) =>
        !IsSpecialised(identifier)
        && (identifier.Contains("gemini", StringComparison.OrdinalIgnoreCase)
            || identifier.Contains("gemma", StringComparison.OrdinalIgnoreCase));

    public static string MethodFor(ModelCapability capability) => capability switch
    {
        ModelCapability.TextGeneration => GenerateContentMethod,
        ModelCapability.ChatCompletion => GenerateContentMethod,
        ModelCapability.CodeGeneration => GenerateContentMethod,
        ModelCapability.ImageGeneration => PredictMethod,
        _ => throw new ArgumentOutOfRangeException(nameof(capability), capability, "Unknown model capability.")
    };

    public static bool Supports(GeminiModel model, ModelCapability capability) =>
        model.SupportedGenerationMethods?.Contains(MethodFor(capability), StringComparer.OrdinalIgnoreCase) == true;

    public static IReadOnlyList<GeminiModel> ForInteractiveChat(IEnumerable<GeminiModel> models) =>
        [.. models
            .Where(m => !string.IsNullOrWhiteSpace(m.Name))
            .OrderByDescending(m => IsGeneralPurposeText(m.GetModelIdentifier()))
            .ThenBy(m => IsSpecialised(m.GetModelIdentifier()))
            .ThenBy(m => IsUnstable(m.GetModelIdentifier()))
            .ThenByDescending(m => Score(m.GetModelIdentifier()))
            .ThenByDescending(m => m.GetModelIdentifier(), StringComparer.OrdinalIgnoreCase)];

    public static string? RecommendDefault(IEnumerable<GeminiModel> models) =>
        ForInteractiveChat(models).FirstOrDefault()?.GetModelIdentifier();

    public static GeminiModel? Recommend(IEnumerable<GeminiModel> models, ModelSelectionCriteria? criteria = null)
    {
        ArgumentNullException.ThrowIfNull(models);
        criteria ??= ModelSelectionCriteria.Default;

        IEnumerable<GeminiModel> candidates = models.Where(m => !string.IsNullOrWhiteSpace(m.Name));

        if (criteria.RequiredCapability is { } capability)
        {
            candidates = candidates.Where(m => Supports(m, capability));
        }

        if (criteria.PreferStable)
        {
            candidates = candidates.Where(m => !IsUnstable(m.GetModelIdentifier()));
        }

        if (criteria.MinInputTokens is { } minimumInput)
        {
            candidates = candidates.Where(m => m.InputTokenLimit >= minimumInput);
        }

        if (criteria.MinOutputTokens is { } minimumOutput)
        {
            candidates = candidates.Where(m => m.OutputTokenLimit >= minimumOutput);
        }

        List<GeminiModel> eligible = [.. candidates];
        if (eligible.Count == 0)
        {
            return null;
        }

        return criteria.Preference switch
        {
            ModelPreference.MostCapable => MostCapable(eligible),
            ModelPreference.Fastest => Fastest(eligible),
            _ => ForInteractiveChat(eligible).FirstOrDefault()
        };
    }

    public static int Score(string identifier)
    {
        int score = 0;

        if (identifier.Contains("flash", StringComparison.OrdinalIgnoreCase))
        {
            score += 100;
        }

        if (identifier.Contains("pro", StringComparison.OrdinalIgnoreCase))
        {
            score += 20;
        }

        if (identifier.Contains("lite", StringComparison.OrdinalIgnoreCase))
        {
            score -= 10;
        }

        return score + VersionScore(identifier);
    }

    public static int VersionScore(string identifier)
    {
        Match version = VersionPattern().Match(identifier);
        if (!version.Success)
        {
            return 0;
        }

        int major = int.Parse(version.Groups["major"].ValueSpan, CultureInfo.InvariantCulture);
        int minor = version.Groups["minor"] is { Success: true } group
            ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture)
            : 0;

        return Math.Max(0, (major * 20) + (minor * 2) - 10);
    }

    private static GeminiModel? MostCapable(List<GeminiModel> eligible)
    {
        List<GeminiModel> capable = [.. eligible.Where(m => IsHighCapability(m.GetModelIdentifier()))];
        List<GeminiModel> pool = capable.Count > 0 ? capable : eligible;

        return pool
            .OrderByDescending(m => m.InputTokenLimit ?? 0)
            .ThenByDescending(m => VersionScore(m.GetModelIdentifier()))
            .ThenByDescending(m => m.GetModelIdentifier(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static GeminiModel? Fastest(List<GeminiModel> eligible)
    {
        List<GeminiModel> fast = [.. eligible.Where(m => IsFast(m.GetModelIdentifier()))];
        return ForInteractiveChat(fast.Count > 0 ? fast : eligible).FirstOrDefault();
    }

    private static bool ContainsAny(string identifier, string[] markers)
    {
        foreach (string marker in markers)
        {
            if (identifier.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^gemini-(?:[a-z]+-)*(?<major>\d{1,2})(?:\.(?<minor>\d{1,2}))?(?=-|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
