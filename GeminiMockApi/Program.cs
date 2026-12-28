namespace GeminiMockApi;

public static class Program
{
    public const string CorsPolicyName = "AllowAll";
    public const string ListenUrl = "http://localhost:5000";

    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        builder.Services.AddControllers();
        builder.Services.AddOpenApi();
        builder.Services.AddCors(options => options.AddPolicy(
            CorsPolicyName,
            policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

        WebApplication app = builder.Build();

        app.UseCors(CorsPolicyName);
        app.MapOpenApi();
        app.MapControllers();

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("=================================================");
        Console.WriteLine("   ♊ GEMINI MOCK API RUNNING");
        Console.WriteLine($"   📡 Listening on: {ListenUrl}");
        Console.WriteLine("   🧪 Prompts: 'chunks,delayMs,words' or 'simulate:429|daily|quota|503|500|400|404|block|cut|limit|error'");
        Console.ResetColor();

        app.Run(ListenUrl);
    }
}
