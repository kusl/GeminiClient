using GeminiClient;
using GeminiClient.Models;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiAnswerTests
{
    private static GeminiResponse Chunk(string? text, string? finishReason = null) => new()
    {
        Candidates =
        [
            new Candidate
            {
                Content = new Content { Parts = text is null ? [] : [new Part { Text = text }] },
                FinishReason = finishReason
            }
        ]
    };

    private static GeminiAnswer Answer(params GeminiResponse[] chunks)
    {
        GeminiAnswer answer = new();
        foreach (GeminiResponse chunk in chunks)
        {
            answer.Add(chunk);
        }

        return answer;
    }

    [Fact]
    public void Add_CollectsTextFinishReasonAndUsage()
    {
        GeminiResponse last = Chunk("world", "STOP");
        last.UsageMetadata = new UsageMetadata { ThoughtsTokenCount = 7 };

        GeminiAnswer answer = Answer(Chunk("Hello "), last);

        Assert.Equal("Hello world", answer.Text);
        Assert.Equal(11, answer.Length);
        Assert.Equal("STOP", answer.FinishReason);
        Assert.Equal(7, answer.Usage!.ThoughtsTokenCount);
        answer.EnsureComplete();
    }

    [Fact]
    public void Add_JoinsPartsAndLeavesThoughtsOut()
    {
        GeminiResponse chunk = Chunk("one, ");
        chunk.Candidates[0].Content!.Parts.Insert(0, new Part { Text = "hmm", Thought = true });
        chunk.Candidates[0].Content!.Parts.Add(new Part { Text = "two" });

        Assert.Equal("one, two", new GeminiAnswer().Add(chunk));
    }

    [Theory]
    [InlineData("text", null, GeminiErrorKind.Incomplete)]
    [InlineData("text", "FINISH_REASON_UNSPECIFIED", GeminiErrorKind.Incomplete)]
    [InlineData("text", "MAX_TOKENS", GeminiErrorKind.Incomplete)]
    [InlineData("text", "SAFETY", GeminiErrorKind.Incomplete)]
    [InlineData(null, "MAX_TOKENS", GeminiErrorKind.Incomplete)]
    [InlineData(null, "SAFETY", GeminiErrorKind.ContentBlocked)]
    public void EnsureComplete_ReportsUnfinishedAnswersAndKeepsTheirText(string? text, string? finishReason, GeminiErrorKind expected)
    {
        GeminiApiException error = Assert.Throws<GeminiApiException>(Answer(Chunk(text, finishReason)).EnsureComplete);

        Assert.Equal(expected, error.Kind);
        Assert.Equal(text, error.PartialText);
    }

    [Theory]
    [InlineData("text", "STOP")]
    [InlineData("text", "stop")]
    [InlineData(null, "STOP")]
    [InlineData(null, null)]
    public void EnsureComplete_AcceptsFinishedAndEmptyAnswers(string? text, string? finishReason)
    {
        GeminiAnswer answer = Answer(Chunk(text, finishReason));

        answer.EnsureComplete();

        Assert.Equal(text, answer.Text);
    }

    [Fact]
    public void EnsureComplete_AcceptsADoneMarkerInsteadOfAFinishReason()
    {
        GeminiAnswer answer = Answer(Chunk("text"));
        answer.MarkDone();

        answer.EnsureComplete();
    }

    [Theory]
    [InlineData("text", GeminiErrorKind.Incomplete)]
    [InlineData(null, GeminiErrorKind.InvalidResponse)]
    public void EnsureComplete_ReportsUnreadableParts(string? text, GeminiErrorKind expected)
    {
        GeminiAnswer answer = Answer(Chunk(text, "STOP"));
        answer.MarkUnreadable();

        Assert.Equal(expected, Assert.Throws<GeminiApiException>(answer.EnsureComplete).Kind);
    }

    [Fact]
    public void Add_ReportsAnErrorSentInsteadOfAChunk()
    {
        GeminiAnswer answer = Answer(Chunk("half"));

        GeminiApiException error = Assert.Throws<GeminiApiException>(() =>
            answer.Add(new GeminiResponse { Error = new GeminiErrorBody { Code = 503, Status = "UNAVAILABLE" } }));

        Assert.Equal(GeminiErrorKind.ServiceUnavailable, error.Kind);
        Assert.Equal("half", error.PartialText);
    }

    [Fact]
    public void Add_ReportsABlockedPrompt()
    {
        GeminiApiException error = Assert.Throws<GeminiApiException>(() =>
            new GeminiAnswer().Add(new GeminiResponse { PromptFeedback = new PromptFeedback { BlockReason = "SAFETY" } }));

        Assert.Equal(GeminiErrorKind.ContentBlocked, error.Kind);
        Assert.Contains("SAFETY", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_IgnoresNothing() =>
        Assert.Empty(new GeminiAnswer().Add(null));
}
