using System.Globalization;
using System.Net;
using System.Text.Json;
using GeminiClient.Models;

namespace GeminiClient;

public static class GeminiErrorParser
{
    public const string QuotaZeroMarker = "limit: 0";

    public static GeminiApiException FromHttpResponse(HttpStatusCode statusCode, string? body, Exception? inner = null) =>
        Create(statusCode, TryParseErrorBody(body), inner, partialText: null);

    public static GeminiApiException FromAnswer(GeminiErrorBody error, string? partialText)
    {
        ArgumentNullException.ThrowIfNull(error);

        HttpStatusCode statusCode = error.Code is >= 400 and < 600
            ? (HttpStatusCode)error.Code
            : HttpStatusCode.InternalServerError;

        return Create(statusCode, error, inner: null, partialText);
    }

    private static GeminiApiException Create(
        HttpStatusCode statusCode,
        GeminiErrorBody? error,
        Exception? inner,
        string? partialText)
    {
        string apiStatus = error?.Status?.Trim() ?? string.Empty;
        string serverMessage = error?.Message?.Trim() ?? string.Empty;
        TimeSpan? retryAfter = ExtractRetryDelay(error);
        bool quotaZero = IsQuotaZero(serverMessage);
        int code = (int)statusCode;

        GeminiErrorKind kind = MapKind(code);

        bool transient =
            kind is GeminiErrorKind.RateLimited or GeminiErrorKind.ServiceUnavailable or GeminiErrorKind.ServerError
            && !quotaZero;

        string message = BuildUserMessage(kind, code, apiStatus, serverMessage, retryAfter, quotaZero);

        return new GeminiApiException(
            message,
            kind,
            statusCode,
            string.IsNullOrEmpty(apiStatus) ? null : apiStatus,
            retryAfter,
            transient,
            quotaZero,
            inner)
        {
            PartialText = partialText
        };
    }

    public static GeminiErrorKind MapKind(int statusCode) => statusCode switch
    {
        400 => GeminiErrorKind.BadRequest,
        401 or 403 => GeminiErrorKind.Unauthorized,
        404 => GeminiErrorKind.NotFound,
        408 => GeminiErrorKind.Timeout,
        429 => GeminiErrorKind.RateLimited,
        503 => GeminiErrorKind.ServiceUnavailable,
        >= 500 => GeminiErrorKind.ServerError,
        _ => GeminiErrorKind.Unknown
    };

    public static GeminiErrorBody? TryParseErrorBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            GeminiErrorResponse? envelope = JsonSerializer.Deserialize(body, GeminiJsonContext.Default.GeminiErrorResponse);
            return envelope?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static TimeSpan? ExtractRetryDelay(GeminiErrorBody? error)
    {
        if (error?.Details is null)
        {
            return null;
        }

        foreach (GeminiErrorDetail detail in error.Details)
        {
            TimeSpan? parsed = ParseDuration(detail.RetryDelay);
            if (parsed is not null)
            {
                return parsed;
            }
        }

        return null;
    }

    public static TimeSpan? ParseDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.EndsWith('s'))
        {
            trimmed = trimmed[..^1];
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds >= 0
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    public static bool IsQuotaZero(string? serverMessage) =>
        !string.IsNullOrEmpty(serverMessage)
        && serverMessage.Contains(QuotaZeroMarker, StringComparison.OrdinalIgnoreCase);

    private static string DescribeWait(TimeSpan delay) =>
        delay < TimeSpan.FromMinutes(1)
            ? $"{Math.Ceiling(delay.TotalSeconds):0}s"
            : Formatting.Duration(delay);

    private static string BuildUserMessage(
        GeminiErrorKind kind,
        int code,
        string apiStatus,
        string serverMessage,
        TimeSpan? retryAfter,
        bool quotaZero)
    {
        string retryHint = retryAfter is { } delay
            ? $" You can retry in about {DescribeWait(delay)}."
            : string.Empty;

        return kind switch
        {
            GeminiErrorKind.RateLimited when quotaZero =>
                "This model isn't available on your current API plan (free-tier limit is 0). "
                + "Pick a different model with the 'model' command, or enable billing for this model.",
            GeminiErrorKind.RateLimited =>
                $"Rate limit reached for this model.{retryHint} You can also switch models with 'model'.",
            GeminiErrorKind.ServiceUnavailable =>
                $"The model is temporarily overloaded (HTTP 503).{retryHint} Try again shortly, or switch models with 'model'.",
            GeminiErrorKind.ServerError =>
                $"The Gemini service reported a server error (HTTP {code}).{retryHint} This is usually temporary.",
            GeminiErrorKind.Unauthorized =>
                $"Authentication failed (HTTP {code}). Check that your API key is valid and has access to this model.",
            GeminiErrorKind.NotFound =>
                $"The requested model or endpoint was not found (HTTP {code})."
                + (string.IsNullOrEmpty(serverMessage) ? string.Empty : $" {Formatting.Truncate(serverMessage, 300)}")
                + " Use the 'model' command to pick an available model.",
            GeminiErrorKind.Timeout =>
                $"The Gemini service reported a request timeout (HTTP {code}).{retryHint}",
            GeminiErrorKind.BadRequest =>
                "The request was rejected (HTTP 400)"
                + (string.IsNullOrEmpty(serverMessage) ? "." : $": {Formatting.Truncate(serverMessage, 300)}"),
            _ => string.IsNullOrEmpty(serverMessage)
                ? $"The Gemini API returned an error (HTTP {code}{(string.IsNullOrEmpty(apiStatus) ? string.Empty : $", {apiStatus}")})."
                : $"The Gemini API returned an error (HTTP {code}): {Formatting.Truncate(serverMessage, 300)}"
        };
    }
}
