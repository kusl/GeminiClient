using System.Net;
using GeminiClient;
using GeminiClient.Models;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiErrorParserTests
{
    [Theory]
    [InlineData(400, GeminiErrorKind.BadRequest)]
    [InlineData(401, GeminiErrorKind.Unauthorized)]
    [InlineData(403, GeminiErrorKind.Unauthorized)]
    [InlineData(404, GeminiErrorKind.NotFound)]
    [InlineData(408, GeminiErrorKind.Timeout)]
    [InlineData(429, GeminiErrorKind.RateLimited)]
    [InlineData(500, GeminiErrorKind.ServerError)]
    [InlineData(502, GeminiErrorKind.ServerError)]
    [InlineData(503, GeminiErrorKind.ServiceUnavailable)]
    [InlineData(418, GeminiErrorKind.Unknown)]
    public void MapKind_MapsStatusCodes(int statusCode, GeminiErrorKind expected) =>
        Assert.Equal(expected, GeminiErrorParser.MapKind(statusCode));

    [Fact]
    public void FromHttpResponse_ParsesRetryDelayAndMarksTransient()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(
            HttpStatusCode.TooManyRequests,
            Responses.RateLimited);

        Assert.Equal(GeminiErrorKind.RateLimited, error.Kind);
        Assert.Equal("RESOURCE_EXHAUSTED", error.ApiStatus);
        Assert.Equal(TimeSpan.FromSeconds(42), error.RetryAfter!.Value);
        Assert.True(error.IsTransient);
        Assert.False(error.IsQuotaZero);
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
    }

    [Fact]
    public void FromHttpResponse_DetectsZeroQuotaAndTurnsOffRetry()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(
            HttpStatusCode.TooManyRequests,
            Responses.QuotaZero);

        Assert.True(error.IsQuotaZero);
        Assert.False(error.IsTransient);
        Assert.Contains("isn't available on your current API plan", error.Message);
    }

    [Theory]
    [InlineData(503)]
    [InlineData(500)]
    public void FromHttpResponse_TreatsServerFailuresAsTransient(int statusCode)
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse((HttpStatusCode)statusCode, Responses.Overloaded);
        Assert.True(error.IsTransient);
    }

    [Fact]
    public void FromHttpResponse_IncludesServerMessageForBadRequest()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(HttpStatusCode.BadRequest, Responses.BadRequest);

        Assert.Equal(GeminiErrorKind.BadRequest, error.Kind);
        Assert.Contains("invalid argument", error.Message);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public void FromHttpResponse_HandlesEmptyBody()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(HttpStatusCode.InternalServerError, null);

        Assert.Equal(GeminiErrorKind.ServerError, error.Kind);
        Assert.Null(error.ApiStatus);
        Assert.Null(error.RetryAfter);
    }

    [Fact]
    public void FromHttpResponse_HandlesNonJsonBody()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(HttpStatusCode.BadGateway, "<html>502</html>");

        Assert.Equal(GeminiErrorKind.ServerError, error.Kind);
        Assert.Contains("502", error.Message);
    }

    [Fact]
    public void FromHttpResponse_PreservesInnerException()
    {
        InvalidOperationException inner = new("boom");
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(HttpStatusCode.BadRequest, null, inner);

        Assert.Same(inner, error.InnerException);
    }

    [Theory]
    [InlineData("42s", "about 42s.")]
    [InlineData("63863s", "about 17h 44m.")]
    public void FromHttpResponse_DescribesTheWaitInReadableUnits(string delay, string expected)
    {
        string body = Responses.RateLimited.Replace("\"42s\"", $"\"{delay}\"", StringComparison.Ordinal);

        Assert.Contains(expected, GeminiErrorParser.FromHttpResponse(HttpStatusCode.TooManyRequests, body).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(503, GeminiErrorKind.ServiceUnavailable)]
    [InlineData(429, GeminiErrorKind.RateLimited)]
    [InlineData(0, GeminiErrorKind.ServerError)]
    public void FromAnswer_MapsTheCodeInTheBody(int code, GeminiErrorKind expected)
    {
        GeminiApiException error = GeminiErrorParser.FromAnswer(new GeminiErrorBody { Code = code }, "half");

        Assert.Equal(expected, error.Kind);
        Assert.Equal("half", error.PartialText);
    }

    [Fact]
    public void FromHttpResponse_ExplainsNotFound()
    {
        GeminiApiException error = GeminiErrorParser.FromHttpResponse(HttpStatusCode.NotFound, Responses.NotFound);

        Assert.Equal(GeminiErrorKind.NotFound, error.Kind);
        Assert.Contains("not found", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Model not found.", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("42s", 42)]
    [InlineData("42.405s", 42.405)]
    [InlineData("0s", 0)]
    [InlineData("7", 7)]
    public void ParseDuration_ReadsProtobufDurations(string input, double expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), GeminiErrorParser.ParseDuration(input)!.Value);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("-5s")]
    public void ParseDuration_RejectsInvalidInput(string? input) =>
        Assert.Null(GeminiErrorParser.ParseDuration(input));

    [Fact]
    public void ParseDuration_IsCultureInvariant()
    {
        Assert.Equal(TimeSpan.FromSeconds(1.5), GeminiErrorParser.ParseDuration("1.5s")!.Value);
    }

    [Fact]
    public void TryParseErrorBody_ReturnsNullForGarbage()
    {
        Assert.Null(GeminiErrorParser.TryParseErrorBody("not json"));
        Assert.Null(GeminiErrorParser.TryParseErrorBody(""));
        Assert.Null(GeminiErrorParser.TryParseErrorBody(null));
    }

    [Fact]
    public void TryParseErrorBody_ReadsFullEnvelope()
    {
        GeminiErrorBody body = GeminiErrorParser.TryParseErrorBody(Responses.RateLimited)!;

        Assert.Equal(429, body.Code);
        Assert.Equal("RESOURCE_EXHAUSTED", body.Status);
        Assert.NotNull(body.Details);
        Assert.Equal("type.googleapis.com/google.rpc.RetryInfo", body.Details![0].Type);
    }

    [Fact]
    public void ExtractRetryDelay_ReturnsNullWithoutDetails() =>
        Assert.Null(GeminiErrorParser.ExtractRetryDelay(new GeminiErrorBody { Message = "no details" }));

    [Fact]
    public void ExtractRetryDelay_SkipsDetailsWithoutDelay()
    {
        GeminiErrorBody body = new()
        {
            Details =
            [
                new GeminiErrorDetail { Type = "type.googleapis.com/google.rpc.Help" },
                new GeminiErrorDetail { Type = "type.googleapis.com/google.rpc.RetryInfo", RetryDelay = "12s" }
            ]
        };

        Assert.Equal(TimeSpan.FromSeconds(12), GeminiErrorParser.ExtractRetryDelay(body)!.Value);
    }

    [Theory]
    [InlineData("quota exceeded. limit: 0. upgrade", true)]
    [InlineData("QUOTA EXCEEDED. LIMIT: 0", true)]
    [InlineData("limit: 10", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsQuotaZero_DetectsFreeTierExhaustion(string? message, bool expected) =>
        Assert.Equal(expected, GeminiErrorParser.IsQuotaZero(message));
}
