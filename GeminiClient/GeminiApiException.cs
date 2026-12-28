using System.Net;

namespace GeminiClient;

public enum GeminiErrorKind
{
    Unknown = 0,
    Network,
    Timeout,
    Cancelled,
    BadRequest,
    Unauthorized,
    NotFound,
    RateLimited,
    ServiceUnavailable,
    ServerError,
    InvalidResponse,
    ContentBlocked,
    Incomplete
}

public class GeminiApiException : Exception
{
    public GeminiErrorKind Kind { get; }

    public HttpStatusCode? StatusCode { get; }

    public string? ApiStatus { get; }

    public TimeSpan? RetryAfter { get; }

    public bool IsTransient { get; }

    public bool IsQuotaZero { get; }

    public string? PartialText { get; init; }

    public GeminiApiException(string message)
        : base(message) => Kind = GeminiErrorKind.Unknown;

    public GeminiApiException(string message, Exception innerException)
        : base(message, innerException) => Kind = GeminiErrorKind.Unknown;

    public GeminiApiException(
        string message,
        GeminiErrorKind kind,
        HttpStatusCode? statusCode = null,
        string? apiStatus = null,
        TimeSpan? retryAfter = null,
        bool isTransient = false,
        bool isQuotaZero = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        StatusCode = statusCode;
        ApiStatus = apiStatus;
        RetryAfter = retryAfter;
        IsTransient = isTransient;
        IsQuotaZero = isQuotaZero;
    }
}
