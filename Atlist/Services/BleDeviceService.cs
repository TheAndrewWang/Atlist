namespace Atlist.Services;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Atlist.Models;
using Atlist.Protocol;
using Plugin.BLE;
using Plugin.BLE.Abstractions;
using Plugin.BLE.Abstractions.Contracts;
using Plugin.BLE.Abstractions.EventArgs;

// The real IDeviceService: talks to the BLE server on each UNO Q (Kevin's ble_server.py).
// Design (Andrew): stay connected to every paired device that's nearby, only while the app is open.
// On each (re)connect: send the clock, read the press count and report what was missed.
public sealed class BleDeviceService : IDeviceService
{
    // UUIDs and the name prefix come from docs/Protocol.md.
    private const string NamePrefix = "Checklist-";
    private static readonly Guid ServiceUuid = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720000");
    private static readonly Guid MessageUuid = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720001");
    private static readonly Guid PressUuid   = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720002");
    private static readonly Guid ClockUuid   = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720003");
    private static readonly Guid ConfigUuid  = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720004");
    // PROPOSED, not agreed yet (docs/proposals/schedule-protocol.md). Optional: older servers lack it.
    private static readonly Guid ScheduleUuid = Guid.Parse("101ef69f-fe23-4d35-8a19-caa905720005");

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PairModeLength = TimeSpan.FromMinutes(2); // Protocol.md, Pairing

    // Everything the service knows about one paired device.
    private sealed class Link
    {
        public required Device Device;          // what the screens see
        public required IDevice Ble;            // Plugin.BLE's handle for the radio connection
        public ICharacteristic? Message;
        public ICharacteristic? Press;
        public ICharacteristic? Config;
        public ICharacteristic? Clock;
        public ICharacteristic? Schedule;       // null if the server doesn't have it (yet)
        public CancellationTokenSource? Loop;   // cancels this device's KeepConnectedAsync (Forget, Stop)
        public bool ConfigPending;              // settings saved but not on the device yet
        public EventHandler<CharacteristicUpdatedEventArgs>? PressHandler;
        public TaskCompletionSource? Lost;      // completes when the connection drops
        public int? LastCount;                  // last press count seen; null = none yet since launch
    }

    private readonly IBluetoothLE _ble = CrossBluetoothLE.Current;
    private readonly IAdapter _adapter = CrossBluetoothLE.Current.Adapter;
    private readonly Dictionary<string, Link> _links = new(); // key: Device.Id ("Checklist-3F2A")
    private readonly Dictionary<string, IDevice> _found = new(); // seen by ScanAsync, not paired yet
    private CancellationTokenSource? _running;

    public event Action<string, int, bool>? Pressed;
    public event Action<Device>? StatusChanged;
    public event Action<string>? Restarted;

    public BleDeviceService()
    {
        // Plugin.BLE's own log lines (scan started, failed, timed out...) go to logcat, tagged [Plugin.BLE].
        Plugin.BLE.Abstractions.Trace.TraceImplementation = (format, args) =>
            Debug.WriteLine("[Plugin.BLE] " + (args.Length == 0 ? format : string.Format(format, args)));

        // Plugin.BLE stops every scan after ScanTimeout (10 s by default). Make it longer than any caller's
        // token, so the caller's cancellation (the Pair screen's 30 s) decides when a scan ends.
        _adapter.ScanTimeout = (int)TimeSpan.FromMinutes(5).TotalMilliseconds;

        // Both mean "the connection is gone": Lost = unexpected (out of range), Disconnected = we asked.
        _adapter.DeviceConnectionLost += (_, e) => OnDisconnected(e.Device);
        _adapter.DeviceDisconnected += (_, e) => OnDisconnected(e.Device);
    }

    public Task<IReadOnlyList<Device>> GetDevicesAsync()
    {
        lock (_links)
            return Task.FromResult<IReadOnlyList<Device>>(_links.Values.Select(l => l.Device).ToList());
    }

    // ---------- keeping connections ----------

    public Task StartAsync()
    {
        if (_running is not null)
            return Task.CompletedTask; // already running
        _running = new CancellationTokenSource();

        // Devices the phone has paired with (in Android settings for now; the Pair screen in 6b).
        foreach (IDevice ble in _adapter.GetSystemConnectedOrPairedDevices())
        {
            string? name = ble.Name;
            if (name is null || !name.StartsWith(NamePrefix))
                continue;
            if (Forgotten().Contains(name))
                continue; // the caregiver chose Forget; still paired in Android until removed there

            AddLink(name, ble, _running.Token);
        }
        return Task.CompletedTask;
    }

