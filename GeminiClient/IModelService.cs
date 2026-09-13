using GeminiClient.Models;

namespace GeminiClient;

public interface IModelService
{
    Task<IReadOnlyList<GeminiModel>> GetAvailableModelsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GeminiModel>> GetModelsByCapabilityAsync(ModelCapability capability, CancellationToken cancellationToken = default);

    Task<GeminiModel?> GetModelAsync(string modelName, CancellationToken cancellationToken = default);

    Task<GeminiModel?> GetRecommendedModelAsync(ModelSelectionCriteria? criteria = null, CancellationToken cancellationToken = default);
}
