using Atlist.ViewModels;

namespace Atlist.Views;

public partial class PairPage : ContentPage
{
    private readonly PairViewModel _viewModel;
    private bool _started;

    public PairPage(PairViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Start scanning the first time the page shows. After that, "Scan again" does it.
        if (_started)
            return;
        _started = true;
        _viewModel.ScanCommand.Execute(null);
    }

    // Leaving the page stops the radio scanning for a screen nobody is looking at.
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.CancelScan();
    }
}
