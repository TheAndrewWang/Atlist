namespace Atlist.Services;

using System.Runtime.CompilerServices;
using Atlist.Models;

public class FakeDeviceService : IDeviceService
{
    private readonly List<Device> _devices = new()
    {
        new Device
        {
            Id = "Checklist-3F2A",
            Name = "Take Meds",
            RestLine1 = "TAKE MEDS",
            RestLine2 = "Due 8:00 AM",
            Status = DeviceStatus.OutOfRange,
            Location = "Troy",
            HasTask = true,
        },
        new Device
        {
            Id = "Checklist-6C5B",
            Name = "Brush Teeth",
            RestLine1 = "BRUSH TEETH",
            RestLine2 = "Due 9:00 AM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
            HasTask = true,
        },
        new Device
        {
            Id = "Checklist-8B3E",
            Name = "Grab Keys",
            RestLine1 = "GRAB CAR KEYS",
            RestLine2 = "Due 10:00 AM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
            HasTask = true,
        },
    };
    private readonly List<Message> _sent = new();

    private readonly List<Device> _nearby = new()
    {
        new Device
        {
            Id = "Checklist-5D8A",
            Name = "Finish HW",
            RestLine1 = "FINISH HW",
            RestLine2 = "Due 7:00 PM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
        },
        new Device
        {
            Id = "Checklist-6C5B",
            Name = "Brush Teeth",
            RestLine1 = "BRUSH TEETH",
            RestLine2 = "Due 9:00 AM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
        },
        new Device
        {
            Id = "Checklist-8B9E",
            Name = "Buy Food",
            RestLine1 = "BUY FOOD",
            RestLine2 = "Due 5:00 PM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
        },
        new Device
        {
            Id = "Checklist-5C7A",
            Name = "Return Books",
            RestLine1 = "RETURN BOOKS",
            RestLine2 = "Due 3:00 PM",
            Status = DeviceStatus.Connected,
            Location = "Troy",
        },
    };

    public Task<IReadOnlyList<Device>> GetDevicesAsync()
    {
        return Task.FromResult<IReadOnlyList<Device>>(_devices.ToList());
    }

    public Task SendAsync(Message message, Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(message);

        message.DeliveryStatus = DeliveryStatus.Waiting;
        message.SentAt = DateTimeOffset.Now;

        if (device.Status == DeviceStatus.Connected)
        {
            message.DeliveryStatus = DeliveryStatus.Delivered;
        }
        _sent.Add(message);
        return Task.CompletedTask;
    }

    // The fake never raises these: there's no radio. They exist because IDeviceService requires them.
#pragma warning disable CS0067
    public event Action<string, int, bool>? Pressed;
    public event Action<Device>? StatusChanged;
    public event Action<string>? Restarted;
#pragma warning restore CS0067

    public Task StartAsync() => Task.CompletedTask;
    public Task StopAsync() => Task.CompletedTask;

    public async IAsyncEnumerable<Device> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var device in _nearby)
        {
            await Task.Delay(1000, ct);
            if (_devices.Any(d => d.Id == device.Id))
            {
                continue;
            }
            yield return device;
        }
    }

    // In memory only: the fake doesn't save anything.
    public Task<DeliveryStatus> UpdateDeviceAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var mine = _devices.FirstOrDefault(d => d.Id == device.Id)
            ?? throw new InvalidOperationException($"{device.Id} isn't paired");
        mine.Name = device.Name;
        mine.Location = device.Location;
        mine.RestLine1 = device.RestLine1;
        mine.RestLine2 = device.RestLine2;
        mine.ResetHours = device.ResetHours;
        mine.HighPriority = device.HighPriority;
        mine.HasTask = true;
        return Task.FromResult(mine.Status == DeviceStatus.Connected ? DeliveryStatus.Delivered : DeliveryStatus.Waiting);
    }

    public Task<DeliveryStatus> SyncScheduleAsync(Device device, IReadOnlyList<Reminder> reminders) =>
        Task.FromResult(device.Status == DeviceStatus.Connected ? DeliveryStatus.Delivered : DeliveryStatus.Waiting);

    public Task<DeliveryStatus> SyncClockAsync(Device device) =>
        Task.FromResult(device.Status == DeviceStatus.Connected ? DeliveryStatus.Delivered : DeliveryStatus.Waiting);

    public Task ForgetAsync(Device device)
    {
        _devices.RemoveAll(d => d.Id == device.Id);
        return Task.CompletedTask;
    }

    // Pretends to wait for the caregiver to type the passkey. "Buy Food" (8B9E) always fails,
    // so the Pair screen's failure and Try again can be tested on the emulator.
    public async Task PairAsync(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        await Task.Delay(2000);
        if (device.Id == "Checklist-8B9E")
        {
            throw new PairingFailedException("Pairing failed. Check the code on the device's screen and try again.");
        }
        if (!_devices.Any(d => d.Id == device.Id))
        {
            _devices.Add(device);
        }
    }
}
