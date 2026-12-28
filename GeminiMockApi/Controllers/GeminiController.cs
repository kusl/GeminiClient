using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GeminiMockApi.Models;
using Microsoft.AspNetCore.Mvc;

namespace GeminiMockApi.Controllers;

[ApiController]
[Route("v1beta/models")]
public sealed class GeminiController(ILogger<GeminiController> logger) : ControllerBase
{
    public const string SimulatePrefix = "simulate:";
    public const string CutEnding = "cut";
    public const string LimitEnding = "limit";
    public const string ErrorEnding = "error";

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly string[] s_words =
    [
        "lorem", "ipsum", "dolor", "sit", "amet", "consectetur",
        "performance", "testing", "stream", "dotnet", "async", "task"
    ];

    [HttpGet]
    public IActionResult GetModels()
    {
        ModelListResponse response = new(
        [
            new GeminiModel(
                "models/gemini-mock-turbo",
                "Gemini Mock Turbo (Local)",
                "Local simulation. Prompts: '100,20,50' (chunks,delayMs,words); 'simulate:429|daily|quota|503|500|400|404|block|cut|limit|error'",
                ["generateContent"]),
            new GeminiModel(
                "models/gemini-mock-pro",
                "Gemini Mock Pro (Local)",
                "Second local model, used to exercise the model picker.",
                ["generateContent"])
        ]);

        return Ok(response);
    }

    [HttpPost("{model}:generateContent")]
    public IActionResult GenerateContent(string model, [FromBody] GeminiRequest request)
    {
        string prompt = ExtractPrompt(request);

        if (TryBuildSimulation(prompt, out int? statusCode, out string? payload))
        {
            return new ContentResult
            {
                Content = payload,
                ContentType = "application/json",
                StatusCode = statusCode ?? StatusCodes.Status200OK
            };
        }

        logger.LogInformation("generateContent for {Model}", model);

        GeminiResponse response = new([new Candidate(new Content([new Part(Lorem(50))]), FinishReasonFor(EndingOf(prompt)))]);
        return Ok(response);
    }

    [HttpPost("{model}:streamGenerateContent")]
    public async Task StreamGenerateContent(string model, [FromBody] GeminiRequest request)
    {
        string prompt = ExtractPrompt(request);

        if (TryBuildSimulation(prompt, out int? statusCode, out string? payload))
        {
            Response.StatusCode = statusCode ?? StatusCodes.Status200OK;
            Response.ContentType = "application/json";
            await Response.WriteAsync(payload!);
            return;
        }

        string? ending = EndingOf(prompt);
        (int chunks, int delay, int words) = ending is null ? ParseStressParameters(prompt) : (5, 200, 10);
        logger.LogInformation(
            "streamGenerateContent for {Model}: {Chunks} chunk(s), {Delay}ms delay, {Words} word(s)",
            model, chunks, delay, words);

        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";

        await using StreamWriter writer = new(Response.Body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);

        for (int i = 0; i < chunks; i++)
        {
            if (HttpContext.RequestAborted.IsCancellationRequested)
            {
                break;
            }

            if (delay > 0)
            {
                await Task.Delay(delay, HttpContext.RequestAborted);
            }

            string text = $"[{i + 1}/{chunks}] {Lorem(words)}";
            string? finishReason = i == chunks - 1 ? FinishReasonFor(ending) : null;
            UsageMetadata? usage = finishReason is null ? null : new(10, 200, chunks * words, 210 + (chunks * words));
            GeminiResponse payloadChunk = new([new Candidate(new Content([new Part(text)]), finishReason)], usage);

            await writer.WriteAsync($"data: {JsonSerializer.Serialize(payloadChunk, s_json)}\n\n");
            await writer.FlushAsync(HttpContext.RequestAborted);
        }

        if (ending == ErrorEnding)
        {
            await writer.WriteAsync(SimpleEnvelope(503, "UNAVAILABLE", "The model is overloaded. Please try again later."));
            await writer.FlushAsync(HttpContext.RequestAborted);
        }
    }

    private static string ExtractPrompt(GeminiRequest? request) =>
        request?.contents?.LastOrDefault()?.parts?.FirstOrDefault()?.text ?? string.Empty;

