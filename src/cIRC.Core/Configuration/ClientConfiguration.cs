using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace CIrc.Core.Configuration;

public sealed class IdentityConfiguration
{
    public string Nickname { get; set; } = "cIRCuser";

    public List<string> AlternateNicknames { get; set; } = ["cIRCuser_", "cIRCuser__"];

    [JsonIgnore]
    public string AlternateNicknamesText
    {
        get => string.Join(", ", AlternateNicknames);
        set => AlternateNicknames = value.Split(',', System.StringSplitOptions.RemoveEmptyEntries)
                                        .Select(s => s.Trim()).ToList();
    }

    public string UserName { get; set; } = "circ";

    public string RealName { get; set; } = "cIRC user";

    public string QuitMessage { get; set; } = "cIRC - a modern IRCv3 client";

    public string PartMessage { get; set; } = "Leaving";

    public string AwayMessage { get; set; } = "Away";
}

/// <summary>
/// Configuration for the built in ident (RFC 1413) server. When enabled, cIRC answers
/// ident queries for its own IRC connections so servers that require ident accept the
/// client without falling back to a failed/unknown lookup.
/// </summary>
public sealed class IdentdConfiguration
{
    /// <summary>Run the ident server in the background.</summary>
    public bool Enabled { get; set; }

    /// <summary>TCP port the ident server listens on (standard is 113).</summary>
    public int Port { get; set; } = 113;

    /// <summary>
    /// Fixed username returned for queries that cannot be matched to a live connection.
    /// When empty, the global identity username is used as the fallback.
    /// </summary>
    public string Username { get; set; } = string.Empty;
}

public sealed class AppearanceConfiguration
{
    /// <summary>Theme name: Dark, Light or System.</summary>
    public string Theme { get; set; } = "Dark";

    public string FontFamily { get; set; } = "Cascadia Mono, Consolas, Menlo, monospace";

    public double FontSize { get; set; } = 13;

    /// <summary>
    /// Font used for emoji runs. Rendering falls back to the platform emoji font when empty.
    /// </summary>
    public string EmojiFontFamily { get; set; } = "Segoe UI Emoji, Apple Color Emoji, Noto Color Emoji";

    public bool UseSeparateEmojiFont { get; set; } = true;

    /// <summary>Scale factor applied to emoji glyphs relative to the text size.</summary>
    public double EmojiScale { get; set; } = 1.15;

    /// <summary>Expand :shortcodes: to emoji when sending.</summary>
    public bool ExpandEmojiShortcodes { get; set; } = true;

    /// <summary>Append U+FE0F so pictographs render in colour.</summary>
    public bool NormaliseOutgoingEmoji { get; set; } = true;

    public bool ShowTimestamps { get; set; } = true;

    public string TimestampFormat { get; set; } = "HH:mm:ss";

    public bool ColorNicknames { get; set; } = true;

    public bool ShowNickList { get; set; } = true;

    public double NickListWidth { get; set; } = 190;

    public double NetworkTreeWidth { get; set; } = 210;

    public bool ShowTopicBar { get; set; } = true;

    public bool ShowStatusBar { get; set; } = true;

    public bool ShowJoinPartQuit { get; set; } = true;

    public bool ShowModeChanges { get; set; } = true;

    public bool StripIncomingFormatting { get; set; }

    public bool CompactLayout { get; set; }

    public double LineSpacing { get; set; } = 2;

    public int Scrollback { get; set; } = 5000;

    /// <summary>Palette used for nickname colouring (hex values).</summary>
    public List<string> NicknamePalette { get; set; } =
    [
        "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2",
        "#D19A66", "#BE5046", "#7FBBB3", "#A7C080", "#DBBC7F", "#E69875",
    ];

    public bool HighlightUrls { get; set; } = true;

    public bool ShowSeenMarker { get; set; } = true;
}

public sealed class WindowConfiguration
{
    public double X { get; set; } = 100;
    public double Y { get; set; } = 100;
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 800;
    public bool IsMaximized { get; set; }
    public bool IsFullScreen { get; set; }
}

public sealed class BehaviourConfiguration
{
    public string CommandCharacter { get; set; } = "/";

    public bool AutoConnectOnStart { get; set; } = true;

    public bool RejoinChannelsOnReconnect { get; set; } = true;

    public bool ConfirmOnQuit { get; set; } = true;

    public bool AutoAwayEnabled { get; set; }

    public int AutoAwayMinutes { get; set; } = 15;

    public bool SendTypingNotifications { get; set; } = true;

    public bool RequestChatHistory { get; set; } = true;

    public bool AnswerCtcpVersion { get; set; } = true;

    public bool AnswerCtcpPing { get; set; } = true;

    public bool AnswerCtcpTime { get; set; } = true;

    public bool AnswerCtcpClientInfo { get; set; } = true;

    public bool OpenQueryOnNotice { get; set; } = true;

    public bool OpenQueryOnPrivateMessage { get; set; } = true;

    public bool ShowNoticesInActiveWindow { get; set; } = false;

    public bool ShowPrivateMessagesInActiveWindow { get; set; } = false;

    public string CtcpVersionReply { get; set; } = "cIRC {0} - IRCv3.2 client ({1})";

    public bool TabCompleteEmoji { get; set; } = true;

    public string NickCompletionSuffix { get; set; } = ": ";

    public int MaximumNickCompletions { get; set; } = 20;

    public bool WhoisOnDoubleClick { get; set; } = true;

    public bool RejoinOnKick { get; set; }

    public bool SortNickListByRank { get; set; } = true;
}

public sealed class NotificationConfiguration
{
    public bool HighlightOnNickname { get; set; } = true;

