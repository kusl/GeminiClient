using GeminiClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClientConsole;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using IHost host = BuildHost(args);

        try
        {
            using IServiceScope scope = host.Services.CreateScope();
            AppRunner runner = scope.ServiceProvider.GetRequiredService<AppRunner>();
            await runner.RunAsync();
            return 0;
        }
        catch (OptionsValidationException ex)
        {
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
            {
                logging.ClearProviders();
                logging.AddConfiguration(context.Configuration.GetSection("Logging"));
                logging.AddProvider(new FileLoggerProvider(minLevel: LogLevel.Trace));
            })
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
                services.AddTransient<ConsoleModelSelector>();
                services.AddTransient<AppRunner>();
            })
            .Build();

    private static void WriteStartupError(string message)
    {
        ConsoleSafe.SetColor(ConsoleColor.Red);
        Console.Error.WriteLine($"ERROR: {message}");
        ConsoleSafe.ResetColor();
    }
}
