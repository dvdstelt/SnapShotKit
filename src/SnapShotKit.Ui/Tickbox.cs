using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace SnapShotKit.Ui;

/// <summary>
/// A box that is ticked or not, with what it means beside it.
///
/// Not the stock check box, which rounds its corners, fills itself with the theme's own accent and
/// paints a hover of its own on the template, where nothing set on the control reaches it. This is
/// a square hairline with a Lucide check inside, and the label is part of what can be clicked, as
/// it is anywhere else a box like this is offered.
/// </summary>
public sealed class Tickbox : StackPanel
{
    const double Side = 16;

    readonly Border box;
    readonly Control check;

    public Tickbox(string label, bool ticked, Action<bool> changed)
    {
        Orientation = Orientation.Horizontal;
        Spacing = Tokens.Space.S2;
        VerticalAlignment = VerticalAlignment.Center;
        Background = Avalonia.Media.Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);

        check = Lucide.Icon(Lucide.Check, 13, Tokens.BgBrush);

        box = new Border
        {
            Width = Side,
            Height = Side,
            BorderThickness = new Thickness(1),
            CornerRadius = Tokens.Radius,
            VerticalAlignment = VerticalAlignment.Center,
            Child = check
        };

        var text = Labels.Body(label, 12.5, Tokens.Neutral800Brush);
        text.VerticalAlignment = VerticalAlignment.Center;

        Children.Add(box);
        Children.Add(text);

        PointerPressed += (_, e) =>
        {
            e.Handled = true;
            Show(!IsTicked);
            changed(IsTicked);
        };

        Show(ticked);
    }

    public bool IsTicked { get; private set; }

    /// <summary>Ticks or clears the box without raising the callback.</summary>
    public void Show(bool ticked)
    {
        IsTicked = ticked;

        box.Background = ticked ? Tokens.AccentBrush : Tokens.BgBrush;
        box.BorderBrush = ticked ? Tokens.AccentBrush : Tokens.Neutral500Brush;
        check.IsVisible = ticked;
    }
}
