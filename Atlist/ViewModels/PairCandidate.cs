namespace Atlist.ViewModels;

using Atlist.Models;
using CommunityToolkit.Mvvm.ComponentModel;

public enum PairState { Ready, Pairing, Paired, Failed }

// One row on the Pair screen: a device found by the scan, plus where its pairing is up to.
// Like TargetChip, it holds screen state that doesn't belong on the Device model.
public partial class PairCandidate : ObservableObject
{
    public PairCandidate(Device device) => Device = device;

    public Device Device { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText), nameof(IsFailed), nameof(IsPaired), nameof(ShowButton))]
    private PairState _state = PairState.Ready;

    // Set when State is Failed: why, in words the caregiver can act on.
    [ObservableProperty]
    private string _error = "";

    public string ButtonText => State switch
    {
        PairState.Pairing => "Pairing…",
        PairState.Failed => "Try again",
        _ => "Pair",
    };

    public bool IsFailed => State == PairState.Failed;
    public bool IsPaired => State == PairState.Paired;
    public bool ShowButton => State != PairState.Paired;
}
