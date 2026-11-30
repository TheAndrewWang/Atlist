using Microsoft.Extensions.Logging;
using Atlist.Services;
using Atlist.ViewModels;
using Atlist.Views;

namespace Atlist
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            // The emulator has no Bluetooth, so it gets the fake; a real phone gets the real thing.
            builder.Services.AddSingleton<IDeviceService>(_ =>
                DeviceInfo.Current.DeviceType == DeviceType.Virtual
                    ? new FakeDeviceService()
                    : new BleDeviceService());
            // Singleton: it listens to the service's events and keeps the activity list for the whole session.
            builder.Services.AddSingleton<DevicesViewModel>();
            builder.Services.AddSingleton<DevicesPage>();
            builder.Services.AddTransient<SendViewModel>();
            builder.Services.AddTransient<SendPage>();
            // Transient: each visit to the Pair screen starts fresh.
            builder.Services.AddTransient<PairViewModel>();
            builder.Services.AddTransient<PairPage>();
            builder.Services.AddTransient<DeviceSettingsViewModel>();
            builder.Services.AddTransient<DeviceSettingsPage>();
            // History owns the offline queue, so it lives for the whole session (App creates it at startup).
            builder.Services.AddSingleton<HistoryService>();
            builder.Services.AddSingleton<HistoryViewModel>();
            builder.Services.AddSingleton<HistoryPage>();
            builder.Services.AddSingleton<QuickMessageStore>();
            builder.Services.AddTransient<QuickMessagesViewModel>();
            builder.Services.AddTransient<QuickMessagesPage>();
            // Schedule owns re-sending to devices that weren't synced, so it lives for the session too.
            builder.Services.AddSingleton<ScheduleService>();
            builder.Services.AddSingleton<ScheduleViewModel>();
            builder.Services.AddSingleton<SchedulePage>();
            builder.Services.AddTransient<ReminderEditViewModel>();
            builder.Services.AddTransient<ReminderEditPage>();

            return builder.Build();
        }
    }
}
