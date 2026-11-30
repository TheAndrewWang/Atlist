using Atlist.ViewModels;

namespace Atlist.Views;

// Opened from Schedule: "reminder" to add, "reminder?id=..." to edit.
public partial class ReminderEditPage : ContentPage
{
    public ReminderEditPage(ReminderEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
