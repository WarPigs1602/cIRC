namespace CIrc.Desktop.Models;

public enum MessageKind
{
    Normal,
    Action,
    Notice,
    Server,
    JoinPart,
    Mode,
    Topic,
    Nick,
    Kick,
    Quit,
    System,
    Error,
}

public sealed class MessageLine
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public string? Sender { get; init; }

    public string Text { get; init; } = string.Empty;

    public string PlainText => CIrc.Core.Formatting.IrcFormatting.Strip(Text);

    public MessageKind Kind { get; init; } = MessageKind.Normal;

    public bool IsHighlight { get; init; }

    public string? RawLine { get; init; }
}
