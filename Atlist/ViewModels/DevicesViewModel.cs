namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Models;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public partial class DevicesViewModel : ObservableObject
{
    private readonly IDeviceService _deviceService;

    [ObservableProperty]
    private string _connectedSummary = "";

    public ObservableCollection<Device> Devices { get; } = new();

    // Newest first, e.g. "10:42  Take Meds: pressed 2 times while away"
    public ObservableCollection<string> RecentActivity { get; } = new();

    [ObservableProperty]
    private bool _isBusy;

    public DevicesViewModel(IDeviceService deviceService)
    {
        _deviceService = deviceService;

        // These arrive on Bluetooth threads. Screen updates must happen on the main (UI) thread.
        _deviceService.StatusChanged += _ => MainThread.BeginInvokeOnMainThread(() => LoadDevicesCommand.Execute(null));
        _deviceService.Pressed += (id, presses, whileAway) => MainThread.BeginInvokeOnMainThread(() =>
            AddActivity($"{NameOf(id)}: pressed {presses} time{(presses == 1 ? "" : "s")}{(whileAway ? " while away" : "")}"));
        _deviceService.Restarted += id => MainThread.BeginInvokeOnMainThread(() =>
            AddActivity($"{NameOf(id)} restarted. Presses before the restart are unknown."));
    }

    private string NameOf(string id) => Devices.FirstOrDefault(d => d.Id == id)?.Name ?? id;

    private void AddActivity(string text)
    {
        RecentActivity.Insert(0, $"{DateTime.Now:h:mm tt}  {text}");
        if (RecentActivity.Count > 20)
            RecentActivity.RemoveAt(RecentActivity.Count - 1);
    }

    [RelayCommand]
    private async Task LoadDevicesAsync()
    {
        if (IsBusy)
            return;
        try
        {
            IsBusy = true;
            IReadOnlyList<Device> newDevices = await _deviceService.GetDevicesAsync();
            Devices.Clear();
            foreach (var device in newDevices)
            {
                Devices.Add(device);
            }
            var numOfConnectedDevices = Devices.Count(d => d.Status == DeviceStatus.Connected);
            ConnectedSummary = $"{numOfConnectedDevices} out of {Devices.Count} connected";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // "+" opens the Pair screen (step 6b). Paired devices show up here when we come back,
    // because OnAppearing reloads the list.
    [RelayCommand]
    private Task OpenPairAsync() => Shell.Current.GoToAsync("pair");

    // A card's "Send message": switch to the Send tab with this device picked.
    [RelayCommand]
    private Task OpenSendAsync(Device device) =>
        Shell.Current.GoToAsync($"//send?target={Uri.EscapeDataString(device.Id)}");

    // A card's Settings button. The id rides along in the route; the settings view model reads it.
    [RelayCommand]
    private Task OpenSettingsAsync(Device device) =>
        Shell.Current.GoToAsync($"settings?id={Uri.EscapeDataString(device.Id)}");
}
