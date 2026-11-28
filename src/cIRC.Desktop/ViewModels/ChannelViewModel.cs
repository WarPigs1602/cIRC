using System.Collections.ObjectModel;
using Avalonia.Media;
using CIrc.Core.Localization;
using CIrc.Desktop.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public enum ChannelKind
{
    Server,
    Channel,
    Query,
    List,
    About,
}

public sealed partial class NickViewModel : ObservableObject
{
    /// <summary>The channel this nick belongs to, used to resolve the network and client for actions.</summary>
    public ChannelViewModel? Owner { get; set; }

    [ObservableProperty]
    private string _nick = string.Empty;

    [ObservableProperty]
    private string _hostmask = string.Empty;

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    private int _rank;

    [ObservableProperty]
    private bool _isAway;

    partial void OnIsAwayChanged(bool value) => OnPropertyChanged(nameof(HoverInfo));

    [ObservableProperty]
    private string? _awayMessage;

    partial void OnAwayMessageChanged(string? value) => OnPropertyChanged(nameof(HoverInfo));

    [ObservableProperty]
    private bool _isSelf;

    [ObservableProperty]
    private string? _account;

    partial void OnAccountChanged(string? value) => OnPropertyChanged(nameof(HoverInfo));

    [ObservableProperty]
    private string _prefixSymbols = string.Empty;

    partial void OnPrefixSymbolsChanged(string value)
    {
        OnPropertyChanged(nameof(HighestPrefixSymbol));
        OnPropertyChanged(nameof(HighestPrefixEmoji));
        OnPropertyChanged(nameof(HoverInfo));
    }

    /// <summary>Only the highest channel-status symbol (e.g. @, +), without the redundant lower ones.</summary>
    public string HighestPrefixSymbol => PrefixSymbols.Length > 0 ? PrefixSymbols[..1] : string.Empty;

    /// <summary>Emoji representation of the highest channel-status (jWebIRC style), e.g. 👑 ⭐ 🔊.</summary>
    public string HighestPrefixEmoji => PrefixSymbols.Length > 0 ? PrefixToEmoji(PrefixSymbols[0]) : string.Empty;

    private static string PrefixToEmoji(char symbol) => symbol switch
    {
        '!' => "\u26A1",     // ⚡ special
        '~' => "\U0001F451", // 👑 owner
        '&' => "\U0001F6E1", // 🛡️ admin
        '@' => "\u2B50",     // ⭐ op
        '%' => "\U0001F530", // 🔰 half-op
        '+' => "\U0001F50A", // 🔊 voice
        _   => symbol.ToString(),
    };

    [ObservableProperty]
    private bool _isOperator;

    [ObservableProperty]
    private bool _isHalfOperator;

    [ObservableProperty]
    private bool _isVoiced;

    /// <summary>
    /// Per-membership-mode grant/remove capabilities, derived from the server's PREFIX= list and the
    /// viewer's own rank. Replaces the old fixed op/voice flags so every supported mode (owner, admin,
    /// op, half-op, voice, …) is offered when the server advertises it.
    /// </summary>
    public List<NickModeAction> PrefixModeActions { get; set; } = new();

    /// <summary>Viewer may kick this nick.</summary>
    [ObservableProperty]
    private bool _canKick;

    /// <summary>Viewer may ban this nick.</summary>
    [ObservableProperty]
    private bool _canBan;

    /// <summary>
    /// Multi-line hover text. Surfaces away status (when the user is away) plus account and
    /// channel modes. Returns <c>null</c> when there is nothing worth showing.
    /// </summary>
    public string? HoverInfo
    {
        get
        {
            var lines = new List<string> { DisplayName };

            if (!string.IsNullOrEmpty(Account))
            {
                lines.Add($"Account: {Account}");
            }

            if (IsAway)
            {
                lines.Add(string.IsNullOrEmpty(AwayMessage)
                    ? "Away"
                    : $"Away: {AwayMessage}");
            }

            if (!string.IsNullOrEmpty(PrefixSymbols))
            {
                lines.Add($"Modes: {PrefixSymbols}");
            }

            return lines.Count > 1 ? string.Join("\n", lines) : null;
        }
    }
}

public sealed partial class ChannelViewModel : ObservableObject
{
    private readonly MainViewModel _owner;

    public ChannelViewModel(MainViewModel owner, NetworkViewModel network, string name, ChannelKind kind)
    {
        _owner = owner;
        Network = network;
        Name = name;
        Kind = kind;
        _owner.Localizer.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(CloseLabel));
        };
    }

    public NetworkViewModel Network { get; }

    /// <summary>The owning <see cref="MainViewModel"/>, used by nested nick controls to reach commands.</summary>
    public MainViewModel Main => _owner;

    public string Name { get; }

    public ChannelKind Kind { get; }

    public string DisplayName => Kind == ChannelKind.Server ? _owner.Localizer.Get("app.statusWindow") :
        Kind == ChannelKind.About ? _owner.Localizer.Get("menu.helpAbout") : Name;

    [ObservableProperty]
    private string? _topic;

    [ObservableProperty]
    private bool _isJoined;

    [ObservableProperty]
    private int _userCount;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private int _unreadCount;

    public ObservableCollection<MessageLine> Messages { get; } = new();

    public ObservableCollection<NickViewModel> Nicks { get; } = new();

    [ObservableProperty]
    private string? _topicSetBy;

    public bool ShowNickListForChannel => Kind == ChannelKind.Channel;

    [ObservableProperty]
    private ChannelListViewModel? _listViewModel;

    public bool IsChannelList => Kind == ChannelKind.List;

    public bool CanClose => Kind is not (ChannelKind.Server or ChannelKind.About);

    public string CloseLabel => Kind == ChannelKind.Channel ? _owner.Localizer.Get("tab.part") : _owner.Localizer.Get("button.close");

    private new void OnPropertyChanged(string? propertyName) =>
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(propertyName));

    [RelayCommand]
    private void Close() => _owner.CloseChannel(this);

    public void MarkRead()
    {
        UnreadCount = 0;
    }
}

/// <summary>
/// Describes whether the viewer can grant or remove a single membership mode for a nick. The modes
/// come straight from the server's PREFIX= capability, so every prefix the server supports (owner,
/// admin, op, half-op, voice, …) is represented instead of only @ and +.
/// </summary>
public sealed class NickModeAction
{
    public char Mode { get; init; }

    public char Symbol { get; init; }

    /// <summary>Localized label for the mode, e.g. "Op", "HalfOp", "Owner".</summary>
    public string Label { get; init; } = string.Empty;

    public bool CanGrant { get; init; }

    public bool CanRemove { get; init; }
}
