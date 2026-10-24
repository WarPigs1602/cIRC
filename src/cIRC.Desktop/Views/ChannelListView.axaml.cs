using Avalonia.Controls;
using Avalonia.Input;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

public partial class ChannelListView : UserControl
{
    public ChannelListView()
    {
        InitializeComponent();

        if (ChannelList is not null)
        {
            ChannelList.DoubleTapped += OnListDoubleTapped;
        }
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ChannelListViewModel vm
            && sender is ListBox { SelectedItem: ChannelListEntryItem item })
        {
            vm.JoinCommand.Execute(item);
        }
    }
}