    // Remember a paired device and start keeping it connected.
    private void AddLink(string name, IDevice ble, CancellationToken ct)
    {
        Link link;
        lock (_links)
        {
            if (!_links.TryGetValue(name, out link!))
            {
                var device = new Device { Id = name, Status = DeviceStatus.OutOfRange };
                link = new Link { Device = device, Ble = ble };
                Load(link); // the caregiver's settings and the last press count, if saved before
                _links[name] = link;
            }
            link.Ble = ble;
        }
        StatusChanged?.Invoke(link.Device);

        // One background loop per device. Not awaited: they run side by side until StopAsync or Forget.
        link.Loop?.Cancel();
        link.Loop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = KeepConnectedAsync(link, link.Loop.Token);
    }

    public async Task StopAsync()
    {
        _running?.Cancel();
        _running = null;

        List<Link> links;
        lock (_links) links = _links.Values.ToList();
        foreach (var link in links)
        {
            try { await _adapter.DisconnectDeviceAsync(link.Ble); }
            catch (Exception ex) { Debug.WriteLine($"[BLE] disconnect {link.Device.Id}: {ex.Message}"); }
        }
    }

    // Connect, wait until the connection drops, wait a bit, try again. Forever, until cancelled.
    private async Task KeepConnectedAsync(Link link, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
                attempt.CancelAfter(ConnectTimeout); // out of range: give up this try after 15 s
                await _adapter.ConnectToDeviceAsync(link.Ble, new ConnectParameters(forceBleTransport: true), attempt.Token);

                link.Lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await OnConnectedAsync(link, ct);
                await link.Lost.Task.WaitAsync(ct); // sit here while connected
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break; // StopAsync
            }
            catch (Exception ex)
            {
                // Timed out (not nearby), or connected but setup failed. Make sure we're not half-connected.
                Debug.WriteLine($"[BLE] {link.Device.Id}: {ex.Message}");
                try { await _adapter.DisconnectDeviceAsync(link.Ble); } catch { /* already gone */ }
            }

