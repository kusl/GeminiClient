using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClient;

public sealed class EnvironmentContextService : IEnvironmentContextService
{
    private readonly ILogger<EnvironmentContextService> _logger;
    private readonly Lazy<ShellInfo?> _shell = new(() => ShellDetector.Detect(ShellDetector.Current()));

    public EnvironmentContextService(ILogger<EnvironmentContextService> logger, IOptions<GeminiApiOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentNullException.ThrowIfNull(options);

        Sections = ContextSectionNames.TryParse(options.Value.ContextSections, out ContextSections configured)
            ? configured
            : ContextSections.Default;
    }

    public ContextSections Sections { get; set; }

    public Content? GetSystemInstruction(string modelName)
    {
        ContextSections enabled = Sections;
        if (enabled == ContextSections.None)
        {
            _logger.LogDebug("Environment context is off; no system instruction is sent");
            return null;
        }

        List<ContextBlock> blocks = [];
        foreach (ContextSections section in ContextSectionNames.Individual.Where(section => enabled.HasFlag(section)))
        {
            if (TryRender(section, modelName) is { Length: > 0 } text)
            {
                blocks.Add(new ContextBlock(section, text));
            }
        }

        string instruction = EnvironmentContextText.Compose(enabled, blocks);
        _logger.LogDebug(
            "System instruction for {Model} ({Sections}; {Length} chars):{NewLine}{Instruction}",
            modelName, ContextSectionNames.Format(enabled), instruction.Length, Environment.NewLine, instruction);

        return new Content
        {
            Role = null,
            Parts = [new Part { Text = instruction }]
        };
    }

    private string? TryRender(ContextSections section, string modelName)
    {
        try
        {
            return Render(section, modelName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Context section {Section} could not be read and was left out", section);
            return null;
        }
    }

    private string? Render(ContextSections section, string modelName) => section switch
    {
        ContextSections.Time => EnvironmentContextText.RenderTime(DateTimeOffset.Now, TimeZoneInfo.Local),
        ContextSections.System => EnvironmentContextText.RenderSystem(
            OperatingSystemName(),
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture,
            _shell.Value),
        ContextSections.Locale => EnvironmentContextText.RenderLocale(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture),
        ContextSections.Client => EnvironmentContextText.RenderClient(ApplicationName(), GeminiModel.NormalizeIdentifier(modelName)),
        ContextSections.Project => EnvironmentContextText.RenderProject(ProjectProbe.Read(
            Directory.GetCurrentDirectory(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
        ContextSections.Hardware => EnvironmentContextText.RenderHardware(
            Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            PrimaryDrive()),
        _ => null
    };

    private static string OperatingSystemName() =>
        OperatingSystem.IsWindows() ? "Windows"
        : OperatingSystem.IsMacOS() ? "macOS"
        : OperatingSystem.IsLinux() ? "Linux"
        : RuntimeInformation.OSDescription;

    private static string ApplicationName()
    {
        AssemblyName? name = Assembly.GetEntryAssembly()?.GetName();
        return $"{name?.Name ?? nameof(GeminiClient)} {name?.Version}";
    }

    private static DriveSpace? PrimaryDrive()
    {
        DriveInfo drive = new(Path.GetPathRoot(AppContext.BaseDirectory) ?? "/");
        return drive.IsReady ? new DriveSpace(drive.AvailableFreeSpace, drive.TotalSize) : null;
    }
}
