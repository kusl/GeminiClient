using System.Text.RegularExpressions;

namespace GeminiClient;

public sealed record ProjectInfo(
    string Directory,
    string? GitBranch,
    string? TargetFramework,
    IReadOnlyList<string> Files);

public static partial class ProjectProbe
{
    public const int MaxFiles = 10;

    private const string SharedPropertiesFile = "Directory.Build.props";

    private static readonly string[] s_projectExtensions = [".csproj", ".fsproj", ".vbproj"];

    private static readonly string[] s_solutionExtensions = [".slnx", ".sln"];

    private static readonly string[] s_knownFiles =
    [
        SharedPropertiesFile, "global.json", "package.json", "tsconfig.json", "pyproject.toml",
        "requirements.txt", "Cargo.toml", "go.mod", "pom.xml", "build.gradle", "build.gradle.kts",
        "CMakeLists.txt", "Makefile", "Gemfile", "composer.json", "Dockerfile"
    ];

    public static ProjectInfo Read(string directory, string? home)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        string? root = FindRepositoryRoot(directory);
        List<string> files = ProjectFiles(directory);

        if (files.Count == 0 && root is not null)
        {
            files = ProjectFiles(root);
        }

        return new ProjectInfo(
            Abbreviate(directory, home),
            root is null ? null : ReadBranch(root),
            FindTargetFramework(directory, root ?? directory),
            files);
    }

    public static string Abbreviate(string path, string? home)
    {
        if (string.IsNullOrWhiteSpace(home))
        {
            return path;
        }

        string relative = Path.GetRelativePath(home, path);
        if (relative == ".")
        {
            return "~";
        }

        bool outside = Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        return outside ? path : Path.Combine("~", relative);
    }

    public static string? ParseHead(string? head)
    {
        const string branchPrefix = "ref: refs/heads/";

        string value = (head ?? string.Empty).Trim();
        if (value.StartsWith(branchPrefix, StringComparison.Ordinal))
        {
            return value[branchPrefix.Length..];
        }

        return value.Length >= 40 && value.All(char.IsAsciiHexDigit) ? $"detached at {value[..7]}" : null;
    }

    public static string? ParseTargetFramework(string? project)
    {
        Match match = TargetFrameworkPattern().Match(project ?? string.Empty);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? FindRepositoryRoot(string directory)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            if (Path.Exists(Path.Combine(current.FullName, ".git")))
            {
                return current.FullName;
            }
        }

        return null;
    }

    private static string? ReadBranch(string root)
    {
        const string pointerPrefix = "gitdir:";

        string git = Path.Combine(root, ".git");
        if (File.Exists(git))
        {
            string pointer = File.ReadAllText(git).Trim();
            if (!pointer.StartsWith(pointerPrefix, StringComparison.Ordinal))
            {
                return null;
            }

            git = Path.GetFullPath(pointer[pointerPrefix.Length..].Trim(), root);
        }

        string head = Path.Combine(git, "HEAD");
        return File.Exists(head) ? ParseHead(File.ReadAllText(head)) : null;
    }

    private static string? FindTargetFramework(string directory, string root)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            IEnumerable<string> candidates = current.EnumerateFiles()
                .Where(file => HasExtension(file.Name, s_projectExtensions))
                .Select(file => file.FullName)
                .Order(StringComparer.Ordinal)
                .Append(Path.Combine(current.FullName, SharedPropertiesFile))
                .Where(File.Exists);

            foreach (string candidate in candidates)
            {
                if (ParseTargetFramework(File.ReadAllText(candidate)) is { } framework)
                {
                    return framework;
                }
            }

            if (current.FullName == new DirectoryInfo(root).FullName)
            {
                break;
            }
        }

        return null;
    }

    private static List<string> ProjectFiles(string directory) =>
        [.. new DirectoryInfo(directory).EnumerateFiles()
            .Select(file => file.Name)
            .Where(name => HasExtension(name, s_solutionExtensions)
                || HasExtension(name, s_projectExtensions)
                || s_knownFiles.Contains(name, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .Take(MaxFiles)];

    private static bool HasExtension(string name, string[] extensions) =>
        extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"<TargetFrameworks?>\s*([A-Za-z0-9.;\-]{1,100})\s*</TargetFrameworks?>", RegexOptions.CultureInvariant)]
    private static partial Regex TargetFrameworkPattern();
}
