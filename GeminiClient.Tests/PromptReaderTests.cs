using GeminiClientConsole;
using Xunit;

namespace GeminiClient.Tests;

public sealed class PromptReaderTests
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(10);

    private static PromptReader Create(ScriptedConsoleInput input) => new(input, TimeSpan.Zero);

    private static async Task<string?> ReadAsync(PromptReader reader) =>
        (await reader.ReadAsync(TestContext.Current.CancellationToken).WaitAsync(s_limit, TestContext.Current.CancellationToken))?.Text;

    private static async Task BufferAsync(PromptReader reader, ScriptedConsoleInput input, string keys)
    {
        TaskCompletionSource work = new(TaskCreationOptions.RunContinuationsAsynchronously);
        input.Press(keys);

        Task buffering = reader.BufferWhileAsync(work.Task);
        Assert.True(SpinWait.SpinUntil(() => !input.HasWaitingInput, s_limit));
        Assert.False(buffering.IsCompleted);

        work.SetResult();
        await buffering.WaitAsync(s_limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Constructor_RejectsNull() =>
        Assert.Throws<ArgumentNullException>(() => new PromptReader(null!));

    [Fact]
    public async Task ReadAsync_JoinsLinesThatArriveTogether()
    {
        PromptReader reader = Create(ScriptedConsoleInput.Script("real\t6s\nuser\t11s\n\nsys\t0s\n", "next\n"));

        Assert.Equal("real\t6s\nuser\t11s\n\nsys\t0s", await ReadAsync(reader));
        Assert.Equal("next", await ReadAsync(reader));
        Assert.Null(await ReadAsync(reader));
    }

    [Fact]
    public async Task ReadAsync_WaitsForAnUnfinishedLastLine()
    {
        PromptReader reader = Create(ScriptedConsoleInput.Script("one\ntw", "o\n"));

        Assert.Equal("one\ntwo", await ReadAsync(reader));
    }

    [Fact]
    public async Task ReadAsync_WaitsBrieflyForTheRestOfAPaste()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script("one\n");
        PromptReader reader = new(input, TimeSpan.FromMinutes(1));

        Task<string?> read = ReadAsync(reader);
        await Task.Delay(30, TestContext.Current.CancellationToken);
        Assert.False(read.IsCompleted);

        input.Press("two\n");
        Assert.True(SpinWait.SpinUntil(() => !input.HasWaitingInput, s_limit));
        input.IsInteractive = false;

        Assert.Equal("one\ntwo", await read);
    }

    [Fact]
    public async Task ReadAsync_KeepsRedirectedInputLineByLine()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script("one\ntwo\n");
        input.IsInteractive = false;
        PromptReader reader = Create(input);

        Assert.Equal("one", await ReadAsync(reader));
        Assert.Equal("two", await ReadAsync(reader));
    }

    [Fact]
    public async Task ReadAsync_GivesTheNextReaderALineLeftByACancelledRead()
    {
        ScriptedConsoleInput input = new();
        PromptReader reader = Create(input);

        using CancellationTokenSource stop = new(TimeSpan.FromMilliseconds(50));
        Assert.Null(await reader.ReadAsync(stop.Token));

        input.Enqueue("kept\n");
        Assert.Equal("kept", await ReadAsync(reader));
    }

    [Fact]
    public async Task BufferWhileAsync_ReadsInputDuringTheWorkAndReturnsItAfterwards()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script();
        PromptReader reader = Create(input);

        await BufferAsync(reader, input, "one\ntwoo\b\n");

        Assert.Equal("one\ntwo", await ReadAsync(reader));
        Assert.Equal("one\ntwo\n", input.Echoed);
    }

    [Fact]
    public async Task ReadAsync_LetsALineStartedDuringTheWorkBeEdited()
    {
        ScriptedConsoleInput input = new();
        PromptReader reader = Create(input);
        await BufferAsync(reader, input, "what iz");

        Task<string?> read = ReadAsync(reader);
        input.Press("\bs this?\n");

        Assert.Equal("what is this?", await read);
    }

    [Fact]
    public async Task BufferWhileAsync_LeavesRedirectedInputAlone()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script();
        input.IsInteractive = false;
        input.Press("one\n");
        PromptReader reader = Create(input);

        await reader.BufferWhileAsync(Task.Delay(30, TestContext.Current.CancellationToken));

        Assert.True(input.HasWaitingInput);
        Assert.Equal("one", await ReadAsync(reader));
    }

    [Fact]
    public async Task BufferWhileAsync_SurfacesFailures()
    {
        PromptReader reader = Create(ScriptedConsoleInput.Script());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reader.BufferWhileAsync(Task.FromException(new InvalidOperationException("boom"))));
    }

    [Fact]
    public async Task BufferWhileAsync_SurfacesFailuresThatHappenWhileItWaits()
    {
        PromptReader reader = Create(ScriptedConsoleInput.Script());
        TaskCompletionSource work = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task buffering = reader.BufferWhileAsync(work.Task);
        await Task.Delay(120, TestContext.Current.CancellationToken);
        Assert.False(buffering.IsCompleted);
        work.SetException(new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => buffering.WaitAsync(s_limit, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DiscardWaitingAsync_DropsBufferedAndWaitingInput()
    {
        ScriptedConsoleInput input = ScriptedConsoleInput.Script("fresh\n");
        PromptReader reader = Create(input);
        await BufferAsync(reader, input, "abc");
        input.Press("de\n");

        Assert.Equal(6, await reader.DiscardWaitingAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await reader.DiscardWaitingAsync(TestContext.Current.CancellationToken));
        Assert.Equal("fresh", await ReadAsync(reader));
    }
}
