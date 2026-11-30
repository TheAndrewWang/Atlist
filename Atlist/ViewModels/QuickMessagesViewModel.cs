namespace Atlist.ViewModels;

using System.Collections.ObjectModel;
using Atlist.Protocol;
using Atlist.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

// A category heading and its messages. CollectionView with IsGrouped reads the list itself
// as the items and Name as the header.
public sealed class QuickMessageGroup(string name, IEnumerable<QuickMessage> items) : List<QuickMessage>(items)
{
    public string Name { get; } = name.ToUpperInvariant();
}

// Quick messages (Design.pdf page 4): tap one to load it into Send.
public partial class QuickMessagesViewModel : ObservableObject
{
    private readonly QuickMessageStore _store;

    public QuickMessagesViewModel(QuickMessageStore store)
    {
        _store = store;
        Reload();
    }

    public ObservableCollection<QuickMessageGroup> Groups { get; } = new();

    // The "+ New quick message" form.
    [ObservableProperty]
    private bool _isAdding;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewError))]
    [NotifyCanExecuteChangedFor(nameof(SaveNewCommand))]
    private string _newLine1 = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewError))]
    [NotifyCanExecuteChangedFor(nameof(SaveNewCommand))]
    private string _newLine2 = "";

    // Same rules as Send: 16 printable ASCII characters, no "|".
    public string NewError
    {
        get
        {
            string e = ProtocolRules.CheckText(NewLine1);
            return e != "" ? e : ProtocolRules.CheckText(NewLine2);
        }
    }
    public bool HasNewError => NewError != "";

    partial void OnNewLine1Changed(string value) => OnPropertyChanged(nameof(NewError));
    partial void OnNewLine2Changed(string value) => OnPropertyChanged(nameof(NewError));

    private void Reload()
    {
        Groups.Clear();
        foreach (var group in _store.GetAll().GroupBy(q => q.Category))
            Groups.Add(new QuickMessageGroup(group.Key, group));
    }

    // Tap: count the use, then go back to Send with the two lines filled in.
    [RelayCommand]
    private async Task UseAsync(QuickMessage item)
    {
        _store.MarkUsed(item.Id);
        await Shell.Current.GoToAsync("..", new Dictionary<string, object>
        {
            ["line1"] = item.Line1,
            ["line2"] = item.Line2,
        });
    }

    [RelayCommand]
    private void Delete(QuickMessage item)
    {
        _store.Remove(item.Id);
        Reload();
    }

    [RelayCommand]
    private void StartAdding()
    {
        NewLine1 = "";
        NewLine2 = "";
        IsAdding = true;
    }

    [RelayCommand]
    private void CancelAdding() => IsAdding = false;

    private bool CanSaveNew() => !HasNewError && (NewLine1.Trim() != "" || NewLine2.Trim() != "");

    [RelayCommand(CanExecute = nameof(CanSaveNew))]
    private void SaveNew()
    {
        _store.Add(NewLine1, NewLine2);
        IsAdding = false;
        Reload();
    }
}
