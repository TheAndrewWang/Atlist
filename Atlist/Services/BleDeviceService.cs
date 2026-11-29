namespace Atlist.Services;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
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

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    // Everything the service knows about one paired device.
    private sealed class Link
    {
        public required Device Device;          // what the screens see
        public required IDevice Ble;            // Plugin.BLE's handle for the radio connection
        public ICharacteristic? Message;
        public ICharacteristic? Press;
        public EventHandler<CharacteristicUpdatedEventArgs>? PressHandler;
        public TaskCompletionSource? Lost;      // completes when the connection drops
        public int? LastCount;                  // last press count seen; null = none yet since launch
    }

    private readonly IAdapter _adapter = CrossBluetoothLE.Current.Adapter;
    private readonly Dictionary<string, Link> _links = new(); // key: Device.Id ("Checklist-3F2A")
    private CancellationTokenSource? _running;

    public event Action<string, int, bool>? Pressed;
    public event Action<Device>? StatusChanged;
    public event Action<string>? Restarted;

    public BleDeviceService()
    {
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

            Link link;
            lock (_links)
            {
                if (!_links.TryGetValue(name, out link!))
                {
                    // Until step 7.1 saves the caregiver's names, show the advertised name.
                    var device = new Device { Id = name, Name = name, Status = DeviceStatus.OutOfRange };
                    link = new Link { Device = device, Ble = ble };
                    _links[name] = link;
                }
                link.Ble = ble;
            }
            StatusChanged?.Invoke(link.Device);

            // One background loop per device. Not awaited: they run side by side until StopAsync.
            _ = KeepConnectedAsync(link, _running.Token);
        }
        return Task.CompletedTask;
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
        ICharacteristic clock = await service.GetCharacteristicAsync(ClockUuid);
        if (link.Message is null || link.Press is null || clock is null)
            throw new InvalidOperationException("A characteristic is missing");

        // Protocol.md: the app sends the clock right after connecting.
        await clock.WriteAsync(Ascii(ProtocolEncoder.EncodeClock(DateTimeOffset.Now)), ct);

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

        if (restarted)
            Restarted?.Invoke(link.Device.Id);
        if (newPresses > 0)
            Pressed?.Invoke(link.Device.Id, newPresses, whileAway);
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
            await characteristic.WriteAsync(payload);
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
            if (seen.Add(name))
                found.Writer.TryWrite(new Device { Id = name, Name = name, Status = DeviceStatus.Connected });
        }

        _adapter.DeviceDiscovered += OnDiscovered;
        try
        {
            Task scan = _adapter.StartScanningForDevicesAsync(cancellationToken: ct);
            _ = scan.ContinueWith(_ => found.Writer.TryComplete(), TaskScheduler.Default);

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

    public Task PairAsync(Device device) =>
        throw new NotSupportedException("Pair in Android's Bluetooth settings for now. The Pair screen comes in step 6b.");

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
}
