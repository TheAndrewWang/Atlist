namespace Atlist.Services;

using System.Diagnostics;
using System.Text.Json;
using Atlist.Models;

// One sent message to one device, as the History screen shows it.
public sealed class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Line1 { get; set; } = "";
    public string Line2 { get; set; } = "";
    public bool Beep { get; set; }
    public HoldMode Hold { get; set; }
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public DateTimeOffset SentAt { get; set; }
    public DeliveryStatus Status { get; set; }
}

// Message history and the offline queue (step 7.4).
// - Every send goes through here, so it's recorded (and saved in Preferences).
// - A message for an out-of-range device stays Waiting and is sent automatically when that
//   device connects again (IDeviceService.StatusChanged), oldest first.
// - Failed messages (refused, or the connection dropped mid-write) wait for Retry.
// Registered as a singleton and created at startup (App's constructor), so the queue drains
// even if the caregiver never opens Send or History.
public sealed class HistoryService
{
    private const string Key = "history";
    private const int MaxEntries = 200; // oldest delivered entries are dropped past this

    private readonly IDeviceService _devices;
    private readonly SemaphoreSlim _gate = new(1, 1); // one change at a time: sends, retries, reconnects
    private readonly List<HistoryEntry> _entries;

    // Something was added, delivered, retried or cancelled. Raised on any thread.
    public event Action? Changed;

    public HistoryService(IDeviceService devices)
    {
        _devices = devices;
        _entries = Load();
        _devices.StatusChanged += device =>
        {
            if (device.Status == DeviceStatus.Connected)
                _ = DeliverWaitingAsync(device);
        };
    }

    // Newest first.
    public IReadOnlyList<HistoryEntry> GetEntries()
    {
        lock (_entries)
            return _entries.OrderByDescending(e => e.SentAt).ToList();
    }

    public async Task<DeliveryStatus> SendAsync(string line1, string line2, bool beep, HoldMode hold, Device device)
    {
        var entry = new HistoryEntry
        {
            Line1 = line1, Line2 = line2, Beep = beep, Hold = hold,
            DeviceId = device.Id, DeviceName = device.Name,
        };
        await _gate.WaitAsync();
        try
        {
            await DeliverAsync(entry, device);
            lock (_entries)
            {
                _entries.Add(entry);
                Trim();
            }
            Save();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
        return entry.Status;
    }

    // Retry now: resend a Waiting or Failed message.
    public async Task RetryAsync(Guid id)
    {
        HistoryEntry? entry;
        lock (_entries) entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry is null || entry.Status == DeliveryStatus.Delivered)
            return;

        IReadOnlyList<Device> devices = await _devices.GetDevicesAsync();
        Device? device = devices.FirstOrDefault(d => d.Id == entry.DeviceId);
        if (device is null)
            return; // forgotten since; Cancel is the only option

        await _gate.WaitAsync();
        try
        {
            await DeliverAsync(entry, device);
            Save();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    // Cancel: drop a message that hasn't been delivered.
    public void Cancel(Guid id)
    {
        lock (_entries) _entries.RemoveAll(e => e.Id == id && e.Status != DeliveryStatus.Delivered);
        Save();
        Changed?.Invoke();
    }

    // A device was forgotten: its queued messages can never be delivered.
    public void CancelAllFor(string deviceId)
    {
        lock (_entries) _entries.RemoveAll(e => e.DeviceId == deviceId && e.Status != DeliveryStatus.Delivered);
        Save();
        Changed?.Invoke();
    }

    private async Task DeliverWaitingAsync(Device device)
    {
        List<HistoryEntry> waiting;
        lock (_entries)
            waiting = _entries.Where(e => e.DeviceId == device.Id && e.Status == DeliveryStatus.Waiting)
                              .OrderBy(e => e.SentAt).ToList();
        if (waiting.Count == 0)
            return;

        await _gate.WaitAsync();
        try
        {
            foreach (var entry in waiting)
            {
                bool stillQueued;
                lock (_entries) stillQueued = _entries.Contains(entry);
                if (!stillQueued || entry.Status != DeliveryStatus.Waiting)
                    continue; // cancelled or retried while we waited for the gate
                await DeliverAsync(entry, device);
                if (entry.Status == DeliveryStatus.Waiting)
                    break; // dropped out of range again; the next connect continues
            }
            Save();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[History] delivering to {device.Id}: {ex.Message}");
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    // Sends one entry and records the result. SentAt is when the device got it (or the last try).
    private async Task DeliverAsync(HistoryEntry entry, Device device)
    {
        var message = new Message
        {
            Line1 = entry.Line1, Line2 = entry.Line2, Beep = entry.Beep, Hold = entry.Hold,
            TargetIds = new List<string> { device.Id },
        };
        await _devices.SendAsync(message, device);
        entry.Status = message.DeliveryStatus;
        entry.SentAt = message.SentAt;
        entry.DeviceName = device.Name; // pick up a rename
    }

    // Keep the newest MaxEntries, but never drop an undelivered message.
    private void Trim()
    {
        int extra = _entries.Count - MaxEntries;
        if (extra <= 0)
            return;
        var oldDelivered = _entries.Where(e => e.Status == DeliveryStatus.Delivered)
                                   .OrderBy(e => e.SentAt).Take(extra).ToHashSet();
        _entries.RemoveAll(oldDelivered.Contains);
    }

    private static List<HistoryEntry> Load()
    {
        string json = Preferences.Default.Get(Key, "");
        if (json == "")
            return new();
        try
        {
            return JsonSerializer.Deserialize<List<HistoryEntry>>(json) ?? new();
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[History] saved history unreadable: {ex.Message}");
            return new();
        }
    }

    private void Save()
    {
        string json;
        lock (_entries) json = JsonSerializer.Serialize(_entries);
        Preferences.Default.Set(Key, json);
    }
}
