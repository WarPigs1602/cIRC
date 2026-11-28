using System.Collections.ObjectModel;
using System.Collections;
using System.Linq;
using System.Reflection;
using Avalonia.Media;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ConfigurationManager _manager;

    public SettingsViewModel(ConfigurationManager manager)
    {
        _manager = manager;
        Configuration = ConfigurationManager.Clone(manager.Configuration);
    }

    public ClientConfiguration Configuration { get; }

    public IdentityConfiguration Identity => Configuration.Identity;
    public AppearanceConfiguration Appearance => Configuration.Appearance;
    public BehaviourConfiguration Behaviour => Configuration.Behaviour;
    public NotificationConfiguration Notifications => Configuration.Notifications;
    public LoggingConfiguration Logging => Configuration.Logging;
    public ScriptingConfiguration Scripting => Configuration.Scripting;

    public ObservableCollection<NetworkConfiguration> Networks => Configuration.Networks;

    [ObservableProperty]
    private NetworkConfiguration? _selectedNetwork;

    public IReadOnlyList<string> ThemeOptions { get; } = ["Dark", "Light", "System"];

    public IReadOnlyList<LanguageInfo> LanguageOptions { get; } = JsonLocalizer.Instance.AvailableLanguages;

    public LanguageInfo? SelectedLanguage
    {
        get => LanguageOptions.FirstOrDefault(l => l.Code == Configuration.Language);
        set => Configuration.Language = value?.Code ?? "system";
    }

    /// <summary>All font families installed on the system, used by the font pickers in settings.</summary>
    public IReadOnlyList<string> FontFamilies => GetInstalledFonts();

    private static IReadOnlyList<string> GetInstalledFonts()
    {
        try
        {
            var manager = FontManager.Current;
            var iface = manager.GetType().GetInterface("Avalonia.Platform.IFontManagerImpl");
            var method = iface?.GetMethod("GetInstalledFontFamilyNames", new[] { typeof(bool) });
            if (method is not null &&
                method.Invoke(manager, new object[] { true }) is System.Collections.IEnumerable names)
            {
                return names.Cast<object>()
                            .Select(static n => n.ToString()!)
                            .Order(StringComparer.OrdinalIgnoreCase)
                            .ToList();
            }
        }
        catch
        {
            // Fall back to a curated list below if font enumeration is unavailable.
        }

        return
        [
            "Cascadia Mono", "Consolas", "Menlo", "Monaco", "Segoe UI", "Arial",
            "DejaVu Sans Mono", "Liberation Mono", "monospace",
        ];
    }

    [RelayCommand]
    private void AddNetwork()
    {
        var network = new NetworkConfiguration
        {
            Name = "New Network",
            Servers = { new ServerConfiguration { Host = "irc.example.org", Port = 6697, UseTls = true, Enabled = true } },
        };
        Networks.Add(network);
        SelectedNetwork = network;
    }

    [RelayCommand]
    private void RemoveNetwork(NetworkConfiguration? network)
    {
        if (network is not null)
        {
            Networks.Remove(network);
        }
    }

    [RelayCommand]
    private void AddServer(NetworkConfiguration? network)
    {
        if (network is not null)
        {
            network.Servers.Add(new ServerConfiguration { Port = 6697, UseTls = true, Enabled = true });
        }
    }

    [RelayCommand]
    private void RemoveServer(ServerConfiguration? server)
    {
        if (SelectedNetwork is { } network && server is not null)
        {
            network.Servers.Remove(server);
        }
    }

    [RelayCommand]
    private void AddChannel(NetworkConfiguration? network)
    {
        if (network is not null)
        {
            network.Channels.Add(new ChannelConfiguration { Name = "#channel", AutoJoin = true });
        }
    }

    [RelayCommand]
    private void RemoveChannel(ChannelConfiguration? channel)
    {
        if (SelectedNetwork is { } network && channel is not null)
        {
            network.Channels.Remove(channel);
        }
    }

    public void Save()
    {
        _manager.Save(Configuration);
    }
}
