using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CIrc.Core.Client;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public sealed class ChannelListEntryItem
{
    public required string Channel { get; init; }

    public int UserCount { get; init; }

    public string? Topic { get; init; }
}

public sealed partial class ChannelListViewModel : ObservableObject
{
    private readonly IrcHub _hub;
    private readonly List<ChannelListEntryItem> _all = new();
    private readonly List<ChannelListEntryItem> _pending = new();
    private string _searchText = string.Empty;

    public ChannelListViewModel(IrcHub hub, string networkName)
    {
        _hub = hub;
        NetworkName = networkName;
        JoinCommand = new AsyncRelayCommand<ChannelListEntryItem?>(JoinAsync);
    }

    public string NetworkName { get; }

    public ObservableCollection<ChannelListEntryItem> Entries { get; } = new();

    [ObservableProperty]
    private ChannelListEntryItem? _selectedEntry;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private int _totalCount;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public IAsyncRelayCommand<ChannelListEntryItem?> JoinCommand { get; }

    public void Reset()
    {
        _all.Clear();
        _pending.Clear();
        Entries.Clear();
        TotalCount = 0;
        IsLoading = true;
    }

    public void AddEntry(ChannelListEntryItem item)
    {
        _all.Add(item);
        TotalCount = _all.Count;

        if (Matches(item))
        {
            _pending.Add(item);
            if (_pending.Count >= 250)
            {
                Flush();
            }
        }
    }

    public void Finish()
    {
        Flush();

        // Re-sort the whole list so the final view is globally ordered by size descending.
        var sorted = Entries.OrderByDescending(static i => i.UserCount).ToList();
        Entries.Clear();
        foreach (var item in sorted)
        {
            Entries.Add(item);
        }

        IsLoading = false;
    }

    private void Flush()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        _pending.Sort(static (a, b) => b.UserCount.CompareTo(a.UserCount));
        foreach (var item in _pending)
        {
            Entries.Add(item);
        }

        _pending.Clear();
    }

    private bool Matches(ChannelListEntryItem item)
    {
        if (string.IsNullOrWhiteSpace(_searchText))
        {
            return true;
        }

        return item.Channel.Contains(_searchText, StringComparison.OrdinalIgnoreCase)
            || (item.Topic?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void ApplyFilter()
    {
        Flush();
        var filtered = _all.Where(Matches)
            .OrderByDescending(static i => i.UserCount)
            .ToList();
        Entries.Clear();
        foreach (var item in filtered)
        {
            Entries.Add(item);
        }
    }

    private async Task JoinAsync(ChannelListEntryItem? item)
    {
        var channel = item?.Channel ?? SelectedEntry?.Channel;
        if (string.IsNullOrEmpty(channel))
        {
            return;
        }

        var client = _hub.FindClient(NetworkName);
        if (client is not null)
        {
            await client.JoinAsync(channel);
        }
    }
}
