using Avalonia.Controls;
using Avalonia.Interactivity;
using CIrc.Core.Configuration;
using CIrc.Core.Net;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

public partial class NetworkEditorWindow : Window
{
    private NetworkEditorViewModel? _viewModel;

    public NetworkEditorWindow()
    {
        InitializeComponent();
    }

    public NetworkEditorWindow(NetworkConfiguration network) : this()
    {
        _viewModel = new NetworkEditorViewModel(network);
        DataContext = _viewModel;

        _viewModel.ProxyEnabled = network.Proxy is not null;
        _viewModel.UseProxy = network.Proxy is not null;

        ProxyTypeBox.ItemsSource = Enum.GetValues<ProxyKind>();
        NodeGeneral.IsSelected = true;
    }

    private void SelectPanel(string tag)
    {
        GeneralPanel.IsVisible = tag == "General";
        IdentityPanel.IsVisible = tag == "Identity";
        ServersPanel.IsVisible = tag == "Servers";
        ChannelsPanel.IsVisible = tag == "Channels";
        SaslPanel.IsVisible = tag == "Sasl";
        ConnectionPanel.IsVisible = tag == "Connection";
        OnConnectPanel.IsVisible = tag == "OnConnect";
        ProxyContentPanel.IsVisible = tag == "Proxy";
    }

    private void OnSectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SectionTree.SelectedItem is TreeViewItem node && node.Tag is string tag)
        {
            SelectPanel(tag);
        }
    }

    private void OnProxyChecked(object? sender, RoutedEventArgs e)
    {
        _viewModel!.ProxyEnabled = true;
        _viewModel.InitializeProxy();
    }

    private void OnProxyUnchecked(object? sender, RoutedEventArgs e)
    {
        _viewModel!.ProxyEnabled = false;
        _viewModel.InitializeProxy();
    }

    private async void OnEditServerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ServerConfiguration server })
        {
            var dialog = new ServerEditorDialog(server).WithTaskbarEntry(this);
            await dialog.ShowDialog(this);
            RefreshItem(_viewModel!.Servers, server);
            _viewModel.SelectedServer = server;
        }
    }

    private async void OnEditChannelClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChannelConfiguration channel })
        {
            var dialog = new ChannelEditorDialog(channel).WithTaskbarEntry(this);
            await dialog.ShowDialog(this);
            RefreshItem(_viewModel!.Channels, channel);
            _viewModel.SelectedChannel = channel;
        }
    }

    // The configuration objects are plain POCOs; re-inserting the item forces the list to redraw it.
    private static void RefreshItem<T>(System.Collections.ObjectModel.ObservableCollection<T> items, T item)
    {
        var index = items.IndexOf(item);
        if (index >= 0)
        {
            items.RemoveAt(index);
            items.Insert(index, item);
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
