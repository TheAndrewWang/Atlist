using Atlist.ViewModels;

namespace Atlist.Views;

// Opened from Send's "Quick messages" link (route "quick").
public partial class QuickMessagesPage : ContentPage
{
    public QuickMessagesPage(QuickMessagesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