    public List<string> HighlightWords { get; set; } = [];

    [JsonIgnore]
    public string HighlightWordsText
    {
        get => string.Join("\n", HighlightWords);
        set => HighlightWords = value.Split('\n', System.StringSplitOptions.RemoveEmptyEntries)
                                     .Select(s => s.Trim()).ToList();
    }

    public List<string> HighlightIgnoreNicks { get; set; } = [];

    [JsonIgnore]
    public string HighlightIgnoreNicksText
    {
        get => string.Join("\n", HighlightIgnoreNicks);
        set => HighlightIgnoreNicks = value.Split('\n', System.StringSplitOptions.RemoveEmptyEntries)
                                             .Select(s => s.Trim()).ToList();
    }

    public bool NotifyOnPrivateMessage { get; set; } = true;

    public bool NotifyOnHighlight { get; set; } = true;

    public bool NotifyOnInvite { get; set; } = true;

    public bool DesktopNotifications { get; set; } = true;

    public bool PlaySound { get; set; }

    public string? SoundFile { get; set; }

    public bool FlashTaskbar { get; set; } = true;
}

public sealed class LoggingConfiguration
{
    public bool Enabled { get; set; } = true;

    public string? Directory { get; set; }

    public bool SeparateFilePerTarget { get; set; } = true;

    public bool LogJoinsAndParts { get; set; } = true;

    public bool LogRawTraffic { get; set; }

    public bool StripFormatting { get; set; } = true;

    public string TimestampFormat { get; set; } = "yyyy-MM-dd HH:mm:ss";

    public int MaxFileSizeMegabytes { get; set; } = 25;

    /// <summary>Number of rotated files to keep.</summary>
    public int RetainedFiles { get; set; } = 5;
}

public sealed class ScriptingConfiguration
{
    public bool Enabled { get; set; } = true;

    public string? ScriptDirectory { get; set; }

    /// <summary>Scripts loaded automatically at start up (file names inside the script directory).</summary>
    public List<string> AutoLoad { get; set; } = [];

    /// <summary>Maximum instructions a single script callback may execute, 0 disables the limit.</summary>
    public int InstructionLimit { get; set; } = 20_000_000;

    public int TimeoutMilliseconds { get; set; } = 5000;

    public bool AllowFileAccess { get; set; }

    public bool AllowRawSend { get; set; } = true;

    public bool LoadPluginAssemblies { get; set; } = true;

    public string? PluginDirectory { get; set; }
}

public sealed class AliasDefinition
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Replacement command; <c>$1</c>..<c>$9</c>, <c>$*</c> and <c>$channel</c> are expanded.</summary>
    public string Command { get; set; } = string.Empty;

    public string? Description { get; set; }
}

[Flags]
public enum IgnoreFlags
{
    None = 0,
    Messages = 1 << 0,
    Notices = 1 << 1,
    Ctcp = 1 << 2,
    Invites = 1 << 3,
    JoinPart = 1 << 4,
    All = Messages | Notices | Ctcp | Invites | JoinPart,
}

public sealed class IgnoreRule
{
    /// <summary>Mask such as <c>nick!*@*</c> or <c>*!*@spam.example</c>.</summary>
    public string Mask { get; set; } = string.Empty;

    public IgnoreFlags Flags { get; set; } = IgnoreFlags.All;

    /// <summary>Limits the rule to one network, null applies it everywhere.</summary>
    public string? Network { get; set; }

    public string? Comment { get; set; }
}

/// <summary>
/// Root of the persisted client configuration.
/// </summary>
public sealed class ClientConfiguration
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>UI language: <c>en</c>, <c>de</c> or <c>system</c>.</summary>
    public string Language { get; set; } = "system";

    public WindowConfiguration Window { get; set; } = new();

    public IdentityConfiguration Identity { get; set; } = new();

    public IdentdConfiguration Identd { get; set; } = new();

    public AppearanceConfiguration Appearance { get; set; } = new();

    public BehaviourConfiguration Behaviour { get; set; } = new();

    public NotificationConfiguration Notifications { get; set; } = new();

    public LoggingConfiguration Logging { get; set; } = new();

    public ScriptingConfiguration Scripting { get; set; } = new();

    public ProxyConfiguration? Proxy { get; set; }

    public ObservableCollection<NetworkConfiguration> Networks { get; set; } = [];

    public List<AliasDefinition> Aliases { get; set; } = [];

    public List<IgnoreRule> Ignores { get; set; } = [];

    /// <summary>Free form settings for modules and scripts.</summary>
    public Dictionary<string, string> Extensions { get; set; } = [];

    [JsonIgnore]
    public string? SourcePath { get; set; }

    public NetworkConfiguration? FindNetwork(string name) =>
        Networks.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Creates a configuration pre-populated with well known networks.</summary>
    public static ClientConfiguration CreateDefault()
    {
        var configuration = new ClientConfiguration();

        configuration.Aliases.AddRange(
        [
            new AliasDefinition { Name = "j", Command = "/join $*", Description = "Join a channel" },
            new AliasDefinition { Name = "q", Command = "/query $*", Description = "Open a private conversation" },
            new AliasDefinition { Name = "wii", Command = "/whois $1 $1", Description = "Extended WHOIS" },
            new AliasDefinition { Name = "op", Command = "/mode $channel +o $*" },
            new AliasDefinition { Name = "deop", Command = "/mode $channel -o $*" },
            new AliasDefinition { Name = "voice", Command = "/mode $channel +v $*" },
            new AliasDefinition { Name = "devoice", Command = "/mode $channel -v $*" },
        ]);

        return configuration;
    }
}
