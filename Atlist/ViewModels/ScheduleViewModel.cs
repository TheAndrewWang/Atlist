namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using Atlist.Models;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// One reminder row: "8:00 AM", "TAKE MEDS / With breakfast", "Take Meds · beep on".
public sealed class ReminderRow(Reminder reminder, string deviceName, bool synced)
{
    public Reminder Reminder { get; } = reminder;
    public string Time => new DateTime(1, 1, 1, Reminder.Hour, Reminder.Minute, 0).ToString("h:mm tt", CultureInfo.CurrentCulture);
    public string Lines => Reminder.Line2 == "" ? Reminder.Line1 : $"{Reminder.Line1} / {Reminder.Line2}";
    public string Detail => $"{deviceName} · {(Reminder.Beep ? "beep on" : "silent")}";
    public bool NotSynced { get; } = !synced;

    public static string DaysName(int days) => days switch
    {
        Reminder.EveryDay => "EVERY DAY",
        Reminder.Weekdays => "WEEKDAYS",
        Reminder.Weekends => "WEEKENDS",
        _ => string.Join(", ", Enumerable.Range(0, 7).Where(i => (days & (1 << i)) != 0)
                                         .Select(i => DayNames[i].ToUpperInvariant())),
    };

    public static readonly string[] DayNames = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
}

public sealed class ReminderGroup(string name, IEnumerable<ReminderRow> rows) : List<ReminderRow>(rows)
{
    public string Name { get; } = name;
}

// The Schedule tab (Design.pdf page 5): reminders grouped by which days they fire.
public partial class ScheduleViewModel : ObservableObject
{
    private readonly ScheduleService _schedule;
    private readonly IDeviceService _devices;

    public ScheduleViewModel(ScheduleService schedule, IDeviceService devices)
    {
        _schedule = schedule;
        _devices = devices;
        _schedule.Changed += () => MainThread.BeginInvokeOnMainThread(() => _ = ReloadAsync());
    }

    public ObservableCollection<ReminderGroup> Groups { get; } = new();

    [ObservableProperty]
    private string _subtitle = "Saved on each device";

    [ObservableProperty]
    private bool _isEmpty;

    public async Task ReloadAsync()
    {
        IReadOnlyList<Device> devices = await _devices.GetDevicesAsync();
        var names = devices.ToDictionary(d => d.Id, d => d.Name);

        // Reminders of forgotten devices aren't shown (ScheduleService drops them on Forget).
        var rows = _schedule.GetAll()
            .Where(r => names.ContainsKey(r.DeviceId))
            .Select(r => new ReminderRow(r, names[r.DeviceId], _schedule.IsSynced(r.DeviceId)))
            .ToList();

        Groups.Clear();
        // Every day first, then weekdays, weekends, then custom patterns.
        foreach (var g in rows.GroupBy(r => r.Reminder.Days)
                              .OrderBy(g => g.Key switch { Reminder.EveryDay => 0, Reminder.Weekdays => 1, Reminder.Weekends => 2, _ => 3 }))
            Groups.Add(new ReminderGroup(ReminderRow.DaysName(g.Key), g));

        IsEmpty = rows.Count == 0;
        Subtitle = rows.Any(r => r.NotSynced)
            ? "Saved on each device · some aren't synced yet"
            : "Saved on each device";
    }

    [RelayCommand]
    private Task AddAsync() => Shell.Current.GoToAsync("reminder");

    [RelayCommand]
    private Task EditAsync(ReminderRow row) =>
        Shell.Current.GoToAsync($"reminder?id={row.Reminder.Id}");

    [RelayCommand]
    private Task DeleteAsync(ReminderRow row) => _schedule.DeleteAsync(row.Reminder.Id);
}
