namespace GeminiClient;

public enum HostPlatform
{
    Windows,
    MacOs,
    Unix
}

public readonly record struct PathEnvironment(
    HostPlatform Platform,
    string Home,
    string LocalApplicationData,
    string RoamingApplicationData,
    string? XdgDataHome,
    string? XdgConfigHome);

public static class AppPaths
{
    public const string WindowsFolderName = "GeminiClient";
    public const string UnixFolderName = "gemini-client";
    public const string LogFolderName = "logs";
    public const string ConfigFileName = "appsettings.json";

    public static HostPlatform DetectPlatform() =>
        OperatingSystem.IsWindows() ? HostPlatform.Windows
        : OperatingSystem.IsMacOS() ? HostPlatform.MacOs
        : HostPlatform.Unix;

    public static PathEnvironment Current() => new(
        DetectPlatform(),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetEnvironmentVariable("XDG_DATA_HOME"),
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"));

    public static string DataDirectory(PathEnvironment environment) => environment.Platform switch
    {
        HostPlatform.Windows => Path.Combine(environment.LocalApplicationData, WindowsFolderName),
        HostPlatform.MacOs => Path.Combine(environment.Home, "Library", "Application Support", WindowsFolderName),
        _ => Path.Combine(
            Or(environment.XdgDataHome, Path.Combine(environment.Home, ".local", "share")),
            UnixFolderName)
    };

    public static string ConfigDirectory(PathEnvironment environment) => environment.Platform switch
    {
        HostPlatform.Windows => Path.Combine(environment.RoamingApplicationData, WindowsFolderName),
        HostPlatform.MacOs => Path.Combine(environment.Home, "Library", "Application Support", WindowsFolderName),
        _ => Path.Combine(
            Or(environment.XdgConfigHome, Path.Combine(environment.Home, ".config")),
            UnixFolderName)
    };

    public static string LogDirectory(PathEnvironment environment) =>
        Path.Combine(DataDirectory(environment), LogFolderName);

    public static string ConfigFilePath(PathEnvironment environment) =>
        Path.Combine(ConfigDirectory(environment), ConfigFileName);

    public static string DataDirectory() => DataDirectory(Current());

    public static string ConfigDirectory() => ConfigDirectory(Current());

    public static string LogDirectory() => LogDirectory(Current());

    public static string ConfigFilePath() => ConfigFilePath(Current());

    private static string Or(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
