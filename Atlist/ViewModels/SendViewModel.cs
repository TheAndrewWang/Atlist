namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Models;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public partial class SendViewModel : ObservableObject
{
    public const int MaxLineLength = 16; // LCD width, from Protocol.md

    private readonly IDeviceService _deviceService;

    public SendViewModel(IDeviceService deviceService)
    {
        _deviceService = deviceService;
    }

    // The chips: one per device, then "All devices".
    public ObservableCollection<TargetChip> Targets { get; } = new();

    // [NotifyPropertyChangedFor] re-reads the computed properties when the line changes.
    // [NotifyCanExecuteChangedFor] re-checks whether Send should be enabled.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line1Counter))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _line1 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line2Counter))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _line2 = "";

    // "" means no error. Set by Validate() every time the line changes.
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
    [NotifyPropertyChangedFor(nameof(SendButtonText))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private TargetChip? _selectedTarget;

    [ObservableProperty]
    private string _statusMessage = "";

    // Computed properties: no field, worked out from the state above.
    public string Line1Counter => $"{Line1.Length} / {MaxLineLength}";
    public string Line2Counter => $"{Line2.Length} / {MaxLineLength}";
    public bool HasLine1Error => Line1Error != "";
    public bool HasLine2Error => Line2Error != "";
    public string SendButtonText => SelectedTarget is null ? "Send" : $"Send to {SelectedTarget.Name}";

    // The toolkit calls these partial methods after Line1 / Line2 change (as the caregiver types).
    partial void OnLine1Changed(string value)
    {
        Line1Error = Validate(value);
        StatusMessage = "";
    }

    partial void OnLine2Changed(string value)
    {
        Line2Error = Validate(value);
        StatusMessage = "";
    }

    // Protocol.md: printable ASCII (32-126) only, and never "|". Length is blocked by MaxLength in the XAML.
    private static string Validate(string text)
    {
        foreach (char c in text)
        {
            if (c == '|')
                return "\"|\" isn't allowed.";
            if (c < 32 || c > 126)
                return "Only letters, numbers and basic punctuation. No emoji or accents.";
        }
        return "";
    }

    [RelayCommand]
    private async Task LoadTargetsAsync()
    {
        string? previousName = SelectedTarget?.Name;
        IReadOnlyList<Device> devices = await _deviceService.GetDevicesAsync();

        Targets.Clear();
        foreach (var device in devices)
        {
            Targets.Add(new TargetChip(device.Name, device));
        }
        Targets.Add(new TargetChip("All devices", null));

        // Keep the caregiver's choice when coming back to the tab; otherwise pick the first chip.
        SelectTarget(Targets.FirstOrDefault(t => t.Name == previousName) ?? Targets[0]);
    }

    [RelayCommand]
    private void SelectTarget(TargetChip chip)
    {
        foreach (var t in Targets)
        {
            t.IsSelected = t == chip;
        }
        SelectedTarget = chip;
    }

    [RelayCommand]
    private void SelectHold(HoldMode hold) => Hold = hold;

    private bool CanSend() =>
        SelectedTarget is not null
        && !HasLine1Error && !HasLine2Error
        && (Line1 != "" || Line2 != "");

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (SelectedTarget is null)
            return;

        // "All devices" (Device == null) sends to every device chip.
        List<Device> devices = SelectedTarget.Device is { } one
            ? new List<Device> { one }
            : Targets.Where(t => t.Device is not null).Select(t => t.Device!).ToList();

        // One Message per device, because each one gets its own delivery status.
        int waiting = 0;
        foreach (var device in devices)
        {
            var message = new Message
            {
                Line1 = Line1,
                Line2 = Line2,
                Beep = Beep,
                Hold = Hold,
                TargetIds = new List<string> { device.Id },
            };
            await _deviceService.SendAsync(message, device);
            if (message.DeliveryStatus == DeliveryStatus.Waiting)
                waiting++;
        }

        StatusMessage = waiting == 0
            ? $"Sent to {SelectedTarget.Name}"
            : $"Sent to {SelectedTarget.Name}. {waiting} out of range, waiting to deliver.";
    }
}
