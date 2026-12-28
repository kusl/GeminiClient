using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using GeminiClient.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiClient;

public sealed class GeminiApiClient : IGeminiApiClient
{
    public const string GenerateContentMethod = "generateContent";
    public const string StreamGenerateContentMethod = "streamGenerateContent";

    private const string TimeoutMessage = "The request timed out before the server responded.";
    private const string NetworkMessage = "Could not reach the Gemini API. Check your internet connection.";
    private const string ConnectionLostMessage = "The connection was lost while the answer was arriving.";
    private const int MaxUnframedLength = 100_000;
    private const int MaxLoggedLength = 2_000;

    private readonly HttpClient _httpClient;
    private readonly GeminiApiOptions _options;
    private readonly ILogger<GeminiApiClient> _logger;
    private readonly IEnvironmentContextService _contextService;

    public GeminiApiClient(
        HttpClient httpClient,
        IOptions<GeminiApiOptions> options,
        ILogger<GeminiApiClient> logger,
        IEnvironmentContextService contextService)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _contextService = contextService ?? throw new ArgumentNullException(nameof(contextService));

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new ArgumentException("ApiKey is missing in GeminiApiOptions.", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            throw new ArgumentException("BaseUrl is missing in GeminiApiOptions.", nameof(options));
        }
    }

    public Task<string?> GenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        return GenerateContentAsync(modelName, SingleTurn(prompt), cancellationToken);
    }

    public IAsyncEnumerable<string> StreamGenerateContentAsync(string modelName, string prompt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        return StreamGenerateContentAsync(modelName, SingleTurn(prompt), cancellationToken);
    }

    public async Task<string?> GenerateContentAsync(string modelName, List<Content> history, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentNullException.ThrowIfNull(history);

        Uri requestUri = BuildRequestUri(modelName, GenerateContentMethod, sse: false);
        string json = SerializeRequest(modelName, history);
        long started = Stopwatch.GetTimestamp();

        using CancellationTokenSource timeout = CreateLinkedTimeout(cancellationToken, out CancellationToken effective);

        _logger.LogInformation("Sending request to {Model} with {Count} history item(s)", modelName, history.Count);

        using HttpResponseMessage response = await SendWithRetryAsync(
            () => CreateJsonRequest(requestUri, json),
            HttpCompletionOption.ResponseContentRead,
            GenerateContentMethod,
            effective,
            cancellationToken);

        string body = await ReadBodyAsync(response, effective);

        GeminiResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(body, GeminiJsonContext.Default.GeminiResponse);
        }
        catch (JsonException ex)
        {
            throw new GeminiApiException(
                "The API returned a response that could not be parsed.",
                GeminiErrorKind.InvalidResponse,
                innerException: ex);
        }

        GeminiAnswer answer = new();
        try
        {
            answer.Add(parsed);
            answer.EnsureComplete();
            return answer.Text;
        }
        finally
        {
            LogAnswer(GenerateContentMethod, modelName, answer, started, chunks: 1);
        }
    }

    public async IAsyncEnumerable<string> StreamGenerateContentAsync(
        string modelName,
        List<Content> history,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentNullException.ThrowIfNull(history);

        Uri requestUri = BuildRequestUri(modelName, StreamGenerateContentMethod, sse: true);
        string json = SerializeRequest(modelName, history);
        long started = Stopwatch.GetTimestamp();

        _logger.LogInformation("Opening stream to {Model} with {Count} history item(s)", modelName, history.Count);

        using HttpResponseMessage response = await SendWithRetryAsync(
            () => CreateSseRequest(requestUri, json),
            HttpCompletionOption.ResponseHeadersRead,
            StreamGenerateContentMethod,
            cancellationToken,
            cancellationToken);

        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using StreamReader reader = new(stream, Encoding.UTF8);

        GeminiAnswer answer = new();
        StringBuilder unframed = new();
        int chunks = 0;

        try
        {
            while (await ReadStreamLineAsync(reader, answer, cancellationToken) is { } line)
            {
                if (!SseEventReader.TryGetData(line, out string payload))
                {
                    if (!SseEventReader.IsField(line) && unframed.Length < MaxUnframedLength)
                    {
                        unframed.AppendLine(line);
                    }

                    continue;
                }

                if (SseEventReader.IsDone(payload))
                {
                    answer.MarkDone();
                    break;
                }

                string text = AddChunk(answer, payload);
                if (text.Length == 0)
                {
                    continue;
                }

                if (++chunks == 1)
                {
                    _logger.LogInformation(
                        "First text from {Model} after {Elapsed}",
                        modelName, Formatting.Elapsed(Stopwatch.GetElapsedTime(started)));
                }

                yield return text;
            }

            if (unframed.Length > 0 && AddChunk(answer, unframed.ToString()) is { Length: > 0 } remainder)
            {
                chunks++;
                yield return remainder;
            }

            answer.EnsureComplete();
        }
        finally
        {
            LogAnswer(StreamGenerateContentMethod, modelName, answer, started, chunks);
        }
    }

    private Uri BuildRequestUri(string modelName, string method, bool sse)
    {
        string baseUrl = _options.BaseUrl!.TrimEnd('/');
        string identifier = GeminiModel.NormalizeIdentifier(modelName);
        string query = $"key={Uri.EscapeDataString(_options.ApiKey!)}";

        if (sse)
        {
            query += "&alt=sse";
        }

        return new Uri($"{baseUrl}/v1beta/models/{identifier}:{method}?{query}", UriKind.Absolute);
    }

    private static List<Content> SingleTurn(string prompt) =>
        [new Content { Role = "user", Parts = [new Part { Text = prompt }] }];

    private string SerializeRequest(string modelName, List<Content> history)
    {
        GeminiRequest body = new()
        {
            Contents = history,
            SystemInstruction = _contextService.GetSystemInstruction(modelName)
        };

        return JsonSerializer.Serialize(body, GeminiJsonContext.Default.GeminiRequest);
    }

    private static HttpRequestMessage CreateJsonRequest(Uri uri, string json) =>
        new(HttpMethod.Post, uri)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static HttpRequestMessage CreateSseRequest(Uri uri, string json)
    {
        HttpRequestMessage request = CreateJsonRequest(uri, json);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return request;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        string operation,
        CancellationToken effectiveToken,
        CancellationToken callerToken)
    {
        int maxAttempts = Math.Max(1, _options.MaxRetries + 1);
        GeminiApiException? lastError = null;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            callerToken.ThrowIfCancellationRequested();
            lastError = null;

            long started = Stopwatch.GetTimestamp();
            HttpResponseMessage? response = null;
            using (HttpRequestMessage request = requestFactory())
            {
                try
                {
                    response = await _httpClient.SendAsync(request, completionOption, effectiveToken);
                }
                catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    lastError = new GeminiApiException(TimeoutMessage, GeminiErrorKind.Timeout, innerException: ex);
                }
                catch (HttpRequestException ex)
                {
                    lastError = new GeminiApiException(NetworkMessage, GeminiErrorKind.Network, isTransient: true, innerException: ex);
                }
            }

            if (response is not null)
            {
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogDebug(
                        "{Operation} attempt {Attempt}/{Max} answered HTTP {Code} after {Elapsed}",
                        operation, attempt, maxAttempts, (int)response.StatusCode, Formatting.Elapsed(Stopwatch.GetElapsedTime(started)));
                    return response;
                }

                string errorBody = Redact(await ReadBodyAsync(response, effectiveToken));
                HttpStatusCode status = response.StatusCode;
                response.Dispose();

                lastError = GeminiErrorParser.FromHttpResponse(status, errorBody);
                _logger.LogDebug(
                    "{Operation} attempt {Attempt}/{Max} failed after {Elapsed}: HTTP {Code} ({Kind}): {Body}",
                    operation,
                    attempt,
                    maxAttempts,
                    Formatting.Elapsed(Stopwatch.GetElapsedTime(started)),
                    (int)status,
                    lastError.Kind,
                    Formatting.Truncate(errorBody, MaxLoggedLength));
            }
            else
            {
                _logger.LogDebug(
                    "{Operation} attempt {Attempt}/{Max} failed after {Elapsed}: {Kind}",
                    operation, attempt, maxAttempts, Formatting.Elapsed(Stopwatch.GetElapsedTime(started)), lastError!.Kind);
            }

            bool canRetry = attempt < maxAttempts && lastError!.IsTransient && !callerToken.IsCancellationRequested;
            if (!canRetry)
            {
                break;
            }

            if (!GeminiRetryPolicy.CanWaitFor(lastError.RetryAfter, _options.MaxRetryDelay))
            {
                _logger.LogInformation(
                    "Not retrying {Operation}: the server asked for {Requested}, longer than the {Maximum} limit",
                    operation, Formatting.Elapsed(lastError.RetryAfter!.Value), Formatting.Elapsed(_options.MaxRetryDelay));
                break;
            }

            TimeSpan delay = GeminiRetryPolicy.ComputeDelay(
                attempt,
                lastError.RetryAfter,
                _options.RetryBaseDelay,
                _options.MaxRetryDelay,
                Random.Shared.NextDouble());

            if (delay <= TimeSpan.Zero)
            {
                continue;
            }

            _logger.LogInformation("Retrying {Operation} in {Delay}", operation, Formatting.Elapsed(delay));

            try
            {
                await Task.Delay(delay, effectiveToken);
            }
            catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new GeminiApiException(
                    "The request timed out while waiting to retry after a transient error. "
                        + "You can try again or increase TimeoutSeconds.",
                    GeminiErrorKind.Timeout,
                    innerException: lastError);
            }
        }

        throw lastError!;
    }

    private CancellationTokenSource CreateLinkedTimeout(CancellationToken caller, out CancellationToken effective)
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(caller);

        if (_options.TimeoutSeconds > 0)
        {
            source.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        }

        effective = source.Token;
        return source;
    }

    private async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "The response body could not be read");
            return string.Empty;
        }
    }

    private async Task<string?> ReadStreamLineAsync(
        StreamReader reader,
        GeminiAnswer answer,
        CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadLineAsync(cancellationToken);
        }
        catch (IOException ex) when (answer.FinishReason is not null)
        {
            _logger.LogDebug(ex, "The connection was lost after the answer had finished");
            return null;
        }
        catch (IOException ex)
        {
            throw new GeminiApiException(ConnectionLostMessage, GeminiErrorKind.Network, isTransient: true, innerException: ex)
            {
                PartialText = answer.Text
            };
        }
    }

    private string AddChunk(GeminiAnswer answer, string json)
    {
        GeminiResponse? chunk;
        try
        {
            chunk = JsonSerializer.Deserialize(json, GeminiJsonContext.Default.GeminiResponse);
        }
        catch (JsonException ex)
        {
            answer.MarkUnreadable();
            _logger.LogWarning(ex, "Skipped unreadable stream data: {Data}", Formatting.Truncate(json, MaxLoggedLength));
            return string.Empty;
        }

        return answer.Add(chunk);
    }

    private string Redact(string text) => text.Replace(_options.ApiKey!, "(API key)", StringComparison.Ordinal);

    private void LogAnswer(string operation, string modelName, GeminiAnswer answer, long started, int chunks)
    {
        _logger.LogInformation(
            "{Operation} from {Model} ended after {Elapsed}: finish reason {FinishReason}, {Chunks} chunk(s), {Characters} character(s), {Unreadable} unreadable part(s)",
            operation,
            modelName,
            Formatting.Elapsed(Stopwatch.GetElapsedTime(started)),
            answer.FinishReason ?? "(none)",
            chunks,
            answer.Length,
            answer.UnreadableParts);

        if (answer.Usage is { } usage)
        {
            _logger.LogInformation(
                "Token usage: prompt {Prompt}, thinking {Thoughts}, answer {Candidates}, total {Total}",
                usage.PromptTokenCount, usage.ThoughtsTokenCount, usage.CandidatesTokenCount, usage.TotalTokenCount);
        }
    }
}
