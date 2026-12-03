using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;

namespace Meerkat.Plugins.Duties.Views;

/// <summary>What a program printed: it can be selected and scrolled, and may follow what comes in.</summary>
public sealed class OutputBox : Border
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<OutputBox, string?>(nameof(Text));

    private readonly SelectableTextBlock _text = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;

    public OutputBox()
    {
        _scroll = new ScrollViewer { Content = _text, MaxHeight = 200, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Child = _scroll;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 6);
        this[!BackgroundProperty] = this.GetResourceObservable("Overlay.SurfaceSolid").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("Overlay.Border").ToBinding();
        _text[!TextBlock.FontFamilyProperty] = _text.GetResourceObservable("Overlay.MonoFont").ToBinding();
        _text[!TextBlock.ForegroundProperty] = _text.GetResourceObservable("Overlay.Text").ToBinding();
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            _text.Text = Text;
            Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
        }
    }
}
