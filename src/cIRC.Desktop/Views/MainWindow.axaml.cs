using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CIrc.Core.Configuration;
using CIrc.Core.Formatting;
using CIrc.Desktop.Models;
using CIrc.Desktop.ViewModels;
using System.Collections.Generic;
using System.ComponentModel;

namespace CIrc.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        KeyDown += OnWindowKeyDown;
        GotFocus += OnWindowGotFocus;
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        PositionChanged += OnPositionChanged;
        Resized += OnResized;
    }

    private WindowConfiguration? WindowConfig => ViewModel?.Hub.Configuration.Window;

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        var config = WindowConfig;
        if (config is null)
        {
            return;
        }

        // Restore size first, then position, then state — order matters so the
        // maximised/full-screen state applies to the restored bounds.
        if (config.Width > 0 && config.Height > 0)
        {
            Width = config.Width;
            Height = config.Height;
        }

        Position = ClampToScreen((int)config.X, (int)config.Y);

        if (config.IsFullScreen)
        {
            WindowState = WindowState.FullScreen;
        }
        else if (config.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    // Keep the window on-screen: if the saved position falls outside every monitor,
    // fall back to the default top-left so a disconnected monitor can't hide the window.
    private PixelPoint ClampToScreen(int x, int y)
    {
        var point = new PixelPoint(x, y);
        foreach (var screen in Screens.All)
        {
            var bounds = screen.Bounds;
            if (point.X >= bounds.X && point.X < bounds.X + bounds.Width &&
                point.Y >= bounds.Y && point.Y < bounds.Y + bounds.Height)
            {
                return point;
            }
        }

        return new PixelPoint(100, 100);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        SaveWindowState();
        ViewModel?.Hub.ConfigManager.Save();
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        var config = WindowConfig;
        if (config is null || WindowState != WindowState.Normal)
        {
            return;
        }

        config.X = Position.X;
        config.Y = Position.Y;
    }

    private void OnResized(object? sender, WindowResizedEventArgs e)
    {
        var config = WindowConfig;
        if (config is null || WindowState != WindowState.Normal)
        {
            return;
        }

        config.Width = Width;
        config.Height = Height;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            var config = WindowConfig;
            if (config is not null)
            {
                config.IsMaximized = WindowState == WindowState.Maximized;
                config.IsFullScreen = WindowState == WindowState.FullScreen;
            }
        }
    }

    private void SaveWindowState()
    {
        var config = WindowConfig;
        if (config is null)
        {
            return;
        }

        // Only persist position/size for the normal (restored) state — otherwise
        // we would store the maximised/full-screen bounds.
        if (WindowState == WindowState.Normal)
        {
            config.X = Position.X;
            config.Y = Position.Y;
            config.Width = Width;
            config.Height = Height;
        }

        config.IsMaximized = WindowState == WindowState.Maximized;
        config.IsFullScreen = WindowState == WindowState.FullScreen;
    }

    private void OnWindowGotFocus(object? sender, GotFocusEventArgs e)
    {
        // Hide the welcome overlay as soon as focus moves to anything outside of it
        // (e.g. the chat input or the channel tree), so it never blocks interaction.
        if (ViewModel is { IsWelcome: true } && e.Source is Visual source &&
            source.FindAncestorOfType<WelcomeView>() is null)
        {
            ViewModel.IsWelcome = false;
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control) && IsChatFocused)
        {
            ChatBox.SelectAll();
            e.Handled = true;
        }
    }

    private bool IsChatFocused => ChatBox.IsFocused || MessageScroll.IsFocused;

    private async Task CopyAllMessages()
    {
        if (ViewModel?.ActiveChannel is { } channel && channel.Messages.Count > 0)
        {
            var allText = string.Join(Environment.NewLine,
                channel.Messages.Select(m => $"[{m.Timestamp.ToLocalTime():HH:mm:ss}] {(m.Sender is not null ? $"<{m.Sender}> " : "")}{m.Text}"));
            if (this.GetVisualRoot() is TopLevel tl)
            {
                await tl.Clipboard!.SetTextAsync(allText);
            }
        }
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.ScrollRequested += (_, _) => ScrollToEnd();
            vm.ShowSettingsRequested += (_, _) => OpenSettings();
            vm.ShowScriptEditorRequested += (_, _) => OpenScriptEditor();
            vm.QuitRequested += (_, _) => Close();
            vm.PropertyChanged += OnViewModelPropertyChanged;
            vm.Networks.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(RebuildNetworkMenu);
            RebuildNetworkMenu();
        }
    }

    private void OnFileMenuOpened(object? sender, RoutedEventArgs e) => RebuildNetworkMenu();

    /// <summary>
    /// Fills the combined Network submenu with one entry per configured network. The label follows
    /// the network's status, so a single entry is enough to connect or disconnect it.
    /// </summary>
    private void RebuildNetworkMenu()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var items = new List<Control>();

        foreach (var network in vm.Networks.Where(static n => n.HasClient))
        {
            var label = (network.IsConnected
                ? vm.Localizer.Get("menu.networkDisconnect")
                : vm.Localizer.Get("menu.networkConnect")) + " " + network.Name;

            items.Add(new MenuItem
            {
                Header = label,
                Command = vm.ToggleConnectionCommand,
                CommandParameter = network,
            });
        }

        if (items.Count == 0)
        {
            items.Add(new MenuItem { Header = vm.Localizer.Get("menu.networkNoneConfigured"), IsEnabled = false });
        }

        items.Add(new Separator());
        items.Add(new MenuItem { Header = vm.Localizer.Get("menu.networkManage"), Command = vm.OpenSettingsCommand });

        NetworkMenu.ItemsSource = items;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveChannel))
        {
            UpdateChannelSelection();
        }
    }

    private void UpdateChannelSelection()
    {
        if (ViewModel?.ActiveChannel is not { } activeChannel)
        {
            return;
        }

        // When a window is new, the tree may not be laid out yet (a freshly added network), so the
        // inner list box is not reachable. Retry once after the next layout pass.
        if (!ApplyChannelSelection(activeChannel))
        {
            Dispatcher.UIThread.Post(UpdateChannelSelection);
        }
    }

    /// <returns>True once the active channel is selected in the tree; false when the tree is not ready.</returns>
    private bool ApplyChannelSelection(ChannelViewModel activeChannel)
    {
        if (ViewModel?.ActiveChannel is not { } current || current != activeChannel)
        {
            return true;
        }

        var layoutPending = false;
        var isSpecial = ViewModel.SpecialPages.Contains(activeChannel);

        // Special (About/Welcome) page and the network windows live in separate list boxes; only
        // one of them may show a selection at a time.
        if (isSpecial)
        {
            if (SpecialList.SelectedItem != activeChannel)
            {
                SpecialList.SelectedItem = activeChannel;
            }
        }
        else if (SpecialList.SelectedItem is not null)
        {
            SpecialList.SelectedItem = null;
        }

        // Exactly one channel across all networks may be selected. Selecting the active window
        // must clear the previous one, otherwise a stale selection keeps it looking "marked" and
        // makes it impossible to click back to (the selection would not change, so nothing fires).
        foreach (var network in ViewModel.Networks)
        {
            var channelList = FindChannelListBox(network);
            var containsActive = network.Channels.Contains(activeChannel);

            if (containsActive)
            {
                if (channelList is null)
                {
                    layoutPending = true;
                    continue;
                }

                if (channelList.SelectedItem != activeChannel)
                {
                    channelList.SelectedItem = activeChannel;
                    channelList.ScrollIntoView(activeChannel);
                }
            }
            else if (channelList?.SelectedItem is not null)
            {
                channelList.SelectedItem = null;
            }
        }

        return !layoutPending;
    }

    private ListBox? FindChannelListBox(NetworkViewModel network)
    {
        // The per-channel list box is nested several levels below the network node, so a shallow
        // child scan never reaches it. Walk the whole visual subtree and match by ItemsSource.
        return NetworkList.GetVisualDescendants()
            .OfType<ListBox>()
            .FirstOrDefault(lb => lb.ItemsSource == network.Channels);
    }

    private void ScrollToEnd()
    {
        Dispatcher.UIThread.Post(() => MessageScroll.Offset = new Vector(0, 1e9), DispatcherPriority.Background);
    }

    private void OnChannelSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is ChannelViewModel channel)
        {
            ViewModel!.ActiveChannel = channel;
        }
    }

    private void OnSpecialSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is ChannelViewModel channel)
        {
            ViewModel!.ActiveChannel = channel;
        }
    }

    private async void OnCopySelectionClick(object? sender, RoutedEventArgs e)
    {
        var selected = ChatBox.SelectedText;
        if (string.IsNullOrEmpty(selected))
        {
            await CopyAllMessages();
            return;
        }

        if (this.GetVisualRoot() is TopLevel tl)
        {
            await tl.Clipboard!.SetTextAsync(selected);
        }
    }

    private async void OnCopyAllClick(object? sender, RoutedEventArgs e)
    {
        await CopyAllMessages();
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        ChatBox.SelectAll();
    }

    private void OnClearScrollbackClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.ActiveChannel is { } channel && channel.Messages is System.Collections.IList list)
        {
            list.Clear();
        }
    }

    private void OnColorPaletteMenuClick(object? sender, RoutedEventArgs e)
    {
        InputBox.Focus();
        InsertColorMenu(InputBox);
    }

    private void OnNickTextLoaded(object? sender, RoutedEventArgs e)
    {
        // The nick context menu is rebuilt each time it opens so the grant/remove entries reflect the
        // server's current PREFIX= modes and the viewer's rank for this nick.
        if (sender is TextBlock { ContextMenu: { } menu })
        {
            menu.Opening -= OnNickContextMenuOpening;
            menu.Opening += OnNickContextMenuOpening;
        }
    }

    private void OnNickContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: NickViewModel nick } menu)
        {
            return;
        }

        // The nick list uses multi-selection as a "marked" set. When one or more nicks are marked,
        // the menu acts on all of them at once; otherwise it falls back to the single right-clicked nick.
        var targets = NickListBox.SelectedItems?.Count > 0
            ? NickListBox.SelectedItems.OfType<NickViewModel>().ToList()
            : new List<NickViewModel> { nick };

        menu.ItemsSource = NickActions.BuildContextMenuItems(targets);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } vm)
        {
            vm.SendCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbB)
        {
            InsertControlCode(tbB, IrcControlCodes.Bold);
            e.Handled = true;
        }
        else if (e.Key == Key.I && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbI)
        {
            InsertControlCode(tbI, IrcControlCodes.Italic);
            e.Handled = true;
        }
        else if (e.Key == Key.U && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbU)
        {
            InsertControlCode(tbU, IrcControlCodes.Underline);
            e.Handled = true;
        }
        else if (e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbR)
        {
            InsertControlCode(tbR, IrcControlCodes.ReverseColor);
            e.Handled = true;
        }
        else if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbK)
        {
            InsertColorMenu(tbK);
            e.Handled = true;
        }
        else if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbO)
        {
            InsertControlCode(tbO, IrcControlCodes.Reset);
            e.Handled = true;
        }
        else if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control) && sender is TextBox tbS)
        {
            InsertControlCode(tbS, IrcControlCodes.Strikethrough);
            e.Handled = true;
        }
        else if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && sender is TextBox tbTab)
        {
            CompleteNick(tbTab);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && e.KeyModifiers == KeyModifiers.None && sender is TextBox tbUp)
        {
            if (ViewModel?.NavigateHistoryUp(tbUp.Text ?? string.Empty) is { } previous)
            {
                tbUp.Text = previous;
                tbUp.CaretIndex = previous.Length;
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None && sender is TextBox tbDown)
        {
            if (ViewModel?.NavigateHistoryDown() is { } next)
            {
                tbDown.Text = next;
                tbDown.CaretIndex = next.Length;
            }

            e.Handled = true;
        }
    }

    private NickCompletionState? _completion;

    private sealed class NickCompletionState
    {
        public string Partial { get; init; } = string.Empty;

        public List<string> Matches { get; init; } = new();

        public int Index { get; set; }
    }

    private void CompleteNick(TextBox tb)
    {
        var vm = ViewModel;
        if (vm?.ActiveChannel is null)
        {
            return;
        }

        var text = tb.Text ?? string.Empty;
        var caret = tb.CaretIndex;
        var start = caret;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
        {
            start--;
        }

        var partial = text.Substring(start, caret - start);
        if (string.IsNullOrEmpty(partial))
        {
            _completion = null;
            return;
        }

        var max = vm.Hub.Configuration.Behaviour.MaximumNickCompletions;
        var matches = vm.ActiveChannel.Nicks
            .Select(static n => n.Nick)
            .Where(n => n.Length > 0 && n.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();

        if (matches.Count == 0)
        {
            _completion = null;
            return;
        }

        if (matches.Count == 1)
        {
            ReplaceToken(tb, text, start, caret, matches[0], vm, addSuffix: true);
            _completion = null;
            return;
        }

        var common = LongestCommonPrefix(matches);
        if (common.Length > partial.Length)
        {
            // Extend to the longest shared prefix; start cycling only once there is no further extension.
            ReplaceToken(tb, text, start, caret, common, vm, addSuffix: false);
            _completion = null;
            return;
        }

        if (_completion is not null && _completion.Partial == partial && _completion.Matches.Count == matches.Count)
        {
            _completion.Index = (_completion.Index + 1) % _completion.Matches.Count;
        }
        else
        {
            _completion = new NickCompletionState { Partial = partial, Matches = matches, Index = 0 };
        }

        ReplaceToken(tb, text, start, caret, _completion.Matches[_completion.Index], vm, addSuffix: true);
    }

    private static void ReplaceToken(TextBox tb, string text, int start, int caret, string replacement, MainViewModel vm, bool addSuffix)
    {
        var before = text[..start];
        var after = text[caret..];
        var suffix = addSuffix ? (start == 0 ? vm.Hub.Configuration.Behaviour.NickCompletionSuffix : " ") : string.Empty;
        var inserted = before + replacement + suffix;
        tb.Text = inserted + after;
        tb.CaretIndex = inserted.Length;
    }

    private static string LongestCommonPrefix(IEnumerable<string> values)
    {
        var list = values.ToList();
        if (list.Count == 0)
        {
            return string.Empty;
        }

        var prefix = list[0];
        foreach (var value in list.Skip(1))
        {
            var i = 0;
            while (i < prefix.Length && i < value.Length &&
                   char.ToLowerInvariant(prefix[i]) == char.ToLowerInvariant(value[i]))
            {
                i++;
            }

            prefix = prefix[..i];
            if (prefix.Length == 0)
            {
                break;
            }
        }

        return prefix;
    }

    private static void InsertControlCode(TextBox tb, char code)
    {
        var start = tb.CaretIndex;
        var text = tb.Text ?? "";
        var before = text[..start];
        var after = text[start..];
        tb.Text = $"{before}{code}{after}";
        tb.CaretIndex = start + 1;
    }

    private void InsertColorMenu(TextBox tb)
    {
        var popup = new ColorPalettePopup(tb);
        popup.ColorSelected += (_, colorIndex) =>
        {
            InsertColorCode(tb, colorIndex);
            popup.Close();
        };
        popup.Show(this);
    }

    private static void InsertColorCode(TextBox tb, int colorIndex)
    {
        var code = IrcControlCodes.Color;
        var colorCode = colorIndex.ToString("D2");
        var start = tb.CaretIndex;
        var text = tb.Text ?? "";
        var before = text[..start];
        var after = text[start..];
        tb.Text = $"{before}{code}{colorCode}{after}";
        tb.CaretIndex = start + 3;
    }

    private async void OpenScriptEditor()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var editor = new ScriptEditorWindow(vm.Hub).WithTaskbarEntry(this);
        await editor.ShowDialog(this);
    }

    private async void OpenSettings()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var dialog = new SettingsWindow(vm).WithTaskbarEntry(this);
        dialog.SettingsApplied += (_, _) => ApplySettings(vm);
        await dialog.ShowDialog<bool>(this);
    }

    private void ApplySettings(MainViewModel vm)
    {
        _ = vm.Hub.ApplyNetworkConfigurationAsync();
        ApplyAppearance();
    }

    public void ApplyAppearance()
    {
        if (ViewModel?.Hub.Configuration.Appearance is not { } appearance)
        {
            return;
        }

        var variant = appearance.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase)
            ? ThemeVariant.Light
            : appearance.Theme.Equals("System", StringComparison.OrdinalIgnoreCase)
                ? ThemeVariant.Default
                : ThemeVariant.Dark;
        Application.Current!.RequestedThemeVariant = variant;

        var fontFamily = new FontFamily(appearance.FontFamily);
        ChatBox.FontFamily = fontFamily;
        ChatBox.FontSize = appearance.FontSize;
        InputBox.FontSize = appearance.FontSize;
        NickListBox.FontFamily = fontFamily;
        NickListBox.FontSize = appearance.FontSize;

        LayoutGrid.ColumnDefinitions[0].Width = new GridLength(appearance.NetworkTreeWidth);
        ViewModel.ShowNickList = appearance.ShowNickList;
        ViewModel.ShowTopicBar = appearance.ShowTopicBar;
        ViewModel.ShowStatusBar = appearance.ShowStatusBar;
        NickListBorder.Width = appearance.NickListWidth;
        ChatBox.LineHeight = appearance.FontSize + appearance.LineSpacing;

        // Put the emoji font first so colour emoji glyphs are preferred over any monochrome
        // emoji that the text font might carry, while normal text still falls through to it.
        InputBox.FontFamily = appearance.UseSeparateEmojiFont &&
                              !string.IsNullOrWhiteSpace(appearance.EmojiFontFamily)
            ? new FontFamily($"{appearance.EmojiFontFamily}, {appearance.FontFamily}")
            : fontFamily;
    }
}
