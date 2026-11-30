namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Models;
using Atlist.Protocol;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// A day toggle: Mon ... Sun.
public partial class DayChip(int index) : ObservableObject
{
    public int Index { get; } = index;
    public string Name { get; } = ReminderRow.DayNames[index];

    [ObservableProperty]
    private bool _isSelected = true;
}

// Add or edit one reminder ("reminder" or "reminder?id=...").
public partial class ReminderEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly ScheduleService _schedule;
    private readonly IDeviceService _devices;
    private Guid? _editingId;

    public ReminderEditViewModel(ScheduleService schedule, IDeviceService devices)
    {
        _schedule = schedule;
        _devices = devices;
        for (int i = 0; i < 7; i++)
        {
            var chip = new DayChip(i);
            chip.PropertyChanged += (_, _) => SaveCommand.NotifyCanExecuteChanged();
            Days.Add(chip);
        }
    }

    public ObservableCollection<TargetChip> Targets { get; } = new();
    public ObservableCollection<DayChip> Days { get; } = new();

    [ObservableProperty]
    private string _title = "New reminder";

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private TargetChip? _selectedTarget;

    [ObservableProperty]
    private TimeSpan _time = new(8, 0, 0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line1Counter))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _line1 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line2Counter))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _line2 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLine1Error))]
    private string _line1Error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLine2Error))]
    private string _line2Error = "";

    [ObservableProperty]
    private HoldMode _hold = HoldMode.UntilPressed;

    [ObservableProperty]
    private bool _beep = true;

    [ObservableProperty]
    private string _statusMessage = "";

    public string Line1Counter => $"{Line1.Length} / {ProtocolRules.MaxTextLength}";
    public string Line2Counter => $"{Line2.Length} / {ProtocolRules.MaxTextLength}";
    public bool HasLine1Error => Line1Error != "";
    public bool HasLine2Error => Line2Error != "";

    partial void OnLine1Changed(string value) => Line1Error = ProtocolRules.CheckText(value);
    partial void OnLine2Changed(string value) => Line2Error = ProtocolRules.CheckText(value);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        Guid? id = query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var g) ? g : null;
        _ = LoadAsync(id);
    }

    private async Task LoadAsync(Guid? id)
    {
        IReadOnlyList<Device> devices = await _devices.GetDevicesAsync();
        Targets.Clear();
        foreach (var d in devices)
            Targets.Add(new TargetChip(d.Name, d));

        Reminder? r = id is { } rid ? _schedule.Get(rid) : null;
        if (r is not null)
        {
            _editingId = r.Id;
            IsEditing = true;
            Title = "Edit reminder";
            Time = new TimeSpan(r.Hour, r.Minute, 0);
            Line1 = r.Line1;
            Line2 = r.Line2;
            Hold = r.Hold;
            Beep = r.Beep;
            foreach (var day in Days)
                day.IsSelected = (r.Days & (1 << day.Index)) != 0;
            SelectTarget(Targets.FirstOrDefault(t => t.Device?.Id == r.DeviceId) ?? Targets.FirstOrDefault());
        }
        else
        {
            SelectTarget(Targets.FirstOrDefault());
        }
    }

    [RelayCommand]
    private void SelectTarget(TargetChip? chip)
    {
        foreach (var t in Targets)
            t.IsSelected = t == chip;
        SelectedTarget = chip;
    }

    [RelayCommand]
    private void ToggleDay(DayChip day) => day.IsSelected = !day.IsSelected;

    [RelayCommand]
    private void SetDays(string preset)
    {
        int mask = preset switch
        {
            "weekdays" => Reminder.Weekdays,
            "weekends" => Reminder.Weekends,
            _ => Reminder.EveryDay,
        };
        foreach (var day in Days)
            day.IsSelected = (mask & (1 << day.Index)) != 0;
    }

    [RelayCommand]
    private void SelectHold(HoldMode hold) => Hold = hold;

    private int DaysMask() => Days.Where(d => d.IsSelected).Sum(d => 1 << d.Index);

    private bool CanSave() =>
        SelectedTarget?.Device is not null
        && DaysMask() != 0
        && !HasLine1Error && !HasLine2Error
        && (Line1 != "" || Line2 != "");

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        Device device = SelectedTarget!.Device!;
        bool movingOrNew = _editingId is null || _schedule.Get(_editingId.Value)?.DeviceId != device.Id;
        if (movingOrNew && _schedule.CountFor(device.Id) >= ProtocolRules.MaxReminders)
        {
            StatusMessage = $"{device.Name} already has {ProtocolRules.MaxReminders} reminders, the most a device can hold.";
            return;
        }

        var reminder = new Reminder
        {
            Id = _editingId ?? Guid.NewGuid(),
            DeviceId = device.Id,
            Hour = Time.Hours,
            Minute = Time.Minutes,
            Days = DaysMask(),
            Line1 = Line1,
            Line2 = Line2,
            Beep = Beep,
            Hold = Hold,
        };
        await _schedule.SaveAsync(reminder);
        await Shell.Current.GoToAsync("..");
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is { } id)
            await _schedule.DeleteAsync(id);
        await Shell.Current.GoToAsync("..");
    }
}
