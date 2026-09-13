using GeminiClient.Models;

namespace GeminiClient;

public interface IEnvironmentContextService
{
    Content GetSystemInstruction();
}
