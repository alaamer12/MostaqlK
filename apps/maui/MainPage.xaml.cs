using MostaqlK.Types.Primitives;

namespace MostaqlK;

public partial class MainPage : ContentPage
{
    private NonNegativeInt _count = NonNegativeInt.Zero;

    public MainPage()
    {
        InitializeComponent();
    }

    private void OnCounterClicked(object? sender, EventArgs e)
    {
        _count = NonNegativeInt.From(PlainInt.From(_count.Value + 1));

        if (_count.Value == 1)
            CounterBtn.Text = $"Clicked {_count.Value} time";
        else
            CounterBtn.Text = $"Clicked {_count.Value} times";

        SemanticScreenReader.Announce(CounterBtn.Text);
    }
}
