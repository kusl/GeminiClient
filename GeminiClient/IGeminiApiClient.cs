using GeminiClient.Models;

namespace GeminiClient;

public interface IGeminiApiClient
{
    Task<string?> GenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default);

    Task<string?> GenerateContentAsync(string modelName, List<Content> history, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> StreamGenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> StreamGenerateContentAsync(string modelName, List<Content> history, CancellationToken cancellationToken = default);
}
