namespace Atlist.ViewModels;

using Atlist.Models;
using CommunityToolkit.Mvvm.ComponentModel;

// One "Send to" chip. Screen state only, so it lives here and not in Models.
public partial class TargetChip : ObservableObject
{
    public string Name { get; }

    // The device this chip sends to, or null for "All devices".
    public Device? Device { get; }

    [ObservableProperty]
    private bool _isSelected;

    public TargetChip(string name, Device? device)
    {
        Name = name;
        Device = device;
    }
}
