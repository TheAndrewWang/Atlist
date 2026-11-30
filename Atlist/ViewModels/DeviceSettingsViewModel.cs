namespace Atlist.ViewModels;

using Atlist.Models;
using Atlist.Protocol;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// The Device settings screen (Design.pdf page 6), basic version for step 7.1:
// name, location, resting screen, reset cycle and high priority, then Save.
// Test screen, Sync clock, Forget this device and Backlight come later.
//
// IQueryAttributable: Shell calls ApplyQueryAttributes with the "?id=..." from the route,
// so the screen knows which device to show.
public partial class DeviceSettingsViewModel : ObservableObject, IQueryAttributable
{
    private readonly IDeviceService _deviceService;
    private Device? _device; // the device as the service has it; edited values stay here until Save

    public DeviceSettingsViewModel(IDeviceService deviceService) => _deviceService = deviceService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameCounter))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = "";

    [ObservableProperty]
    private string _location = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestLine1Counter))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _restLine1 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestLine2Counter))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _restLine2 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResetText))]
    [NotifyCanExecuteChangedFor(nameof(DecreaseResetCommand), nameof(IncreaseResetCommand))]
    private int _resetHours = 24;

    [ObservableProperty]
    private bool _highPriority;

    // "" = no error, same as the Send screen.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    private string _nameError = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestLine1Error))]
    private string _restLine1Error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestLine2Error))]
    private string _restLine2Error = "";

    [ObservableProperty]
    private string _statusMessage = "";

    public string NameCounter => $"{Name.Length} / {ProtocolRules.MaxTextLength}";
    public string RestLine1Counter => $"{RestLine1.Length} / {ProtocolRules.MaxTextLength}";
    public string RestLine2Counter => $"{RestLine2.Length} / {ProtocolRules.MaxTextLength}";
    public string ResetText => $"{ResetHours} h";
    public bool HasNameError => NameError != "";
    public bool HasRestLine1Error => RestLine1Error != "";
    public bool HasRestLine2Error => RestLine2Error != "";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var id) && id is string deviceId)
            _ = LoadAsync(deviceId);
    }

    private async Task LoadAsync(string id)
    {
        IReadOnlyList<Device> devices = await _deviceService.GetDevicesAsync();
        _device = devices.FirstOrDefault(d => d.Id == id);
        if (_device is null)
        {
            StatusMessage = "This device isn't paired any more.";
            return;
        }
        Name = _device.Name;
        Location = _device.Location;
        RestLine1 = _device.RestLine1;
        RestLine2 = _device.RestLine2;
        ResetHours = Math.Clamp(_device.ResetHours, ProtocolRules.MinResetHours, ProtocolRules.MaxResetHours);
        HighPriority = _device.HighPriority;
        StatusMessage = "";
        IsLoaded = true;
    }

    // Checked as the caregiver types, with the same rules the encoder uses.
    partial void OnNameChanged(string value)
    {
        NameError = value.Trim().Length == 0 ? "Give the device a name." : ProtocolRules.CheckText(value);
        StatusMessage = "";
    }

    partial void OnRestLine1Changed(string value)
    {
        RestLine1Error = ProtocolRules.CheckText(value);
        StatusMessage = "";
    }

    partial void OnRestLine2Changed(string value)
    {
        RestLine2Error = ProtocolRules.CheckText(value);
        StatusMessage = "";
    }

    private bool CanDecreaseReset() => ResetHours > ProtocolRules.MinResetHours;
    private bool CanIncreaseReset() => ResetHours < ProtocolRules.MaxResetHours;

    [RelayCommand(CanExecute = nameof(CanDecreaseReset))]
    private void DecreaseReset() => ResetHours--;

    [RelayCommand(CanExecute = nameof(CanIncreaseReset))]
    private void IncreaseReset() => ResetHours++;

    private bool CanSave() => IsLoaded && !HasNameError && !HasRestLine1Error && !HasRestLine2Error;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (_device is null)
            return;

        // A new Device with the edited values: the service copies them onto its own.
        var edited = new Device
        {
            Id = _device.Id,
            Name = Name.Trim(),
            Location = Location.Trim(),
            RestLine1 = RestLine1,
            RestLine2 = RestLine2,
            ResetHours = ResetHours,
            HighPriority = HighPriority,
        };

        DeliveryStatus result = await _deviceService.UpdateDeviceAsync(edited);
        StatusMessage = result switch
        {
            DeliveryStatus.Delivered => "Saved and sent to the device.",
            DeliveryStatus.Waiting => "Saved. The device will update when it's back in range.",
            _ => "Saved, but the device didn't accept it. It will try again when it reconnects.",
        };
    }
}
