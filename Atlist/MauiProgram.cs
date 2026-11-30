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

            return builder.Build();
        }
    }
}
