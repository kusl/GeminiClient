using System.Diagnostics;
using System.Text;

namespace GeminiClientConsole;

public sealed class PromptReader
{
    public static readonly TimeSpan DefaultPasteWindow = TimeSpan.FromMilliseconds(50);

    private static readonly TimeSpan s_pollInterval = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan s_requestPollInterval = TimeSpan.FromMilliseconds(50);

    private readonly IConsoleInput _input;
    private readonly TimeSpan _pasteWindow;
    private readonly StringBuilder _typedAhead = new();
    private Task<string?>? _pendingLine;

    public PromptReader(IConsoleInput input)
        : this(input, DefaultPasteWindow)
    {
    }

    public PromptReader(IConsoleInput input, TimeSpan pasteWindow)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _pasteWindow = pasteWindow;
    }

    private bool CanPoll => _input.IsInteractive && _pendingLine is null;

    public async Task<PromptInput?> ReadAsync(CancellationToken cancellationToken = default)
    {
        string? line = await TakeTypedAheadAsync(cancellationToken) ?? await ReadLineAsync(cancellationToken);
        if (line is null)
        {
            return null;
        }

        StringBuilder text = new(line);
        while (await IsMoreWaitingAsync(cancellationToken))
        {
            string? next = await ReadLineAsync(cancellationToken);
            if (next is null)
            {
                break;
            }

            text.Append('\n').Append(next);
        }

        return cancellationToken.IsCancellationRequested ? null : PromptInput.From(text.ToString());
    }

    public async Task BufferWhileAsync(Task work)
    {
        ArgumentNullException.ThrowIfNull(work);

        while (CanPoll && !work.IsCompleted)
        {
            while (!work.IsCompleted && _input.HasWaitingInput)
            {
                BufferKey();
            }

            await work.WaitAsync(s_requestPollInterval).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await work;
    }

    public async Task<int> DiscardWaitingAsync(CancellationToken cancellationToken = default)
    {
        while (await IsMoreWaitingAsync(cancellationToken))
        {
            BufferKey();
        }

        int discarded = _typedAhead.Length;
        _typedAhead.Clear();
        return discarded;
    }

    private async Task<string?> TakeTypedAheadAsync(CancellationToken cancellationToken)
    {
        if (_typedAhead.Length > 0)
        {
            _input.Echo(_typedAhead.ToString());
        }

        while (_typedAhead.Length > 0 && _typedAhead[^1] != '\n')
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            if (_input.HasWaitingInput)
            {
                _input.Echo(BufferKey());
            }
            else
            {
                await Task.Delay(s_pollInterval, CancellationToken.None);
            }
        }

        if (_typedAhead.Length == 0)
        {
            return null;
        }

        string lines = _typedAhead.ToString(0, _typedAhead.Length - 1);
        _typedAhead.Clear();
        return lines;
    }

    private string BufferKey()
    {
        ConsoleKeyInfo key = _input.ReadKey();

        if (key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n')
        {
            _typedAhead.Append('\n');
            return "\n";
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (_typedAhead.Length == 0 || _typedAhead[^1] == '\n')
            {
                return string.Empty;
            }

            _typedAhead.Length -= char.IsLowSurrogate(_typedAhead[^1]) && _typedAhead.Length > 1 ? 2 : 1;
            return "\b \b";
        }

        if (char.IsControl(key.KeyChar) && key.KeyChar != '\t')
        {
            return string.Empty;
        }

        _typedAhead.Append(key.KeyChar);
        return key.KeyChar.ToString();
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        Task<string?> line = _pendingLine ??= Task.Run(_input.ReadLine, CancellationToken.None);

        await ((Task)line).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!line.IsCompleted)
        {
            return null;
        }

        _pendingLine = null;
        return await line;
    }

    private async Task<bool> IsMoreWaitingAsync(CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        while (CanPoll && !cancellationToken.IsCancellationRequested)
        {
            if (_input.HasWaitingInput)
            {
                return true;
            }

            if (Stopwatch.GetElapsedTime(started) >= _pasteWindow)
            {
                return false;
            }

            await Task.Delay(s_pollInterval, CancellationToken.None);
        }

        return false;
    }
}
