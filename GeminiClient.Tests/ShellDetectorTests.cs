using GeminiClient;
using Xunit;

namespace GeminiClient.Tests;

public sealed class ShellDetectorTests
{
    private const string MachineModules =
        @"C:\Program Files\WindowsPowerShell\Modules;C:\WINDOWS\system32\WindowsPowerShell\v1.0\Modules";

    private const string DesktopModules = @"C:\Users\kusl\Documents\WindowsPowerShell\Modules;" + MachineModules;

    private const string CoreModules =
        @"C:\Users\kusl\OneDrive\Documents\PowerShell\Modules;C:\Program Files\PowerShell\Modules;" + DesktopModules;

    private static ShellEnvironment Unix(string? login, params string[] ancestors) =>
        new(HostPlatform.Unix, ancestors, login, null, null, null);

    private static ShellEnvironment Windows(string? msystem = null, string? prompt = null, string? modules = MachineModules) =>
        new(HostPlatform.Windows, [], null, msystem, prompt, modules);

    [Fact]
    public void Unix_PrefersTheRunningShellOverTheLoginShell()
    {
        ShellInfo shell = ShellDetector.Detect(Unix("/bin/bash", "dotnet", "fish", "bash", "systemd"))!;

        Assert.Equal("fish", shell.Name);
        Assert.True(shell.IsRunning);
    }

    [Fact]
    public void Unix_FallsBackToTheLoginShellAndSaysSo()
    {
        ShellInfo shell = ShellDetector.Detect(Unix("/usr/bin/zsh", "launchd"))!;

        Assert.Equal("zsh", shell.Name);
        Assert.False(shell.IsRunning);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/sbin/nologin")]
    public void Unix_ReportsNothingWithoutAKnownShell(string? login) =>
        Assert.Null(ShellDetector.Detect(Unix(login, "systemd")));

    [Theory]
    [InlineData(null, "$P$G", MachineModules, "Command Prompt (cmd.exe)")]
    [InlineData(null, null, CoreModules, "PowerShell 7 (pwsh)")]
    [InlineData(null, null, DesktopModules, "Windows PowerShell 5.1")]
    [InlineData("MINGW64", null, MachineModules, "bash (Git Bash or MSYS2)")]
    public void Windows_ReadsTheMarkerEachShellLeaves(string? msystem, string? prompt, string modules, string expected) =>
        Assert.Equal(expected, ShellDetector.Detect(Windows(msystem, prompt, modules))!.Name);

    [Fact]
    public void Windows_IgnoresTheMachineWideModulePath() =>
        Assert.Null(ShellDetector.Detect(Windows()));

    [Fact]
    public void Windows_DoesNotGuessBetweenNestedShells() =>
        Assert.Null(ShellDetector.Detect(Windows(prompt: "$P$G", modules: CoreModules)));

    [Theory]
    [InlineData("4242 (bash) S 4200 4242 4242 34816", "bash", 4200)]
    [InlineData("7 (tmux: server) S 1 7 7 0", "tmux: server", 1)]
    [InlineData("8 (odd) name)) R 12 8 8 0", "odd) name)", 12)]
    public void ParseProcessStat_ReadsNameAndParent(string stat, string name, int parentId)
    {
        (string Name, int ParentId) process = ShellDetector.ParseProcessStat(stat)!.Value;

        Assert.Equal(name, process.Name);
        Assert.Equal(parentId, process.ParentId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("4242 bash S 4200")]
    [InlineData("4242 (bash)")]
    [InlineData("4242 (bash) S x")]
    public void ParseProcessStat_RejectsMalformedInput(string? stat) =>
        Assert.Null(ShellDetector.ParseProcessStat(stat));

    [Fact]
    public void Current_ReadsTheRealEnvironment()
    {
        ShellEnvironment environment = ShellDetector.Current();

        Assert.Equal(AppPaths.DetectPlatform(), environment.Platform);
        Assert.InRange(environment.Ancestors.Count, 0, ShellDetector.MaxAncestors);
    }
}
