namespace Atlist.Services;

using Atlist.Models;

public interface IDeviceService {
    Task<IReadOnlyList<Device>> GetDevicesAsync();
    Task SendAsync(Message message, Device device);

    // device id, number of NEW presses, true if they happened while the app wasn't connected
    event Action<string, int, bool>? Pressed;

    // A device connected or went out of range. Reload the list to show it.
    event Action<Device>? StatusChanged;

    // A device's press count went down: it restarted, and presses before the restart are unknown.
    event Action<string>? Restarted; // device id

    // Connect to paired devices and keep them connected (app opened or resumed).
    Task StartAsync();
    // Disconnect everything (app went to the background).
    Task StopAsync();

    // Devices in pair mode that aren't paired yet, as soon as each is found.
    IAsyncEnumerable<Device> ScanAsync(CancellationToken ct);
    // Pair a device that ScanAsync found, then keep it connected like the others.
    // Throws PairingFailedException if pairing doesn't finish (wrong passkey, cancelled, pair mode ended).
    Task PairAsync(Device device);
}
