using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using GeminiClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClientConsole;

public static class Program
{
    public const string LibraryLogCategory = "GeminiClient";
    public const string ConsoleLogCategory = "GeminiClientConsole";

    public static async Task<int> Main(string[] args)
    {
        using IHost host = BuildHost(args);
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(ConsoleLogCategory);
        LogStartup(logger);

        try
        {
            using IServiceScope scope = host.Services.CreateScope();
            AppRunner runner = scope.ServiceProvider.GetRequiredService<AppRunner>();
            await runner.RunAsync();
            return 0;
        }
        catch (OptionsValidationException ex)
        {
            logger.LogError(ex, "Configuration validation failed");
            WriteStartupError("Configuration validation failed:");

            foreach (string failure in ex.Failures)
            {
                Console.Error.WriteLine($"  - {failure}");
            }

            Console.Error.WriteLine();
            Console.Error.WriteLine("Set your Gemini API key using any of the following:");
            Console.Error.WriteLine("  • Environment variable: GeminiSettings__ApiKey=your-key");
            Console.Error.WriteLine($"  • Per-user config file : {AppPaths.ConfigFilePath()}");
            Console.Error.WriteLine("  • dotnet user-secrets (development)");
            return 1;
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Application startup failed");
            WriteStartupError($"Application startup failed: {ex.Message}");
            return 2;
        }
    }

    public static IHost BuildHost(string[] args) =>
        Host.CreateDefaultBuilder(args)
            .ConfigureAppConfiguration((context, config) =>
            {
                config.Sources.Clear();
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);
                config.AddJsonFile($"appsettings.{context.HostingEnvironment.EnvironmentName}.json", optional: true, reloadOnChange: false);
                config.AddJsonFile(AppPaths.ConfigFilePath(), optional: true, reloadOnChange: false);
                config.AddEnvironmentVariables();

                if (context.HostingEnvironment.IsDevelopment())
                {
                    config.AddUserSecrets<AppRunner>(optional: true);
                }

                config.AddCommandLine(args);
            })
            .ConfigureLogging((context, logging) =>
                ConfigureLogging(logging, context.Configuration, new FileLoggerProvider(minLevel: LogLevel.Trace)))
            .ConfigureServices((context, services) =>
            {
                IConfigurationSection section = context.Configuration.GetSection(ServiceCollectionExtensions.DefaultSectionName);

                if (!section.Exists())
                {
                    WriteStartupError(
                        $"Configuration section '{ServiceCollectionExtensions.DefaultSectionName}' not found. "
                        + "Check appsettings.json, the per-user config file, user secrets, or environment variables.");
                }

                services.AddGeminiApiClient(section);
                services.AddSingleton<ConversationLogger>();
                services.AddSingleton<IConsoleInput, ConsoleInput>();
                services.AddSingleton<PromptReader>();
                services.AddTransient<ConsoleModelSelector>();
                services.AddTransient<AppRunner>();
            })
            .Build();

    public static void ConfigureLogging(ILoggingBuilder logging, IConfiguration configuration, ILoggerProvider provider)
    {
        ArgumentNullException.ThrowIfNull(logging);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(provider);

        GeminiApiOptions options = new();
        ServiceCollectionExtensions.Bind(configuration.GetSection(ServiceCollectionExtensions.DefaultSectionName), options);

        logging.ClearProviders();
        logging.AddFilter(LibraryLogCategory, LogLevel.Debug);
        logging.AddConfiguration(configuration.GetSection("Logging"));

        if (options.EnableDetailedLogging)
        {
            logging.AddFilter(LibraryLogCategory, LogLevel.Trace);
            logging.AddFilter(ConsoleLogCategory, LogLevel.Trace);
        }

        logging.AddProvider(provider);
    }

    private static void LogStartup(ILogger logger) => logger.LogInformation(
        "Version {Version} on {OperatingSystem} ({Architecture}), {Runtime}, culture {Culture}, redirected in/out/error {Input}/{Output}/{Error}, base directory {BaseDirectory}",
        Assembly.GetExecutingAssembly().GetName().Version,
        RuntimeInformation.OSDescription,
        RuntimeInformation.ProcessArchitecture,
        RuntimeInformation.FrameworkDescription,
        CultureInfo.CurrentCulture.Name,
        Console.IsInputRedirected,
        Console.IsOutputRedirected,
        Console.IsErrorRedirected,
        AppContext.BaseDirectory);

    private static void WriteStartupError(string message)
    {
        ConsoleSafe.SetColor(ConsoleColor.Red);
        Console.Error.WriteLine($"ERROR: {message}");
        ConsoleSafe.ResetColor();
    }
}
