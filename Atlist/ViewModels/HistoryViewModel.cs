namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using Atlist.Models;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public enum HistoryFilter { All, Delivered, Waiting }

// One row on the History screen: an entry plus the text worked out from it.
public sealed class HistoryRow(HistoryEntry entry)
{
    public HistoryEntry Entry { get; } = entry;
    public string Lines => Entry.Line2 == "" ? Entry.Line1 : $"{Entry.Line1} / {Entry.Line2}";
    public string Time => Entry.SentAt.ToLocalTime().ToString("h:mm tt", CultureInfo.CurrentCulture);
    public string To => $"To {Entry.DeviceName}";
    public bool IsDelivered => Entry.Status == DeliveryStatus.Delivered;
    public bool IsPending => !IsDelivered; // Waiting or Failed: show Retry now / Cancel
    public string StatusText => Entry.Status switch
    {
        DeliveryStatus.Delivered => "Delivered",
        DeliveryStatus.Waiting => $"Waiting for {Entry.DeviceName}, out of range",
        _ => $"Didn't deliver to {Entry.DeviceName}",
    };
}

// A day heading (TODAY, YESTERDAY, NOV 28) and its rows, for a grouped CollectionView.
public sealed class HistoryDay(string name, IEnumerable<HistoryRow> rows) : List<HistoryRow>(rows)
{
    public string Name { get; } = name;
}

// Message history (Design.pdf page 7): All / Delivered / Waiting, Retry now and Cancel.
// Singleton like DevicesViewModel: it listens to HistoryService.Changed for the whole session.
public partial class HistoryViewModel : ObservableObject
{
    private readonly HistoryService _history;

    public HistoryViewModel(HistoryService history)
    {
        _history = history;
        // Changed can come from a Bluetooth thread (a device reconnected and the queue drained).
        _history.Changed += () => MainThread.BeginInvokeOnMainThread(Reload);
    }

    public ObservableCollection<HistoryDay> Days { get; } = new();

    [ObservableProperty]
    private HistoryFilter _filter = HistoryFilter.All;

    [ObservableProperty]
    private bool _isEmpty;

    partial void OnFilterChanged(HistoryFilter value) => Reload();

    [RelayCommand]
    private void SelectFilter(HistoryFilter filter) => Filter = filter;

    public void Reload()
    {
        IEnumerable<HistoryEntry> entries = _history.GetEntries(); // newest first
        entries = Filter switch
        {
            HistoryFilter.Delivered => entries.Where(e => e.Status == DeliveryStatus.Delivered),
            HistoryFilter.Waiting => entries.Where(e => e.Status != DeliveryStatus.Delivered),
            _ => entries,
        };

        Days.Clear();
        foreach (var day in entries.GroupBy(e => e.SentAt.ToLocalTime().Date))
            Days.Add(new HistoryDay(DayName(day.Key), day.Select(e => new HistoryRow(e))));
        IsEmpty = Days.Count == 0;
    }

    private static string DayName(DateTime day)
    {
        DateTime today = DateTime.Today;
        if (day == today) return "TODAY";
        if (day == today.AddDays(-1)) return "YESTERDAY";
        return day.ToString("MMM d", CultureInfo.CurrentCulture).ToUpperInvariant();
    }

    [RelayCommand]
    private Task RetryAsync(HistoryRow row) => _history.RetryAsync(row.Entry.Id);

    [RelayCommand]
    private void Cancel(HistoryRow row) => _history.Cancel(row.Entry.Id);
}
