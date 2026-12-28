using System.Text;
using GeminiClient.Models;

namespace GeminiClient;

public sealed class GeminiAnswer
{
    public const string StopReason = "STOP";
    public const string OutputLimitReason = "MAX_TOKENS";
    public const string UnspecifiedReason = "FINISH_REASON_UNSPECIFIED";

    private readonly StringBuilder _text = new();
    private bool _doneMarkerSeen;

    public string? Text => _text.Length == 0 ? null : _text.ToString();

    public int Length => _text.Length;

    public string? FinishReason { get; private set; }

    public UsageMetadata? Usage { get; private set; }

    public int UnreadableParts { get; private set; }

    public string Add(GeminiResponse? response)
    {
        if (response?.Error is { } error)
        {
            throw GeminiErrorParser.FromAnswer(error, Text);
        }

        Usage = response?.UsageMetadata ?? Usage;

        Candidate? candidate = response?.Candidates?.FirstOrDefault();
        if (candidate is null)
        {
            ThrowIfPromptBlocked(response?.PromptFeedback?.BlockReason);
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(candidate.FinishReason) && !Is(candidate.FinishReason, UnspecifiedReason))
        {
            FinishReason = candidate.FinishReason;
        }

        string text = string.Concat((candidate.Content?.Parts ?? []).Where(part => part.Thought != true).Select(part => part.Text));
        _text.Append(text);
        return text;
    }

    public void MarkDone() => _doneMarkerSeen = true;

    public void MarkUnreadable() => UnreadableParts++;

    public void EnsureComplete()
    {
        if (FindProblem() is { } problem)
        {
            throw new GeminiApiException(problem.Message, problem.Kind) { PartialText = Text };
        }
    }

    private (string Message, GeminiErrorKind Kind)? FindProblem()
    {
        bool hasText = _text.Length > 0;

        if (Is(FinishReason, OutputLimitReason))
        {
            return (
                hasText
                    ? "The answer was cut off at the model's output limit, which includes its thinking."
                    : "The model spent its whole output limit on thinking and wrote no answer.",
                GeminiErrorKind.Incomplete);
        }

        if (FinishReason is not null && !Is(FinishReason, StopReason))
        {
            return hasText
                ? ($"The answer was cut off (finish reason: {FinishReason}).", GeminiErrorKind.Incomplete)
                : ($"The response was withheld (finish reason: {FinishReason}).", GeminiErrorKind.ContentBlocked);
        }

        if (UnreadableParts > 0)
        {
            return hasText
                ? ("Part of the answer could not be read and is missing.", GeminiErrorKind.Incomplete)
                : ("The API returned a response that could not be parsed.", GeminiErrorKind.InvalidResponse);
        }

        return hasText && FinishReason is null && !_doneMarkerSeen
            ? ("The answer ended before the model finished it.", GeminiErrorKind.Incomplete)
            : null;
    }

    private static void ThrowIfPromptBlocked(string? reason)
    {
        if (!string.IsNullOrEmpty(reason))
        {
            throw new GeminiApiException(
                $"The prompt was blocked by the API (reason: {reason}). Try rephrasing your request.",
                GeminiErrorKind.ContentBlocked);
        }
    }

    private static bool Is(string? reason, string expected) =>
        string.Equals(reason, expected, StringComparison.OrdinalIgnoreCase);
}
