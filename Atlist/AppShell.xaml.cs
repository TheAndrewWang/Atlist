namespace Atlist
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();

            // Pages that aren't tabs. Open with Shell.Current.GoToAsync("pair"); the back arrow returns.
            Routing.RegisterRoute("pair", typeof(Views.PairPage));
            Routing.RegisterRoute("settings", typeof(Views.DeviceSettingsPage)); // settings?id=Checklist-3F2A
        }
    }
}
