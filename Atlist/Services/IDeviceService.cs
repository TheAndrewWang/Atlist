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

    // Save a device's settings (name, location, resting screen, reset hours, high priority) and send
    // them to it as config. Delivered = the device has them; Waiting = it's out of range and gets them
    // on its next connect; Failed = the write failed, and it's retried on the next connect.
    // Throws if the settings break Protocol.md's rules (a bug: the settings screen checks them first).
    Task<DeliveryStatus> UpdateDeviceAsync(Device device);

    // Sync clock: send the phone's time now. Delivered, Waiting (out of range) or Failed.
    Task<DeliveryStatus> SyncClockAsync(Device device);

    // Forget this device: stop connecting to it and delete what the app saved about it.
    // (Android's pairing stays until it's removed in Bluetooth settings; the app ignores it.)
    Task ForgetAsync(Device device);

    // Replace the device's whole schedule (PROPOSED protocol, docs/proposals/schedule-protocol.md).
    // Delivered; Waiting = out of range; Failed = write failed or the device doesn't support it yet.
    Task<DeliveryStatus> SyncScheduleAsync(Device device, IReadOnlyList<Reminder> reminders);

    // Devices in pair mode that aren't paired yet, as soon as each is found.
    IAsyncEnumerable<Device> ScanAsync(CancellationToken ct);
    // Pair a device that ScanAsync found, then keep it connected like the others.
    // Throws PairingFailedException if pairing doesn't finish (wrong passkey, cancelled, pair mode ended).
    Task PairAsync(Device device);
}
