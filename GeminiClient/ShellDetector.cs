namespace GeminiClient;

public sealed record ShellInfo(string Name, bool IsRunning);

public sealed record ShellEnvironment(
    HostPlatform Platform,
    IReadOnlyList<string> Ancestors,
    string? LoginShell,
    string? MsysSystem,
    string? CommandPrompt,
    string? PowerShellModulePath);

public static class ShellDetector
{
    public const int MaxAncestors = 10;

    private static readonly string[] s_unixShells =
        ["bash", "zsh", "fish", "sh", "dash", "ksh", "tcsh", "csh", "nu", "pwsh"];

    public static ShellEnvironment Current() => new(
        AppPaths.DetectPlatform(),
        ReadAncestors(),
        Environment.GetEnvironmentVariable("SHELL"),
        Environment.GetEnvironmentVariable("MSYSTEM"),
        Environment.GetEnvironmentVariable("PROMPT"),
        Environment.GetEnvironmentVariable("PSModulePath"));

    public static ShellInfo? Detect(ShellEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (environment.Platform == HostPlatform.Windows)
        {
            return DetectOnWindows(environment);
        }

        string? running = environment.Ancestors.Select(UnixShellName).FirstOrDefault(name => name is not null);
        if (running is not null)
        {
            return new ShellInfo(running, IsRunning: true);
        }

        string? login = UnixShellName(environment.LoginShell);
        return login is null ? null : new ShellInfo(login, IsRunning: false);
    }

    public static (string Name, int ParentId)? ParseProcessStat(string? stat)
    {
        if (string.IsNullOrWhiteSpace(stat))
        {
            return null;
        }

        int open = stat.IndexOf('(');
        int close = stat.LastIndexOf(')');
        if (open < 0 || close < open)
        {
            return null;
        }

        string[] fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length > 1 && int.TryParse(fields[1], out int parentId)
            ? (stat[(open + 1)..close], parentId)
            : null;
    }

    private static ShellInfo? DetectOnWindows(ShellEnvironment environment)
    {
        string modules = environment.PowerShellModulePath ?? string.Empty;
        List<string> candidates = [];

        if (!string.IsNullOrWhiteSpace(environment.MsysSystem))
        {
            candidates.Add("bash (Git Bash or MSYS2)");
        }

        if (!string.IsNullOrWhiteSpace(environment.CommandPrompt))
        {
            candidates.Add("Command Prompt (cmd.exe)");
        }

        if (modules.Contains(@"\Documents\PowerShell\Modules", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add("PowerShell 7 (pwsh)");
        }
        else if (modules.Contains(@"\Documents\WindowsPowerShell\Modules", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add("Windows PowerShell 5.1");
        }

        return candidates.Count == 1 ? new ShellInfo(candidates[0], IsRunning: true) : null;
    }

    private static string? UnixShellName(string? path)
    {
        string name = Path.GetFileName(path) ?? string.Empty;
        return s_unixShells.Contains(name, StringComparer.Ordinal) ? name : null;
    }

    private static List<string> ReadAncestors()
    {
        List<string> names = [];
        if (!OperatingSystem.IsLinux())
        {
            return names;
        }

        try
        {
            int processId = Environment.ProcessId;
            while (processId > 1 && names.Count < MaxAncestors)
            {
                if (ParseProcessStat(File.ReadAllText($"/proc/{processId}/stat")) is not { } process)
                {
                    break;
                }

                if (processId != Environment.ProcessId)
                {
                    names.Add(process.Name);
                }

                processId = process.ParentId;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return names;
        }

        return names;
    }
}
