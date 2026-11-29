namespace Atlist.Controls;

public partial class LcdPreview : ContentView
{
    // Registers "Line1" with MAUI so a page can bind to it: Line1="{Binding RestLine1}"
    public static readonly BindableProperty Line1Property =
        BindableProperty.Create(nameof(Line1), typeof(string), typeof(LcdPreview), "");

    public static readonly BindableProperty Line2Property =
        BindableProperty.Create(nameof(Line2), typeof(string), typeof(LcdPreview), "");

    // Normal C# wrappers so code can use lcd.Line1 like any property
    public string Line1
    {
        get => (string)GetValue(Line1Property);
        set => SetValue(Line1Property, value);
    }

    public string Line2
    {
        get => (string)GetValue(Line2Property);
        set => SetValue(Line2Property, value);
    }

    public LcdPreview()
    {
        InitializeComponent();
    }
}