    private static string? ScenarioOf(string prompt)
    {
        string trimmed = prompt.Trim().ToLowerInvariant();
        return trimmed.StartsWith(SimulatePrefix, StringComparison.Ordinal)
            ? trimmed[SimulatePrefix.Length..].Trim()
            : null;
    }

    private static string? EndingOf(string prompt) => ScenarioOf(prompt) switch
    {
        (CutEnding or LimitEnding or ErrorEnding) and var ending => ending,
        _ => null
    };

    private static string? FinishReasonFor(string? ending) => ending switch
    {
        null => "STOP",
        LimitEnding => "MAX_TOKENS",
        _ => null
    };

    private bool TryBuildSimulation(string prompt, out int? statusCode, out string? payload)
    {
        statusCode = null;
        payload = null;

        if (ScenarioOf(prompt) is not { } scenario)
        {
            return false;
        }

        logger.LogInformation("Simulating scenario: {Scenario}", scenario);

        switch (scenario)
        {
            case "429":
                statusCode = 429;
                payload = RateLimitEnvelope(quotaZero: false);
                return true;
            case "daily":
                statusCode = 429;
                payload = RateLimitEnvelope(quotaZero: false, retryDelay: "63863s");
                return true;
            case "quota":
                statusCode = 429;
                payload = RateLimitEnvelope(quotaZero: true);
                return true;
            case "503":
                statusCode = 503;
                payload = SimpleEnvelope(503, "UNAVAILABLE", "The model is overloaded. Please try again later.");
                return true;
            case "500":
                statusCode = 500;
                payload = SimpleEnvelope(500, "INTERNAL", "An internal error occurred.");
                return true;
            case "400":
                statusCode = 400;
                payload = SimpleEnvelope(400, "INVALID_ARGUMENT", "Request contains an invalid argument.");
                return true;
            case "404":
                statusCode = 404;
                payload = SimpleEnvelope(404, "NOT_FOUND", "Model not found.");
                return true;
            case "block":
                statusCode = 200;
                payload = BlockedEnvelope();
                return true;
            default:
                return false;
        }
    }

    private static string RateLimitEnvelope(bool quotaZero, string retryDelay = "42s")
    {
        string message = quotaZero
            ? "You exceeded your current quota. limit: 0. Please check your plan and billing details."
            : $"Resource has been exhausted (e.g. check quota). Please retry in {retryDelay}.";

        var envelope = new
        {
            error = new
            {
                code = 429,
                message,
                status = "RESOURCE_EXHAUSTED",
                details = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["@type"] = "type.googleapis.com/google.rpc.RetryInfo",
                        ["retryDelay"] = retryDelay
                    }
                }
            }
        };

        return JsonSerializer.Serialize(envelope, s_json);
    }

    private static string SimpleEnvelope(int code, string status, string message) =>
        JsonSerializer.Serialize(new { error = new { code, message, status } }, s_json);

    private static string BlockedEnvelope()
    {
        var payload = new
        {
            promptFeedback = new
            {
                blockReason = "SAFETY",
                safetyRatings = new object[]
                {
                    new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", probability = "HIGH", blocked = true }
                }
            }
        };

        return JsonSerializer.Serialize(payload, s_json);
    }

    private static (int Chunks, int Delay, int Words) ParseStressParameters(string input)
    {
        if (!string.IsNullOrWhiteSpace(input))
        {
            string[] parts = input.Trim().Split(',');

            if (parts.Length == 3
                && int.TryParse(parts[0], out int chunks)
                && int.TryParse(parts[1], out int delay)
                && int.TryParse(parts[2], out int words))
            {
                return (Math.Clamp(chunks, 1, 5_000), Math.Clamp(delay, 10, 10_000), Math.Clamp(words, 1, 1_000));
            }
        }

        return (Random.Shared.Next(50, 601), Random.Shared.Next(10, 501), Random.Shared.Next(10, 101));
    }

    private static string Lorem(int wordCount) =>
        string.Join(" ", Enumerable.Range(0, Math.Max(1, wordCount)).Select(_ => s_words[Random.Shared.Next(s_words.Length)]));
}
