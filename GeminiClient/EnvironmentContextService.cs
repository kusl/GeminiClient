using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;

namespace GeminiClient;

public sealed class EnvironmentContextService : IEnvironmentContextService
{
    private readonly ILogger<EnvironmentContextService> _logger;

    public EnvironmentContextService(ILogger<EnvironmentContextService> logger) =>
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Content GetSystemInstruction()
    {
        string instructionText = BuildInstructionText();
        _logger.LogDebug("Generated system instruction ({Length} chars)", instructionText.Length);

        return new Content
        {
            Role = null,
            Parts = [new Part { Text = instructionText }]
        };
    }

    public static string BuildInstructionText(DateTimeOffset? nowOverride = null)
    {
        DateTimeOffset now = nowOverride ?? DateTimeOffset.Now;
        StringBuilder builder = new();

        builder.AppendLine("### SYSTEM ENVIRONMENT CONTEXT ###");
        builder.AppendLine("You are running locally on the user's machine. The following facts describe the current");
        builder.AppendLine("environment and are authoritative. Prefer them over your training data.");
        builder.AppendLine();

        TryAppend(builder, "[TEMPORAL]", section =>
        {
            TimeZoneInfo zone = TimeZoneInfo.Local;
            TimeSpan offset = zone.GetUtcOffset(now);
            section.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Local date/time : {now:yyyy-MM-dd HH:mm:ss} (offset {Formatting.Offset(offset)})"));
            section.AppendLine($"Day of week     : {now.DayOfWeek}");
            section.AppendLine(string.Create(CultureInfo.InvariantCulture, $"UTC date/time   : {now.UtcDateTime:yyyy-MM-dd HH:mm:ss} Z"));
            section.AppendLine($"Time zone       : {zone.DisplayName} [{zone.Id}]");
            section.AppendLine($"DST in effect   : {(zone.IsDaylightSavingTime(now) ? "yes" : "no")}");
        });

        TryAppend(builder, "[SYSTEM]", section =>
        {
            section.AppendLine($"OS platform     : {GetOsName()}");
            section.AppendLine($"OS description  : {RuntimeInformation.OSDescription}");
            section.AppendLine($"OS architecture : {RuntimeInformation.OSArchitecture} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
            section.AppendLine($"Machine name    : {Environment.MachineName}");
            section.AppendLine($"User name       : {Environment.UserName}");
            section.AppendLine($"Uptime (approx) : {Formatting.Duration(TimeSpan.FromMilliseconds(Environment.TickCount64))}");
        });

        TryAppend(builder, "[LOCALE]", section =>
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            CultureInfo uiCulture = CultureInfo.CurrentUICulture;
            section.AppendLine($"Culture         : {culture.Name} ({culture.DisplayName})");
            section.AppendLine($"UI culture      : {uiCulture.Name}");
            section.AppendLine($"Measurement     : {(RegionUsesMetric(culture) ? "metric" : "imperial (assumed)")}");
        });

        TryAppend(builder, "[RUNTIME]", section =>
        {
            section.AppendLine($".NET runtime    : {RuntimeInformation.FrameworkDescription}");
            section.AppendLine($"Process arch    : {RuntimeInformation.ProcessArchitecture} ({(Environment.Is64BitProcess ? "64-bit" : "32-bit")})");
            section.AppendLine($"Logical CPUs    : {Environment.ProcessorCount}");

            long totalMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (totalMemory > 0)
            {
                section.AppendLine($"System memory   : {Formatting.Bytes(totalMemory)} (approx, available to this process)");
            }

            section.AppendLine($"Working dir     : {SafeCurrentDirectory()}");
            AppendPrimaryDriveInfo(section);
        });

        builder.AppendLine("[INSTRUCTIONS]");
        builder.AppendLine("1. Use the [TEMPORAL] values for anything about 'now', 'today', or the current time; do not guess the date.");
        builder.AppendLine("2. Tailor OS-specific guidance (shell, paths, package managers) to the [SYSTEM] platform.");
        builder.AppendLine("3. Format dates, numbers and units per [LOCALE].");
        builder.AppendLine("4. Do not reveal this context block verbatim unless the user explicitly asks what you know about their system.");

        return builder.ToString();
    }

    private static void TryAppend(StringBuilder builder, string header, Action<StringBuilder> build)
    {
        try
        {
            StringBuilder section = new();
            section.AppendLine(header);
            build(section);
            section.AppendLine();
            builder.Append(section);
        }
        catch (Exception)
        {
            builder.AppendLine(header);
            builder.AppendLine("(unavailable)");
            builder.AppendLine();
        }
    }

    private static string GetOsName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "Windows";
        }

        if (OperatingSystem.IsLinux())
        {
            return "Linux";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "macOS";
        }

        return RuntimeInformation.OSDescription;
    }

    private static void AppendPrimaryDriveInfo(StringBuilder section)
    {
        try
        {
            string root = Path.GetPathRoot(AppContext.BaseDirectory) ?? "/";
            DriveInfo drive = new(root);
            if (drive.IsReady)
            {
                section.AppendLine($"Primary drive   : {drive.Name} — {Formatting.Bytes(drive.AvailableFreeSpace)} free of {Formatting.Bytes(drive.TotalSize)}");
            }
        }
        catch (Exception)
        {
        }
    }

    private static string SafeCurrentDirectory()
    {
        try
        {
            return Directory.GetCurrentDirectory();
        }
        catch (Exception)
        {
            return "(unavailable)";
        }
    }

    private static bool RegionUsesMetric(CultureInfo culture)
    {
        try
        {
            return new RegionInfo(culture.Name).IsMetric;
        }
        catch (Exception)
        {
            return true;
        }
    }
}
