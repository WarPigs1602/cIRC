namespace CIrc.Core.Formatting;

/// <summary>
/// A decoded CTCP request or reply.
/// </summary>
public sealed record CtcpMessage(string Command, string Arguments)
{
    public bool IsAction => Command.Equals("ACTION", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Helpers for the Client-To-Client Protocol layered on top of PRIVMSG/NOTICE.
/// </summary>
public static class Ctcp
{
    public const string Action = "ACTION";
    public const string Version = "VERSION";
    public const string Ping = "PING";
    public const string Time = "TIME";
    public const string ClientInfo = "CLIENTINFO";
    public const string Source = "SOURCE";
    public const string Finger = "FINGER";
    public const string UserInfo = "USERINFO";
    public const string Dcc = "DCC";

    /// <summary>Attempts to decode a CTCP payload from a PRIVMSG/NOTICE text.</summary>
    public static bool TryParse(string text, out CtcpMessage message)
    {
        message = new CtcpMessage(string.Empty, string.Empty);
        if (text.Length < 2 || text[0] != IrcControlCodes.CtcpDelimiter)
        {
            return false;
        }

        var end = text.IndexOf(IrcControlCodes.CtcpDelimiter, 1);
        var body = end < 0 ? text[1..] : text[1..end];
        if (body.Length == 0)
        {
            return false;
        }

        var space = body.IndexOf(' ');
        message = space < 0
            ? new CtcpMessage(body.ToUpperInvariant(), string.Empty)
            : new CtcpMessage(body[..space].ToUpperInvariant(), body[(space + 1)..]);

        return true;
    }

    public static string Build(string command, string? arguments = null) =>
        string.IsNullOrEmpty(arguments)
            ? $"{IrcControlCodes.CtcpDelimiter}{command}{IrcControlCodes.CtcpDelimiter}"
            : $"{IrcControlCodes.CtcpDelimiter}{command} {arguments}{IrcControlCodes.CtcpDelimiter}";

    public static string BuildAction(string text) => Build(Action, text);

    /// <summary>The list of CTCP commands this client answers, for CLIENTINFO.</summary>
    public static string SupportedCommands => "ACTION CLIENTINFO PING SOURCE TIME VERSION USERINFO";
}
