namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Models;
using Atlist.Protocol;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// IQueryAttributable: other screens open Send with values in the route.
//   //send?target=Checklist-3F2A   from a Devices card's "Send message"
//   ".." with line1/line2           back from Quick messages
public partial class SendViewModel : ObservableObject, IQueryAttributable
{
    private readonly IDeviceService _deviceService;
    private readonly HistoryService _history;
    private string? _pendingTargetId; // applied when the chips (re)load

    public SendViewModel(IDeviceService deviceService, HistoryService history)
    {
        _deviceService = deviceService;
        _history = history;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("target", out var target) && target is string id)
        {
            _pendingTargetId = id;
            var chip = Targets.FirstOrDefault(t => t.Device?.Id == id);
            if (chip is not null)
                SelectTarget(chip);
        }
        if (query.TryGetValue("line1", out var l1) && l1 is string line1)
            Line1 = line1;
        if (query.TryGetValue("line2", out var l2) && l2 is string line2)
            Line2 = line2;
        // So they aren't applied again on the next visit. Shell can pass a read-only dictionary.
        try { query.Clear(); } catch (NotSupportedException) { }
    }

    [RelayCommand]
    private Task OpenQuickMessagesAsync() => Shell.Current.GoToAsync("quick");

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
    public string Line1Counter => $"{Line1.Length} / {ProtocolRules.MaxTextLength}";
    public string Line2Counter => $"{Line2.Length} / {ProtocolRules.MaxTextLength}";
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

    // The rules live in Atlist.Core so the encoder uses the exact same check.
    private static string Validate(string text) => ProtocolRules.CheckText(text);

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

        // A device asked for by another screen wins; then the caregiver's last choice; then the first chip.
        TargetChip? wanted = _pendingTargetId is null ? null : Targets.FirstOrDefault(t => t.Device?.Id == _pendingTargetId);
        _pendingTargetId = null;
        SelectTarget(wanted ?? Targets.FirstOrDefault(t => t.Name == previousName) ?? Targets[0]);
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

        // One history entry per device, because each one gets its own delivery status.
        // Out-of-range ones stay Waiting and go out automatically when the device reconnects.
        int waiting = 0, failed = 0;
        foreach (var device in devices)
        {
            DeliveryStatus status = await _history.SendAsync(Line1, Line2, Beep, Hold, device);
            if (status == DeliveryStatus.Waiting)
                waiting++;
            else if (status == DeliveryStatus.Failed)
                failed++;
        }

        StatusMessage = $"Sent to {SelectedTarget.Name}."
            + (waiting > 0 ? $" {waiting} out of range: it will deliver when back in range." : "")
            + (failed > 0 ? $" {failed} failed. Retry it from History." : "");
    }
}
