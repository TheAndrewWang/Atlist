using Atlist.ViewModels;

namespace Atlist.Views
{
    public partial class SendPage : ContentPage
    {
        private readonly SendViewModel _viewModel;

        public SendPage(SendViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
            _viewModel = viewModel;
        }

        // Reload the chips each time the tab opens, so newly paired devices show up.
        protected override void OnAppearing()
        {
            base.OnAppearing();
            _viewModel.LoadTargetsCommand.Execute(null);
        }
    }
}
