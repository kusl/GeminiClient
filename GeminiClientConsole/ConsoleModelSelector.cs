using GeminiClient;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClientConsole;

public sealed class ConsoleModelSelector
{
    public const string FallbackDefault = "gemini-2.5-flash";

    private static readonly TimeSpan s_selectionTimeout = TimeSpan.FromMinutes(5);

    private readonly IModelService _modelService;
    private readonly GeminiApiOptions _options;
    private readonly ILogger<ConsoleModelSelector> _logger;
    private readonly PromptReader _promptReader;
    private IReadOnlyList<GeminiModel> _cachedModels = [];

    public ConsoleModelSelector(
        IModelService modelService,
        IOptions<GeminiApiOptions> options,
        ILogger<ConsoleModelSelector> logger,
        PromptReader promptReader)
    {
        _modelService = modelService ?? throw new ArgumentNullException(nameof(modelService));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _promptReader = promptReader ?? throw new ArgumentNullException(nameof(promptReader));
    }

    public static ModelSelectionCriteria CriteriaFor(string? preference) => new()
    {
        Preference = Enum.TryParse(preference, ignoreCase: true, out ModelPreference parsed) && Enum.IsDefined(parsed)
            ? parsed
            : ModelPreference.Fastest,
        RequiredCapability = ModelCapability.TextGeneration,
        PreferStable = true
    };

    public async Task<string> SelectInitialModelAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_options.DefaultModel))
        {
            string configured = GeminiModel.NormalizeIdentifier(_options.DefaultModel);
            _logger.LogInformation("Model selected: {Model} (configured)", configured);
            return configured;
        }

        return await SelectModelInteractivelyAsync(cancellationToken);
    }

    public async Task<string> SelectModelInteractivelyAsync(CancellationToken cancellationToken = default)
    {
        await _promptReader.BufferWhileAsync(LoadModelsAsync(cancellationToken));

        string defaultName =
            GeminiModelRanking.Recommend(_cachedModels, CriteriaFor(_options.ModelPreference))?.GetModelIdentifier()
            ?? GeminiModelRanking.RecommendDefault(_cachedModels)
            ?? FallbackDefault;

        Console.WriteLine();
        ConsoleSafe.WriteLineColored("🤖 Available Gemini models:", ConsoleColor.White);
        ConsoleSafe.WriteLineColored("═══════════════════════════", ConsoleColor.DarkGray);

        for (int i = 0; i < _cachedModels.Count; i++)
        {
            GeminiModel model = _cachedModels[i];
            string identifier = model.GetModelIdentifier();
            string description = Formatting.Truncate(model.Description ?? model.DisplayName ?? "Google Gemini model", 57);

            string tag = GeminiModelRanking.IsSpecialised(identifier)
                ? " (specialised)"
                : GeminiModelRanking.IsUnstable(identifier) ? " (preview)" : string.Empty;

            ConsoleSafe.WriteColored($"  [{i + 1}] ", ConsoleColor.Cyan);
            ConsoleSafe.WriteColored(identifier, ConsoleColor.White);
            ConsoleSafe.WriteLineColored($"{tag} — {description}", ConsoleColor.DarkGray);
        }

        if (_cachedModels.Count == 0)
        {
            ConsoleSafe.WriteLineColored($"  (no models returned; will use {defaultName})", ConsoleColor.DarkGray);
            return defaultName;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine();
            ConsoleSafe.WriteColored(
                $"Select a model (1-{_cachedModels.Count}) or press Enter for default [{defaultName}]: ",
                ConsoleColor.Yellow);

            string? input = await ReadSelectionAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(input))
            {
                _logger.LogInformation("Model selected: {Model} (default)", defaultName);
                return defaultName;
            }

            if (int.TryParse(input, out int selection) && selection >= 1 && selection <= _cachedModels.Count)
            {
                string selected = _cachedModels[selection - 1].GetModelIdentifier();
                _logger.LogInformation("Model selected: {Model}", selected);
                return selected;
            }

            ConsoleSafe.WriteLineColored(
                $"❌ Invalid selection. Choose a number between 1 and {_cachedModels.Count}.",
                ConsoleColor.Red);
        }

        return defaultName;
    }

    public static IReadOnlyList<GeminiModel> FallbackModels() =>
    [
        new GeminiModel { Name = "models/gemini-2.5-flash", DisplayName = "Gemini 2.5 Flash", Description = "Fast and efficient (fallback)" },
        new GeminiModel { Name = "models/gemini-2.5-pro", DisplayName = "Gemini 2.5 Pro", Description = "High capability (fallback)" },
        new GeminiModel { Name = "models/gemini-2.0-flash", DisplayName = "Gemini 2.0 Flash", Description = "Balanced performance (fallback)" }
    ];

    private async Task LoadModelsAsync(CancellationToken cancellationToken)
    {
        if (_cachedModels.Count > 0)
        {
            return;
        }

        using CancellationTokenSource spinnerCts = new();
        Task spinner = Spinner.RunAsync("Fetching available models…", spinnerCts.Token);

        List<GeminiModel> models = [];
        try
        {
            IReadOnlyList<GeminiModel> fetched =
                await _modelService.GetModelsByCapabilityAsync(ModelCapability.TextGeneration, cancellationToken);
            models = [.. fetched];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Model fetch cancelled; using fallback list");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch models from the API; using fallback list");
        }
        finally
        {
            await Spinner.StopAsync(spinnerCts, spinner);
        }

        if (models.Count == 0)
        {
            models = [.. FallbackModels()];
        }

        _cachedModels = GeminiModelRanking.ForInteractiveChat(models);
    }

    private async Task<string?> ReadSelectionAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_selectionTimeout);

        PromptInput? input = await _promptReader.ReadAsync(timeout.Token);
        if (input is null && timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            ConsoleSafe.WriteLineColored("\n⏰ Selection timed out — using default model.", ConsoleColor.Yellow);
        }

        return input?.Text;
    }
}