            SetStatus(link, DeviceStatus.OutOfRange);
            try { await Task.Delay(RetryDelay, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task OnConnectedAsync(Link link, CancellationToken ct)
    {
        IService service = await link.Ble.GetServiceAsync(ServiceUuid, ct)
            ?? throw new InvalidOperationException("Atlist service not found");
        link.Message = await service.GetCharacteristicAsync(MessageUuid);
        link.Press = await service.GetCharacteristicAsync(PressUuid);
        link.Clock = await service.GetCharacteristicAsync(ClockUuid);
        link.Config = await service.GetCharacteristicAsync(ConfigUuid);
        if (link.Message is null || link.Press is null || link.Clock is null || link.Config is null)
            throw new InvalidOperationException("A characteristic is missing");
        try { link.Schedule = await service.GetCharacteristicAsync(ScheduleUuid); }
        catch (Exception ex) { link.Schedule = null; Debug.WriteLine($"[BLE] {link.Device.Id}: no schedule characteristic ({ex.Message})"); }

        // Protocol.md: the app sends the clock right after connecting.
        await link.Clock.WriteAsync(Ascii(ProtocolEncoder.EncodeClock(DateTimeOffset.Now)), ct);

        // Settings saved while the device was away (or whose write failed) go now.
        if (link.ConfigPending)
            await WriteConfigAsync(link);

        // Live presses from now on...
        link.PressHandler = (_, e) => OnPressPayload(link, e.Characteristic.Value, whileAway: false);
        link.Press.ValueUpdated += link.PressHandler;
        await link.Press.StartUpdatesAsync(ct);

        // ...and catch up on the ones missed while we weren't connected.
        var (data, _) = await link.Press.ReadAsync(ct);
        OnPressPayload(link, data, whileAway: true);

        SetStatus(link, DeviceStatus.Connected);
    }

    private void OnDisconnected(IDevice ble)
    {
        Link? link;
        lock (_links) link = _links.Values.FirstOrDefault(l => l.Ble.Id == ble.Id);
        if (link is null)
            return;

        if (link.Press is not null && link.PressHandler is not null)
            link.Press.ValueUpdated -= link.PressHandler;
        link.Press = null;
        link.Message = null;
        link.Config = null;
        link.Clock = null;
        link.Schedule = null;
        link.Lost?.TrySetResult(); // wakes KeepConnectedAsync, which retries
        SetStatus(link, DeviceStatus.OutOfRange);
    }

    private void SetStatus(Link link, DeviceStatus status)
    {
        if (link.Device.Status == status)
            return;
        link.Device.Status = status;
        StatusChanged?.Invoke(link.Device);
    }

    // ---------- presses ----------

    private void OnPressPayload(Link link, byte[]? data, bool whileAway)
    {
        int count;
        try
        {
            count = ProtocolEncoder.ParsePress(Encoding.ASCII.GetString(data ?? Array.Empty<byte>()));
        }
        catch (FormatException ex)
        {
            Debug.WriteLine($"[BLE] {link.Device.Id}: bad press payload: {ex.Message}");
            return; // garbled notification: ignore it rather than crash
        }

        int newPresses;
        bool restarted = false;
        lock (link)
        {
            if (link.LastCount is null)
                newPresses = 0;                        // first count since launch: just a starting point
            else if (count < link.LastCount)
            {
                restarted = true;                      // count went down: the device rebooted
                newPresses = count;                    // the presses since the reboot are known
            }
            else
                newPresses = count - link.LastCount.Value;
            link.LastCount = count;
        }
        Save(link); // so presses made while the app is closed are counted next launch

        if (restarted)
            Restarted?.Invoke(link.Device.Id);
        if (newPresses > 0)
            Pressed?.Invoke(link.Device.Id, newPresses, whileAway);
    }

    // ---------- settings (step 7.1) ----------

    public async Task<DeliveryStatus> UpdateDeviceAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        // Encode first: settings that break Protocol.md throw here, before anything is saved.
        ProtocolEncoder.EncodeConfig(device);

        Link link;
        lock (_links)
            link = _links.GetValueOrDefault(device.Id) ?? throw new InvalidOperationException($"{device.Id} isn't paired");

        // Copy the edited values onto the device the screens show.
        link.Device.Name = device.Name;
        link.Device.Location = device.Location;
        link.Device.RestLine1 = device.RestLine1;
        link.Device.RestLine2 = device.RestLine2;
        link.Device.ResetHours = device.ResetHours;
        link.Device.HighPriority = device.HighPriority;
        link.Device.HasTask = true;
        link.ConfigPending = true;
        Save(link); // saved first, so nothing is lost if the write below fails

        if (link.Config is null)
            return DeliveryStatus.Waiting; // sent by OnConnectedAsync when it's back in range
        return await WriteConfigAsync(link);
    }

    private async Task<DeliveryStatus> WriteConfigAsync(Link link)
    {
        ICharacteristic? config = link.Config;
        if (config is null)
            return DeliveryStatus.Waiting;
        try
        {
            await GatedWriteAsync(link.Device.Id, config, Ascii(ProtocolEncoder.EncodeConfig(link.Device)));
            link.ConfigPending = false;
            Save(link);
            return DeliveryStatus.Delivered;
        }
        catch (Exception ex)
        {
            // Refused by the device, or the connection dropped. Still pending: retried on the next connect.
            Debug.WriteLine($"[BLE] config to {link.Device.Id}: {ex.Message}");
            return DeliveryStatus.Failed;
        }
    }

    // What's kept in Preferences for each device, as JSON under "device:Checklist-3F2A".
    // Preferences only stores simple values, so the whole record becomes one string.
    private sealed record SavedDevice(
        string Name, string Location, string RestLine1, string RestLine2,
        int ResetHours, bool HighPriority, int? LastCount, bool ConfigPending, bool HasTask = false);

    private const int DefaultResetHours = 24;

    private static string Key(string id) => $"device:{id}";

    private static void Load(Link link)
    {
        Device d = link.Device;
        d.Name = d.Id;                 // until the caregiver names it in Settings
        d.ResetHours = DefaultResetHours;

        string json = Preferences.Default.Get(Key(d.Id), "");
        if (json == "")
            return; // never saved: keep the defaults
        try
        {
            var saved = JsonSerializer.Deserialize<SavedDevice>(json);
            if (saved is null)
                return;
            d.Name = saved.Name;
            d.Location = saved.Location;
            d.RestLine1 = saved.RestLine1;
            d.RestLine2 = saved.RestLine2;
            d.ResetHours = saved.ResetHours;
            d.HighPriority = saved.HighPriority;
            link.LastCount = saved.LastCount;
            link.ConfigPending = saved.ConfigPending;
            d.HasTask = saved.HasTask;
        }
        catch (JsonException ex)
        {
            // A damaged entry shouldn't stop the app; fall back to the defaults.
            Debug.WriteLine($"[BLE] saved settings for {d.Id} unreadable: {ex.Message}");
        }
    }

    private static void Save(Link link)
    {
        Device d = link.Device;
        SavedDevice saved;
        lock (link)
            saved = new SavedDevice(d.Name, d.Location, d.RestLine1, d.RestLine2,
                d.ResetHours, d.HighPriority, link.LastCount, link.ConfigPending, d.HasTask);
        Preferences.Default.Set(Key(d.Id), JsonSerializer.Serialize(saved));
    }

    public async Task<DeliveryStatus> SyncClockAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ICharacteristic? clock;
        lock (_links) clock = _links.GetValueOrDefault(device.Id)?.Clock;
        if (clock is null)
            return DeliveryStatus.Waiting; // it gets the clock anyway when it reconnects
        try
        {
            await GatedWriteAsync(device.Id, clock, Ascii(ProtocolEncoder.EncodeClock(DateTimeOffset.Now)));
            return DeliveryStatus.Delivered;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BLE] clock to {device.Id}: {ex.Message}");
            return DeliveryStatus.Failed;
        }
    }

    public async Task ForgetAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        Link? link;
        lock (_links)
        {
            link = _links.GetValueOrDefault(device.Id);
            _links.Remove(device.Id); // OnDisconnected ignores it from now on
        }
        Preferences.Default.Remove(Key(device.Id));
        SetForgotten(device.Id, true);
        if (link is null)
            return;

        link.Loop?.Cancel();
        try { await _adapter.DisconnectDeviceAsync(link.Ble); }
        catch (Exception ex) { Debug.WriteLine($"[BLE] forget {device.Id}: {ex.Message}"); }
    }

    // Ids the caregiver forgot, as a JSON list. Android keeps the pairing, so StartAsync skips these.
    private const string ForgottenKey = "forgottenDevices";

    private static HashSet<string> Forgotten()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(Preferences.Default.Get(ForgottenKey, "[]")) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private static void SetForgotten(string id, bool forgotten)
    {
        var set = Forgotten();
        if (forgotten ? set.Add(id) : set.Remove(id))
            Preferences.Default.Set(ForgottenKey, JsonSerializer.Serialize(set));
    }

    // ---------- schedule (PROPOSED protocol) ----------

    public async Task<DeliveryStatus> SyncScheduleAsync(Device device, IReadOnlyList<Reminder> reminders)
    {
        ArgumentNullException.ThrowIfNull(device);
        // Encode everything first: bad data throws here, before the device's schedule is cleared.
        List<byte[]> writes = new() { Ascii(ProtocolEncoder.ScheduleClear) };
        writes.AddRange(reminders.Select(r => Ascii(ProtocolEncoder.EncodeReminder(r))));

        Link? link;
        lock (_links) link = _links.GetValueOrDefault(device.Id);
        if (link?.Message is null)
            return DeliveryStatus.Waiting; // not connected
        if (link.Schedule is null)
        {
            Debug.WriteLine($"[BLE] {device.Id}: server has no schedule characteristic yet");
            return DeliveryStatus.Failed;
        }

        SemaphoreSlim gate = _writeGates.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(); // clear + adds go out together, nothing in between
        try
        {
            foreach (var payload in writes)
                await link.Schedule.WriteAsync(payload);
            return DeliveryStatus.Delivered;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BLE] schedule to {device.Id}: {ex.Message}");
            return DeliveryStatus.Failed;
        }
        finally { gate.Release(); }
    }

    // One write at a time per device: Android's Bluetooth can't overlap them, and the queue,
    // schedule and settings screens can all write to the same device at once.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _writeGates = new();

    private async Task GatedWriteAsync(string deviceId, ICharacteristic characteristic, byte[] payload)
    {
        SemaphoreSlim gate = _writeGates.GetOrAdd(deviceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try { await characteristic.WriteAsync(payload); }
        finally { gate.Release(); }
    }

    // ---------- sending ----------

    public async Task SendAsync(Message message, Device device)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(device);
        message.SentAt = DateTimeOffset.Now;

        // Encode first: bad input throws here (a bug in the caller), before touching the radio.
        byte[] payload = Ascii(ProtocolEncoder.EncodeMessage(message));

        ICharacteristic? characteristic;
        lock (_links) characteristic = _links.GetValueOrDefault(device.Id)?.Message;
        if (characteristic is null)
        {
            message.DeliveryStatus = DeliveryStatus.Waiting; // not connected; step 7.4 queues and retries
            return;
        }

        try
        {
            await GatedWriteAsync(device.Id, characteristic, payload);
            message.DeliveryStatus = DeliveryStatus.Delivered;
        }
        catch (Exception ex)
        {
            // The device refused the write, or the connection dropped mid-write.
            Debug.WriteLine($"[BLE] send to {device.Id}: {ex.Message}");
            message.DeliveryStatus = DeliveryStatus.Failed;
        }
    }

    // ---------- finding new devices ----------

    public async IAsyncEnumerable<Device> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        // Plugin.BLE reports finds through an event; a Channel turns them into an async stream.
        var found = Channel.CreateUnbounded<Device>();
        var seen = new HashSet<string>();

        void OnDiscovered(object? sender, DeviceEventArgs e)
        {
            string? name = e.Device.Name;
            if (name is null || !name.StartsWith(NamePrefix))
                return;
            lock (_links)
                if (_links.ContainsKey(name))
                    return; // already paired
            lock (_found)
                _found[name] = e.Device; // PairAsync needs Plugin.BLE's handle
            if (seen.Add(name))
                found.Writer.TryWrite(new Device { Id = name, Name = name, Status = DeviceStatus.Connected });
        }

        _adapter.DeviceDiscovered += OnDiscovered;
        try
        {
            Debug.WriteLine($"[BLE] scan starting (state {_ble.State}, already scanning {_adapter.IsScanning})");
            Task scan = _adapter.StartScanningForDevicesAsync(cancellationToken: ct);
            _ = scan.ContinueWith(t =>
            {
                // Log how the scan ended: a failure would otherwise look the same as "found nothing".
                Debug.WriteLine($"[BLE] scan ended: {t.Status} {t.Exception?.GetBaseException().Message}");
                found.Writer.TryComplete();
            }, TaskScheduler.Default);

            await foreach (var device in found.Reader.ReadAllAsync(ct))
                yield return device;
        }
        finally
        {
            _adapter.DeviceDiscovered -= OnDiscovered;
            if (_adapter.IsScanning)
                await _adapter.StopScanningForDevicesAsync();
        }
    }

    // ---------- pairing ----------

    public async Task PairAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        IDevice? ble;
        lock (_found)
            _found.TryGetValue(device.Id, out ble);
        if (ble is null)
            throw new InvalidOperationException($"{device.Id} wasn't found by ScanAsync"); // caller bug

        if (ble.BondState != DeviceBondState.Bonded)
        {
            // BondAsync only starts pairing. Android then shows its passkey dialog, and the
            // result arrives later through DeviceBondStateChanged.
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnBondChanged(object? sender, DeviceBondStateChangedEventArgs e)
            {
                if (e.Device?.Id != ble.Id)
                    return; // another device
                if (e.State == DeviceBondState.Bonded)
                    result.TrySetResult(true);
                else if (e.State == DeviceBondState.NotBonded)
                    result.TrySetResult(false); // wrong passkey, or the caregiver cancelled
            }

            _adapter.DeviceBondStateChanged += OnBondChanged; // subscribe first, so we can't miss it
            try
            {
                await _adapter.BondAsync(ble);
                bool paired;
                try { paired = await result.Task.WaitAsync(PairModeLength); }
                catch (TimeoutException)
                {
                    throw new PairingFailedException("Pair mode ended. Hold the device's button for 3 seconds and try again.");
                }
                if (!paired)
                    throw new PairingFailedException("Pairing failed. Check the code on the device's screen and try again.");
            }
            finally
            {
                _adapter.DeviceBondStateChanged -= OnBondChanged;
            }
        }

        lock (_found)
            _found.Remove(device.Id);
        SetForgotten(device.Id, false); // paired again after a Forget
        // Keep it connected like the others. If the app is in the background, StartAsync picks it
        // up on resume because it's paired with Android now.
        if (_running is not null)
            AddLink(device.Id, ble, _running.Token);
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
}
