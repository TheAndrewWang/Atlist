namespace Atlist.Services;

using System.Diagnostics;
using System.Text.Json;
using Atlist.Models;

// The schedule (step 7.5), built against docs/proposals/schedule-protocol.md (NOT agreed yet).
// - Keeps every device's reminders in Preferences ("schedule").
// - After a change, sends that device's whole schedule. If that doesn't work (out of range, or
//   the server doesn't have the schedule characteristic yet), the device is marked not synced
//   ("scheduleUnsynced") and sent again when it next connects.
// Singleton, created at startup in App like HistoryService.
public sealed class ScheduleService
{
    private const string Key = "schedule";
    private const string UnsyncedKey = "scheduleUnsynced";

    private readonly IDeviceService _devices;
    private readonly List<Reminder> _reminders;
    private readonly HashSet<string> _unsynced;
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Reminders or sync state changed. Raised on any thread.
    public event Action? Changed;

    public ScheduleService(IDeviceService devices)
    {
        _devices = devices;
        _reminders = Load<List<Reminder>>(Key) ?? new();
        _unsynced = Load<HashSet<string>>(UnsyncedKey) ?? new();
        _devices.StatusChanged += device =>
        {
            if (device.Status == DeviceStatus.Connected && !IsSynced(device.Id))
                _ = SyncAsync(device.Id);
        };
    }

    public IReadOnlyList<Reminder> GetAll()
    {
        lock (_reminders)
            return _reminders.OrderBy(r => r.Hour).ThenBy(r => r.Minute).ToList();
    }

    public Reminder? Get(Guid id)
    {
        lock (_reminders) return _reminders.FirstOrDefault(r => r.Id == id);
    }

    public int CountFor(string deviceId)
    {
        lock (_reminders) return _reminders.Count(r => r.DeviceId == deviceId);
    }

    public bool IsSynced(string deviceId)
    {
        lock (_unsynced) return !_unsynced.Contains(deviceId);
    }

    // Add or replace a reminder, then sync the device(s) it affects.
    public async Task SaveAsync(Reminder reminder)
    {
        string? oldDevice;
        lock (_reminders)
        {
            var old = _reminders.FirstOrDefault(r => r.Id == reminder.Id);
            oldDevice = old?.DeviceId;
            if (old is not null)
                _reminders.Remove(old);
            _reminders.Add(reminder);
        }
        Persist();
        Changed?.Invoke();

        await SyncAsync(reminder.DeviceId);
        if (oldDevice is not null && oldDevice != reminder.DeviceId)
            await SyncAsync(oldDevice); // moved to another device: the old one loses it
    }

    public async Task DeleteAsync(Guid id)
    {
        string? deviceId;
        lock (_reminders)
        {
            var old = _reminders.FirstOrDefault(r => r.Id == id);
            deviceId = old?.DeviceId;
            if (old is not null)
                _reminders.Remove(old);
        }
        if (deviceId is null)
            return;
        Persist();
        Changed?.Invoke();
        await SyncAsync(deviceId);
    }

    // A device was forgotten: drop its reminders without syncing.
    public void RemoveAllFor(string deviceId)
    {
        lock (_reminders) _reminders.RemoveAll(r => r.DeviceId == deviceId);
        lock (_unsynced) _unsynced.Remove(deviceId);
        Persist();
        Changed?.Invoke();
    }

    private async Task SyncAsync(string deviceId)
    {
        await _gate.WaitAsync();
        try
        {
            IReadOnlyList<Device> devices = await _devices.GetDevicesAsync();
            Device? device = devices.FirstOrDefault(d => d.Id == deviceId);
            if (device is null)
                return;

            List<Reminder> mine;
            lock (_reminders)
                mine = _reminders.Where(r => r.DeviceId == deviceId).OrderBy(r => r.Hour).ThenBy(r => r.Minute).ToList();

            DeliveryStatus result = await _devices.SyncScheduleAsync(device, mine);
            lock (_unsynced)
            {
                if (result == DeliveryStatus.Delivered)
                    _unsynced.Remove(deviceId);
                else
                    _unsynced.Add(deviceId);
            }
            Persist();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Schedule] sync {deviceId}: {ex.Message}");
            lock (_unsynced) _unsynced.Add(deviceId);
            Persist();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    private static T? Load<T>(string key) where T : class
    {
        string json = Preferences.Default.Get(key, "");
        if (json == "")
            return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[Schedule] {key} unreadable: {ex.Message}");
            return null;
        }
    }

    private void Persist()
    {
        string reminders, unsynced;
        lock (_reminders) reminders = JsonSerializer.Serialize(_reminders);
        lock (_unsynced) unsynced = JsonSerializer.Serialize(_unsynced);
        Preferences.Default.Set(Key, reminders);
        Preferences.Default.Set(UnsyncedKey, unsynced);
    }
}
