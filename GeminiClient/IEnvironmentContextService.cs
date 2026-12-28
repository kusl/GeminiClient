using GeminiClient.Models;

namespace GeminiClient;

public interface IEnvironmentContextService
{
    ContextSections Sections { get; set; }

    Content? GetSystemInstruction(string modelName);
}
