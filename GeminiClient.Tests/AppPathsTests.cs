using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class AppPathsTests
{
    private static PathEnvironment Windows() => new(
        HostPlatform.Windows,
        Path.Combine("C:", "Users", "kusl"),
        Path.Combine("C:", "Users", "kusl", "AppData", "Local"),
        Path.Combine("C:", "Users", "kusl", "AppData", "Roaming"),
        null,
        null);

    private static PathEnvironment MacOs() => new(
        HostPlatform.MacOs,
        Path.Combine("/Users", "kusl"),
        Path.Combine("/Users", "kusl", ".local", "share"),
        Path.Combine("/Users", "kusl", ".config"),
        null,
        null);

    private static PathEnvironment Unix(string? dataHome = null, string? configHome = null) => new(
        HostPlatform.Unix,
        Path.Combine("/home", "kusl"),
        Path.Combine("/home", "kusl", ".local", "share"),
        Path.Combine("/home", "kusl", ".config"),
        dataHome,
        configHome);

    [Fact]
    public void Windows_UsesLocalAndRoamingApplicationData()
    {
        PathEnvironment environment = Windows();

        Assert.Equal(
            Path.Combine(environment.LocalApplicationData, AppPaths.WindowsFolderName),
            AppPaths.DataDirectory(environment));
        Assert.Equal(
            Path.Combine(environment.RoamingApplicationData, AppPaths.WindowsFolderName),
            AppPaths.ConfigDirectory(environment));
    }

    [Fact]
    public void MacOs_UsesApplicationSupport()
    {
        PathEnvironment environment = MacOs();
        string expected = Path.Combine(environment.Home, "Library", "Application Support", AppPaths.WindowsFolderName);

        Assert.Equal(expected, AppPaths.DataDirectory(environment));
        Assert.Equal(expected, AppPaths.ConfigDirectory(environment));
    }

    [Fact]
    public void Unix_FallsBackToXdgDefaults()
    {
        PathEnvironment environment = Unix();

        Assert.Equal(
            Path.Combine(environment.Home, ".local", "share", AppPaths.UnixFolderName),
            AppPaths.DataDirectory(environment));
        Assert.Equal(
            Path.Combine(environment.Home, ".config", AppPaths.UnixFolderName),
            AppPaths.ConfigDirectory(environment));
    }

    [Fact]
    public void Unix_HonoursXdgOverrides()
    {
        PathEnvironment environment = Unix(
            Path.Combine("/data", "xdg"),
            Path.Combine("/config", "xdg"));

        Assert.Equal(
            Path.Combine("/data", "xdg", AppPaths.UnixFolderName),
            AppPaths.DataDirectory(environment));
        Assert.Equal(
            Path.Combine("/config", "xdg", AppPaths.UnixFolderName),
            AppPaths.ConfigDirectory(environment));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Unix_TreatsBlankXdgValuesAsUnset(string value)
    {
        PathEnvironment environment = Unix(value, value);

        Assert.Equal(
            Path.Combine(environment.Home, ".local", "share", AppPaths.UnixFolderName),
            AppPaths.DataDirectory(environment));
        Assert.Equal(
            Path.Combine(environment.Home, ".config", AppPaths.UnixFolderName),
            AppPaths.ConfigDirectory(environment));
    }

    [Fact]
    public void LogDirectory_NestsUnderDataDirectory()
    {
        PathEnvironment environment = Unix();

        Assert.Equal(
            Path.Combine(AppPaths.DataDirectory(environment), AppPaths.LogFolderName),
            AppPaths.LogDirectory(environment));
    }

    [Fact]
    public void ConfigFilePath_NestsUnderConfigDirectory()
    {
        PathEnvironment environment = Windows();

        Assert.Equal(
            Path.Combine(AppPaths.ConfigDirectory(environment), AppPaths.ConfigFileName),
            AppPaths.ConfigFilePath(environment));
    }

    [Fact]
    public void DetectPlatform_ReturnsDefinedValue() =>
        Assert.True(Enum.IsDefined(AppPaths.DetectPlatform()));

    [Fact]
    public void Current_ProducesUsablePaths()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppPaths.DataDirectory()));
        Assert.False(string.IsNullOrWhiteSpace(AppPaths.ConfigDirectory()));
        Assert.EndsWith(AppPaths.LogFolderName, AppPaths.LogDirectory(), StringComparison.Ordinal);
        Assert.EndsWith(AppPaths.ConfigFileName, AppPaths.ConfigFilePath(), StringComparison.Ordinal);
    }
}
