using Atlist.ViewModels;

namespace Atlist.Views;

// Opened with Shell.Current.GoToAsync("settings?id=Checklist-3F2A").
// The view model reads the id (it implements IQueryAttributable).
public partial class DeviceSettingsPage : ContentPage
{
    public DeviceSettingsPage(DeviceSettingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
