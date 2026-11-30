namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// The "Connect your checklist devices" screen (step 6b).
// Design (Andrew): instructions + spinner + Cancel while scanning; devices appear as soon as
// they're found; Pair adds the device to the Devices list; a failure shows with Try again.
public partial class PairViewModel : ObservableObject
{
    // Long enough to walk to the device and hold its button for 3 seconds.
    private static readonly TimeSpan ScanLength = TimeSpan.FromSeconds(30);

    private readonly IDeviceService _deviceService;
    private CancellationTokenSource? _scanCts;

    public PairViewModel(IDeviceService deviceService) => _deviceService = deviceService;

    public ObservableCollection<PairCandidate> Found { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanStatus))]
    private bool _isScanning;

    // True while any device is pairing: Android shows one passkey dialog at a time.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand))]
    private bool _isPairing;

    // "Scanning nearby…" / "3 found"
    public string ScanStatus => IsScanning
        ? "Scanning nearby…"
        : Found.Count == 0 ? "No devices found" : $"{Found.Count} found";

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning)
            return;

        // Keep rows that are paired or mid-pairing; drop the rest so a fresh scan can find them again.
        foreach (var row in Found.Where(r => r.State is PairState.Ready or PairState.Failed).ToList())
            Found.Remove(row);

        _scanCts = new CancellationTokenSource(ScanLength);
        IsScanning = true;
        try
        {
            await foreach (var device in _deviceService.ScanAsync(_scanCts.Token))
            {
                if (Found.All(r => r.Device.Id != device.Id))
                    Found.Add(new PairCandidate(device)); // shows up right away
                OnPropertyChanged(nameof(ScanStatus));
            }
        }
        catch (OperationCanceledException) { } // Cancel, leaving the page, or the 30 s ran out
        finally
        {
            _scanCts.Dispose();
            _scanCts = null;
            IsScanning = false;
        }
    }

    // The Cancel button, and the page calls it when it disappears.
    [RelayCommand]
    public void CancelScan() => _scanCts?.Cancel();

    // After pairing: the device ignores presses until it gets a task (Protocol.md, "Before the
    // first rest"), so the paired row offers to open its Settings.
    [RelayCommand]
    private Task SetUpTaskAsync(PairCandidate row) =>
        Shell.Current.GoToAsync($"settings?id={Uri.EscapeDataString(row.Device.Id)}");

    private bool CanPair() => !IsPairing;

    [RelayCommand(CanExecute = nameof(CanPair))]
    private async Task PairAsync(PairCandidate row)
    {
        IsPairing = true;
        row.State = PairState.Pairing;
        row.Error = "";
        try
        {
            // Android shows its passkey dialog here; the caregiver types the 6 digits from the LCD.
            await _deviceService.PairAsync(row.Device);
            row.State = PairState.Paired; // the Devices page shows it when we go back
        }
        catch (PairingFailedException ex)
        {
            row.State = PairState.Failed;
            row.Error = ex.Message;
        }
        finally
        {
            IsPairing = false;
        }
    }
}
