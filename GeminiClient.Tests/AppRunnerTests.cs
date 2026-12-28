using GeminiClient;
using GeminiClientConsole;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeminiClient.Tests;

[Collection(QuietConsole.Collection)]
public sealed class AppRunnerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ConversationLogger _conversationLogger;
    private readonly StubGeminiApiClient _client = new();
    private readonly QuietConsole _quiet = new();

    public AppRunnerTests() => _conversationLogger = new ConversationLogger(_temp.Path);

    public void Dispose()
    {
        _quiet.Dispose();
        _conversationLogger.Dispose();
        _temp.Dispose();
    }

    private AppRunner Create(ScriptedConsoleInput input)
    {
        PromptReader reader = new(input, TimeSpan.Zero);
        ConsoleModelSelector selector = new(
            new StubModelService(),
            Options.Create(new GeminiApiOptions { DefaultModel = "gemini-2.5-flash" }),
            NullLogger<ConsoleModelSelector>.Instance,
            reader);

        return new AppRunner(
            _client,
            new FixedEnvironmentContext(),
            NullLogger<AppRunner>.Instance,
            selector,
            _conversationLogger,
            reader);
    }

    private async Task<IReadOnlyList<string>> RunAsync(params string[] bursts)
    {
        using AppRunner runner = Create(ScriptedConsoleInput.Script(bursts));
        await RunAsync(runner);
        return _client.Prompts;
    }

    private string ReadLog()
    {
        using FileStream stream = new(_conversationLogger.GetLogFilePath(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static Task RunAsync(AppRunner runner) =>
        runner.RunAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    [Fact]
    public async Task SingleLines_AreSentAtOnce() =>
        Assert.Equal(["one", "two"], await RunAsync("one\n", "two\n", "exit\n", "never\n"));

    [Fact]
    public async Task PastedLines_AreSentAsOnePromptAfterEnter() =>
        Assert.Equal(["real 6s\nuser 11s\nsys 0s"], await RunAsync("real 6s\nuser 11s\nsys 0s\n", "\n"));

    [Fact]
    public async Task HeldBlock_GrowsUntilItIsSent() =>
        Assert.Equal(["one\ntwo\nwhat is this?"], await RunAsync("one\ntwo\n", "what is this?\n", "\n"));

    [Fact]
    public async Task HeldBlock_CanBeDiscarded() =>
        Assert.Equal(["after"], await RunAsync("one\ntwo\n", "cancel\n", "after\n"));

    [Theory]
    [InlineData("exit\n")]
    [InlineData("quit\n")]
    public async Task HeldBlock_CanBeLeftWithoutSending(string reply) =>
        Assert.Empty(await RunAsync("one\ntwo\n", reply, "never\n"));

    [Fact]
    public async Task HeldBlock_IsNotSentAtEndOfInput() =>
        Assert.Empty(await RunAsync("one\ntwo\n"));

    [Fact]
    public async Task CommandsInsideABlock_AreText() =>
        Assert.Equal(["context enable\nhardware\nexit"], await RunAsync("context enable\nhardware\nexit\n", "\n"));

    [Fact]
    public async Task Interrupt_CancelsTheRequestAndDiscardsWhatWasPastedMeanwhile()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script("slow\n", "after\n");
        using AppRunner runner = Create(input);
        _client.BeforeAnswer = async (prompt, cancellationToken) =>
        {
            if (prompt == "slow")
            {
                input.Press("one\ntwo\nthree\n");
                runner.Interrupt();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
        };

        await RunAsync(runner);

        Assert.Equal(["slow", "after"], _client.Prompts);
    }

    [Fact]
    public async Task Interrupt_EndsTheSessionWhenPressedAgain()
    {
        using AppRunner runner = Create(ScriptedConsoleInput.Script("slow\n", "never\n"));
        List<bool> keptAlive = [];
        _client.BeforeAnswer = (_, cancellationToken) =>
        {
            keptAlive.AddRange([runner.Interrupt(), runner.Interrupt(), runner.Interrupt()]);
            return Task.Delay(Timeout.Infinite, cancellationToken);
        };

        await RunAsync(runner);

        Assert.Equal(["slow"], _client.Prompts);
        Assert.Equal([true, true, false], keptAlive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteAnswer_StaysInTheConversationAndTheLog(bool streaming)
    {
        _client.FailureAfterAnswer = new GeminiApiException("cut off", GeminiErrorKind.Incomplete) { PartialText = "answer" };

        await RunAsync([.. streaming ? Array.Empty<string>() : ["stream\n"], "first\n", "continue\n"]);

        Assert.Equal([1, 3], _client.HistoryLengths);
        string log = ReadLog();
        Assert.Contains("Kind: Incomplete", log, StringComparison.Ordinal);
        Assert.Contains("Partial Response (6 characters):", log, StringComparison.Ordinal);
        Assert.Contains("- Incomplete: 2", log, StringComparison.Ordinal);
        Assert.DoesNotContain("] RESPONSE", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailureWithoutText_LeavesNothingInTheConversation()
    {
        _client.BeforeAnswer = (_, _) => throw new GeminiApiException("busy", GeminiErrorKind.ServiceUnavailable);

        await RunAsync("first\n", "second\n");

        Assert.Equal([1, 1], _client.HistoryLengths);
    }

    [Fact]
    public async Task InputDuringARequest_IsKeptWhenItSucceeds()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script("first\n");
        using AppRunner runner = Create(input);
        _client.BeforeAnswer = (prompt, _) =>
        {
            if (prompt == "first")
            {
                input.Press("second\n");
            }

            return Task.CompletedTask;
        };

        await RunAsync(runner);

        Assert.Equal(["first", "second"], _client.Prompts);
    }
}
