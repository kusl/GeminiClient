namespace GeminiClientConsole;

public enum BlockReply
{
    Send,
    Discard,
    Exit,
    Append
}

public readonly record struct PromptInput(string Text)
{
    public bool IsBlock => Text.Contains('\n');

    public int LineCount => Text.Length == 0 ? 0 : Text.Count(c => c == '\n') + 1;

    public static PromptInput From(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        string trimmed = raw.Trim();
        return new PromptInput(trimmed.Contains('\n') ? raw.TrimStart('\r', '\n').TrimEnd() : trimmed);
    }

    public PromptInput Append(PromptInput other) => new($"{Text}\n{other.Text}");

    public BlockReply AsBlockReply() => Text.ToLowerInvariant() switch
    {
        "" => BlockReply.Send,
        "cancel" => BlockReply.Discard,
        "exit" or "quit" => BlockReply.Exit,
        _ => BlockReply.Append
    };
}
