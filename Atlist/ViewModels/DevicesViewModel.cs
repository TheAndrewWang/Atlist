namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Models;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public partial class DevicesViewModel : ObservableObject
{
    private readonly IDeviceService _deviceService;
    private CancellationTokenSource? _scanCts;

    [ObservableProperty]
    private string _connectedSummary = "";

    public ObservableCollection<Device> Devices { get; } = new();
    public ObservableCollection<Device> NearbyDevices { get; } = new();

    // Newest first, e.g. "10:42  Take Meds: pressed 2 times while away"
    public ObservableCollection<string> RecentActivity { get; } = new();

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isScanning;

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

    [RelayCommand]
    private async Task ScanDevicesAsync()
    {
        if (IsScanning)
            return;
        try
        {
            _scanCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            IsScanning = true;
            NearbyDevices.Clear();
            await foreach (var device in _deviceService.ScanAsync(_scanCts.Token))
            {
                NearbyDevices.Add(device);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsScanning = false;
            _scanCts?.Dispose();
        }
    }

    [RelayCommand]
    private async Task PairDeviceAsync(Device device)
    {
        try
        {
            await _deviceService.PairAsync(device);
        }
        catch (NotSupportedException ex)
        {
            AddActivity(ex.Message); // real BLE until step 6b: pair in Android settings
            return;
        }
        NearbyDevices.Remove(device);
        await LoadDevicesAsync();
    }
}
