using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _settingsVm = null!;
    private readonly MainViewModel _mainViewModel = null!;
    private readonly string _originalLanguage = null!;
    private readonly EventHandler<ClientConfiguration>? _configurationReloadedHandler;
    private bool _configurationReloaded;

    public event EventHandler? SettingsApplied;

    public SettingsWindow()
    {
        InitializeComponent();
    }

    public SettingsWindow(MainViewModel mainViewModel) : this()
    {
        _mainViewModel = mainViewModel;
        _settingsVm = new SettingsViewModel(mainViewModel.Hub.ConfigManager);
        DataContext = _settingsVm;
        _originalLanguage = mainViewModel.Hub.Configuration.Language;
        _configurationReloadedHandler = (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsVisible)
                {
                    _configurationReloaded = true;
                    Close(false);
                }
            });
        };
        mainViewModel.Hub.ConfigManager.Reloaded += _configurationReloadedHandler;
        Closed += OnSettingsClosed;

        // Expand top-level nodes and select first leaf
        // Show the first panel right away; setting IsSelected before the tree is attached does not raise SelectionChanged.
        SectionTree.SelectedItem = NodeIdentityProfile;
        SelectPanel("IdentityProfile");

        // Select the currently configured font. The stored value may be a fallback list, so
        // pick the first family that is actually installed.
        var firstFamily = (_settingsVm.Appearance.FontFamily ?? string.Empty).Split(',')[0].Trim();
        if (!string.IsNullOrEmpty(firstFamily) && FontBox.Items.IndexOf(firstFamily) >= 0)
        {
            FontBox.SelectedItem = firstFamily;
        }
    }

    private bool LanguageChanged =>
        !string.Equals(_settingsVm.Configuration.Language, _originalLanguage, StringComparison.OrdinalIgnoreCase);

    private void SelectPanel(string tag)
    {
        IdentityProfilePanel.IsVisible = tag == "IdentityProfile";
        IdentdPanel.IsVisible = tag == "Identd";
        AppearanceThemePanel.IsVisible = tag == "AppearanceTheme";
        AppearanceDisplayPanel.IsVisible = tag == "AppearanceDisplay";
        BehaviorConnectionPanel.IsVisible = tag == "BehaviorConnection";
        BehaviorInputPanel.IsVisible = tag == "BehaviorInput";
        BehaviorCtcpPanel.IsVisible = tag == "BehaviorCtcp";
        NotifyEventsPanel.IsVisible = tag == "NotifyEvents";
        NotifyHighlightPanel.IsVisible = tag == "NotifyHighlight";
        LoggingPanel.IsVisible = tag == "Logging";
        ScriptingPanel.IsVisible = tag == "Scripting";
        NetworksPanel.IsVisible = tag == "Networks";
    }

    private async void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (_configurationReloaded)
        {
            Close(false);
            return;
        }

        if (LanguageChanged)
        {
            var tr = JsonLocalizer.Instance;
            var dialog = new ConfirmDialog(
                tr.Get("dialog.languageRestartTitle"),
                tr.Get("dialog.languageRestartText"),
                tr.Get("button.restart"),
                tr.Get("button.later")).WithTaskbarEntry(this);

            if (await dialog.ShowDialog<bool>(this))
            {
                _settingsVm.Save();
                RestartApplication();
                return;
            }

            _settingsVm.Configuration.Language = _originalLanguage;
        }

        _settingsVm.Save();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void RestartApplication()
    {
        var exePath = Process.GetCurrentProcess().MainModule?.FileName;
        if (!string.IsNullOrEmpty(exePath))
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.Shutdown();
        }
        else
        {
            Environment.Exit(0);
        }
    }

    private void OnSectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SectionTree.SelectedItem is not TreeViewItem node)
        {
            return;
        }

        var tag = node.Tag?.ToString();
        if (string.IsNullOrEmpty(tag))
        {
            return;
        }

        // When a parent node is selected, show its first child's content
        var effectiveTag = tag switch
        {
            "Identity" => "IdentityProfile",
            "Appearance" => "AppearanceTheme",
            "Behavior" => "BehaviorConnection",
            "Notifications" => "NotifyEvents",
            _ => tag
        };

        SelectPanel(effectiveTag);
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (_configurationReloaded)
        {
            Close(false);
            return;
        }

        _settingsVm.Save();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsClosed(object? sender, EventArgs e)
    {
        if (_configurationReloadedHandler is not null)
        {
            _mainViewModel.Hub.ConfigManager.Reloaded -= _configurationReloadedHandler;
        }

        Closed -= OnSettingsClosed;
    }

    private async void OnEditNetworkClick(object? sender, RoutedEventArgs e)
    {
        if (_settingsVm.SelectedNetwork is { } network)
        {
            var json = JsonSerializer.Serialize(network, ConfigurationManager.JsonOptions);
            var networkCopy = JsonSerializer.Deserialize<NetworkConfiguration>(json, ConfigurationManager.JsonOptions)
                ?? new NetworkConfiguration();
            var editor = new NetworkEditorWindow(networkCopy).WithTaskbarEntry(this);
            var accepted = await editor.ShowDialog<bool?>(this) == true;

            if (accepted)
            {
                var index = _settingsVm.Networks.IndexOf(network);
                if (index >= 0)
                {
                    _settingsVm.Networks.RemoveAt(index);
                    _settingsVm.Networks.Insert(index, networkCopy);
                    _settingsVm.SelectedNetwork = networkCopy;
                }

                _settingsVm.Save();
                SettingsApplied?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private async void OnStartNetworkTemporarilyClick(object? sender, RoutedEventArgs e)
    {
        if (_settingsVm.SelectedNetwork is not { } network)
        {
            return;
        }

        _settingsVm.Save();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
        await _mainViewModel.StartNetworkTemporarilyAsync(network);
    }
}
