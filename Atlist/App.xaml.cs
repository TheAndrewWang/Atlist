using Atlist.Services;

namespace Atlist
{
    public partial class App : Application
    {
        private readonly IDeviceService _devices;

        // HistoryService and ScheduleService are asked for here only so they exist from launch:
        // they send queued messages and unsynced schedules when a device reconnects, even if
        // their screens are never opened.
        public App(IDeviceService devices, HistoryService history, ScheduleService schedule)
        {
            InitializeComponent();
            _devices = devices;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var window = new Window(new AppShell());

            // Andrew's design: devices stay connected only while the app is open.
            window.Created += async (_, _) => await StartDevicesAsync(window);
            window.Resumed += async (_, _) => await StartDevicesAsync(window);
            window.Stopped += async (_, _) => await _devices.StopAsync();

            return window;
        }

        private async Task StartDevicesAsync(Window window)
        {
#if ANDROID
            PermissionStatus status = await Permissions.RequestAsync<BluetoothPermissions>();
            if (status != PermissionStatus.Granted)
            {
                if (window.Page is not null)
                    await window.Page.DisplayAlertAsync("Bluetooth needed",
                        "Atlist needs the Nearby devices permission to talk to your checklist devices. You can turn it on in Settings.",
                        "OK");
                return;
            }
#endif
            await _devices.StartAsync();
        }
    }
}
