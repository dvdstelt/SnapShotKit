using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SnapShotKit.Ui;

namespace SnapShotKit.Editor;

/// <summary>What the resize dialog was asked to do.</summary>
public abstract record ResizeRequest(int Width, int Height);

/// <summary>A new canvas, held by one of nine anchors: a column and a row, each nought to two.</summary>
public sealed record CanvasSizeRequest(int Width, int Height, int Column, int Row) : ResizeRequest(Width, Height);

/// <summary>Everything scaled until the canvas is the new size.</summary>
public sealed record ImageSizeRequest(int Width, int Height, Resampling Resampling) : ResizeRequest(Width, Height);

/// <summary>Which half of the dialog opens first.</summary>
public enum ResizeKind
{
    Canvas,
    Image
}

/// <summary>
/// A size typed in, for the canvas or for the whole image.
///
/// The canvas can be dragged to any size, but not to an exact one without some patience, and not
/// by a known amount at all. This takes numbers instead: a width and a height, or with the box
/// ticked, how much to add to each. The anchor says which part of the canvas stays put, and the
/// rest grows or shrinks away from it, so held by the middle, a smaller canvas is cut on every side
/// and a larger one gains the same on every side.
///
/// Resizing the image is the other half, and changes what the canvas is rather than where it is:
/// every picture and annotation is scaled to fit. How the pictures are resampled is asked here,
/// since it is only a question when something is drawn at a size it was not taken at.
///
/// The choices that are a matter of habit are remembered while the editor is open. The anchor is
/// not: it starts in the middle every time, which is what a resize means unless somebody says
/// otherwise.
/// </summary>
public static class ResizeDialog
{
    const double Width = 440;

    const double LabelWidth = 110;

    static bool percent;
    static bool canvasProportional;
    static bool imageProportional = true;
    static Resampling resampling = Resampling.Bicubic;

    /// <summary>Asks, and returns what was chosen, or nothing if the dialog was cancelled or nothing would change.</summary>
    public static async Task<ResizeRequest?> AskAsync(Window owner, PixelSize current, ResizeKind start)
    {
        ResizeRequest? result = null;

        var dialog = new Window
        {
            Title = "Resize",
            Width = Width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Tokens.BgBrush
        };

        var kind = start;

        // The size asked for, whole and absolute, however it is being typed. Held separately for
        // each half so that switching between them does not carry a canvas size into a scale.
        var canvasSize = current;
        var imageSize = current;
        int column = 1, row = 1;

        var summary = Labels.Body(string.Empty, 12.5, Tokens.Neutral800Brush);
        summary.TextWrapping = TextWrapping.Wrap;

        // Built once and refilled, never rebuilt, for the same reason as the export dialog's: a
        // panel that is replaced takes the keyboard focus and the window's settled height with it.
        var options = new StackPanel { Spacing = Tokens.Space.S3, Margin = new Thickness(0, Tokens.Space.S3, 0, 0) };

        TextBox? first = null;
        Action refresh = () => { };

        PixelSize Wanted() => kind == ResizeKind.Canvas ? canvasSize : imageSize;

        bool Valid(PixelSize size) =>
            size.Width is >= DocumentResize.Minimum and <= DocumentResize.Maximum
            && size.Height is >= DocumentResize.Minimum and <= DocumentResize.Maximum;

        void Summarise()
        {
            var wanted = Wanted();

            if (!Valid(wanted))
            {
                summary.Text = $"Each side has to be between {DocumentResize.Minimum} and {DocumentResize.Maximum} pixels.";
                summary.Foreground = Tokens.DangerBrush;
                return;
            }

            summary.Foreground = Tokens.Neutral800Brush;
            summary.Text = wanted == current
                ? $"Stays {Size(current)} pixels."
                : $"From {Size(current)} to {Size(wanted)} pixels.";
        }

        void Fill()
        {
            options.Children.Clear();

            (first, refresh) = kind == ResizeKind.Canvas
                ? FillCanvas(options, current, () => canvasSize, size => { canvasSize = size; Summarise(); },
                    (c, r) => (column, row) = (c, r), column, row)
                : FillImage(options, current, () => imageSize, size => { imageSize = size; Summarise(); });

            refresh();
            Summarise();
        }

        var mode = new Segmented(["Canvas", "Image"], index =>
        {
            kind = index == 1 ? ResizeKind.Image : ResizeKind.Canvas;
            Fill();
            Focus(first);
        });

        mode.Select(kind == ResizeKind.Image ? 1 : 0);
        Fill();

        void Accept()
        {
            var wanted = Wanted();

            if (!Valid(wanted))
            {
                return;
            }

            if (wanted != current)
            {
                result = kind == ResizeKind.Canvas
                    ? new CanvasSizeRequest(wanted.Width, wanted.Height, column, row)
                    : new ImageSizeRequest(wanted.Width, wanted.Height, resampling);
            }

            dialog.Close();
        }

        var body = new StackPanel
        {
            Children =
            {
                Labels.Heading("RESIZE", 13, 0.18, Tokens.Neutral800Brush),
                Row("Resize", mode),
                Note($"Now {Size(current)} pixels."),
                options,
                new Border
                {
                    BorderBrush = Tokens.DividerBrush,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Margin = new Thickness(0, Tokens.Space.S4, 0, 0),
                    Padding = new Thickness(0, Tokens.Space.S4, 0, 0),
                    Child = summary
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = Tokens.Space.S2,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, Tokens.Space.S6, 0, 0),
                    Children =
                    {
                        Buttons.Secondary("Cancel", null, () => dialog.Close()),
                        Buttons.Primary("Resize", null, Accept)
                    }
                }
            }
        };

        dialog.Content = new Border
        {
            Padding = new Thickness(Tokens.Space.S6),
            Child = body
        };

        // Tunnelled, because the text boxes would otherwise have Enter first. The size is taken as
        // it is typed, so there is nothing left in a box for Enter to commit before accepting.
        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Accept();
                    e.Handled = true;
                    break;

                case Key.Escape:
                    dialog.Close();
                    e.Handled = true;
                    break;
            }
        }, RoutingStrategies.Tunnel);

        dialog.Opened += (_, _) => Focus(first);

        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>The canvas half: a width and a height in pixels, whether they keep to the canvas's proportions, and the anchor.</summary>
    /// <returns>The box to start typing in, and how to write the boxes out again from the size asked for.</returns>
    static (TextBox First, Action Refresh) FillCanvas(StackPanel options, PixelSize current, Func<PixelSize> wanted,
        Action<PixelSize> chosen, Action<int, int> anchored, int column, int row)
    {
        var anchor = new AnchorPicker(column, row);

        void Show(PixelSize size) =>
            anchor.Show(Math.Sign(size.Width - current.Width), Math.Sign(size.Height - current.Height));

        var sides = new Sides(current, wanted, size =>
        {
            chosen(size);
            Show(size);
        }, () => false, () => canvasProportional);

        anchor.Chosen += anchored;

        var keep = new Tickbox("Keep proportions", canvasProportional, ticked =>
        {
            canvasProportional = ticked;
            sides.Proportioned();
        });

        options.Children.Add(Row("Width", sides.WidthFrame));
        options.Children.Add(Row("Height", sides.HeightFrame));
        options.Children.Add(Row(string.Empty, keep));
        options.Children.Add(Row("Anchor", Blueprint.Wrap(anchor, drawFrame: false), top: true));
        options.Children.Add(Note("The anchor stays put and the canvas grows or shrinks away from it. "
            + "Nothing on it moves or is resampled, and space added is transparent."));

        return (sides.Width, () =>
        {
            sides.Refresh();
            Show(wanted());
        });
    }

    /// <summary>
    /// The image half: a width and a height in pixels or as a percentage, whether they keep to the
    /// proportions the canvas has now, and how pictures are resampled.
    /// </summary>
    /// <returns>The box to start typing in, and how to write the boxes out again from the size asked for.</returns>
    static (TextBox First, Action Refresh) FillImage(StackPanel options, PixelSize current, Func<PixelSize> wanted,
        Action<PixelSize> chosen)
    {
        var sides = new Sides(current, wanted, chosen, () => percent, () => imageProportional);

        var units = new Segmented(["Pixels", "Percent"], index =>
        {
            percent = index == 1;
            sides.Refresh();
        });

        units.Select(percent ? 1 : 0);

        var keep = new Tickbox("Keep proportions", imageProportional, ticked =>
        {
            imageProportional = ticked;
            sides.Proportioned();
        });

        var note = Note(string.Empty);

        void Explain() => note.Text = resampling switch
        {
            Resampling.Nearest => "Every pixel kept whole, repeated or dropped. Hard edges stay hard; best for enlarging by whole steps.",
            Resampling.Bilinear => "Blended between neighbouring pixels. Soft, and quick.",
            _ => "Blended more widely. The smoothest, and the best for text and photographs."
        };

        var method = new Segmented(["Nearest", "Bilinear", "Bicubic"], index =>
        {
            resampling = index switch
            {
                0 => Resampling.Nearest,
                1 => Resampling.Bilinear,
                _ => Resampling.Bicubic
            };

            Explain();
        });

        method.Select(resampling switch
        {
            Resampling.Nearest => 0,
            Resampling.Bilinear => 1,
            _ => 2
        });

        Explain();

        options.Children.Add(Row("Units", units));
        options.Children.Add(Row("Width", sides.WidthFrame));
        options.Children.Add(Row("Height", sides.HeightFrame));
        options.Children.Add(Row(string.Empty, keep));
        options.Children.Add(Row("Resampling", method));
        options.Children.Add(note);
        options.Children.Add(Note("Annotations are scaled with the pictures. The pictures keep every pixel they have, "
            + "so a resize can always be undone or reversed without loss."));

        return (sides.Width, sides.Refresh);
    }

    /// <summary>
    /// A width and a height, typed in pixels or as a percentage, the other following the one typed
    /// when the proportions are kept.
    ///
    /// Whatever is written into a box from here is remembered, and a change to a box that leaves it
    /// holding exactly that is not taken as typing. A flag set around the write is not enough: the
    /// text box raises its change after the write has returned, not during it, so the flag is down
    /// again by the time the change arrives. The side that had followed would then be read back as
    /// if it had been typed, rounded, and the side really being typed would be rewritten from it
    /// while it was still being typed.
    /// </summary>
    sealed class Sides
    {
        readonly PixelSize current;
        readonly Func<PixelSize> wanted;
        readonly Action<PixelSize> chosen;
        readonly Func<bool> percent;
        readonly Func<bool> proportional;

        readonly Dictionary<TextBox, string> written = [];

        public Sides(PixelSize current, Func<PixelSize> wanted, Action<PixelSize> chosen, Func<bool> percent, Func<bool> proportional)
        {
            this.current = current;
            this.wanted = wanted;
            this.chosen = chosen;
            this.percent = percent;
            this.proportional = proportional;

            (WidthFrame, Width) = SizeBox(Unit);
            (HeightFrame, Height) = SizeBox(Unit);

            Width.TextChanged += (_, _) => Typed(across: true);
            Height.TextChanged += (_, _) => Typed(across: false);
        }

        public Border WidthFrame { get; }

        public Border HeightFrame { get; }

        public TextBox Width { get; }

        public TextBox Height { get; }

        string Unit => percent() ? "%" : "px";

        /// <summary>Writes both boxes out again from the size asked for, in whichever unit is chosen now.</summary>
        public void Refresh()
        {
            var size = wanted();

            Write(Width, size.Width, current.Width);
            Write(Height, size.Height, current.Height);

            ResizeDialog.Unit(WidthFrame, Unit);
            ResizeDialog.Unit(HeightFrame, Unit);
        }

        /// <summary>
        /// Brings the height into proportion with the width, when the proportions have just been
        /// asked to be kept. The width wins, as it does when it is typed.
        /// </summary>
        public void Proportioned()
        {
            if (!proportional())
            {
                return;
            }

            var size = wanted();
            var height = Follow(size.Width, current.Width, current.Height);

            chosen(new PixelSize(size.Width, height));
            Write(Height, height, current.Height);
        }

        void Write(TextBox box, int size, int whole) => Write(box, percent()
            ? Math.Round(100.0 * size / whole, 2).ToString(CultureInfo.CurrentCulture)
            : $"{size}");

        void Write(TextBox box, string text)
        {
            written[box] = text;

            if (box.Text != text)
            {
                box.Text = text;
            }
        }

        /// <summary>A side as typed, in pixels whichever way it was typed, or null while it is not a number yet.</summary>
        int? Side(TextBox box, int whole) => percent()
            ? Fraction(box.Text) is { } share ? (int)Math.Round(whole * share / 100) : null
            : Whole(box.Text);

        /// <summary>The other side, at the proportion the canvas has now. Worked from the side typed, so it never drifts however often that is retyped.</summary>
        static int Follow(int typed, int typedWhole, int otherWhole) =>
            (int)Math.Round((double)typed * otherWhole / typedWhole);

        void Typed(bool across)
        {
            var box = across ? Width : Height;

            if (written.TryGetValue(box, out var text) && text == box.Text)
            {
                return;
            }

            written.Remove(box);

            var size = wanted();
            var (whole, otherWhole) = across ? (current.Width, current.Height) : (current.Height, current.Width);

            if (Side(box, whole) is not { } typed)
            {
                return;
            }

            var other = proportional() ? Follow(typed, whole, otherWhole) : across ? size.Height : size.Width;

            chosen(across ? new PixelSize(typed, other) : new PixelSize(other, typed));

            if (!proportional())
            {
                return;
            }

            // The same percentage, as typed. Worked back from whole pixels it would come out a
            // hair off, and 120.1 in one box beside 120.24 in the other reads as a mistake.
            if (percent() && Fraction(box.Text) is { } share)
            {
                Write(across ? Height : Width, Math.Round(share, 2).ToString(CultureInfo.CurrentCulture));
            }
            else
            {
                Write(across ? Height : Width, other, otherWhole);
            }
        }
    }

    /// <summary>A whole number as typed, sign and all, or null while it is not one yet.</summary>
    static int? Whole(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>A number with a comma or a point for the decimal, whichever the keyboard in front of it has.</summary>
    static double? Fraction(string? text) =>
        double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    static string Size(PixelSize size) => $"{size.Width} × {size.Height}";

    static void Focus(TextBox? box)
    {
        if (box is null)
        {
            return;
        }

        box.Focus();
        box.SelectAll();
    }

    /// <summary>A box for a number with its unit after it, framed as one field.</summary>
    static (Border Frame, TextBox Box) SizeBox(string unit)
    {
        var box = new TextBox
        {
            Theme = TextFields.Bare,
            FontFamily = Tokens.Fonts.Body,
            FontSize = 12.5,
            Foreground = Tokens.Neutral800Brush,
            CaretBrush = Tokens.Neutral800Brush,
            SelectionBrush = Tokens.Accent300Brush,
            SelectionForegroundBrush = Tokens.Neutral900Brush,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 64
        };

        var suffix = Labels.Body(unit, 12.5, Tokens.Neutral500Brush);
        suffix.VerticalAlignment = VerticalAlignment.Center;
        suffix.Width = 18;

        var frame = new Border
        {
            Height = 28,
            Padding = new Thickness(Tokens.Space.S2, 0),
            Background = Tokens.BgBrush,
            BorderBrush = Tokens.DividerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = Tokens.Radius,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = Tokens.Space.S2,
                Children = { box, suffix }
            }
        };

        return (frame, box);
    }

    /// <summary>Changes the unit written after a size box.</summary>
    static void Unit(Border frame, string unit)
    {
        if (frame.Child is StackPanel { Children: [_, TextBlock suffix] })
        {
            suffix.Text = unit;
        }
    }

    /// <summary>A labelled row: the name on the left at a fixed width, the control after it.</summary>
    static Control Row(string label, Control control, bool top = false)
    {
        var name = Labels.Body(label, 12.5, Tokens.Neutral600Brush);
        name.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Center;
        name.Margin = top ? new Thickness(0, Blueprint.Reach, 0, 0) : default;

        control.HorizontalAlignment = HorizontalAlignment.Left;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*") };

        Grid.SetColumn(name, 0);
        Grid.SetColumn(control, 1);

        grid.Children.Add(name);
        grid.Children.Add(control);

        return grid;
    }

    /// <summary>The line under a setting that says what it does, indented to the controls it belongs to.</summary>
    static TextBlock Note(string text)
    {
        var note = Labels.Body(text, 11.5, Tokens.Neutral500Brush);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(LabelWidth, 0, 0, 0);

        return note;
    }
}

/// <summary>
/// Nine squares for the nine points a canvas can be held by while it is resized.
///
/// The one chosen is filled. Its neighbours carry arrows showing which way the edges will go:
/// outward when the canvas grows, inward when it shrinks, and none along a side that stays the
/// same. That is the whole of what the anchor decides, so it is what the picker shows.
/// </summary>
sealed class AnchorPicker : Control
{
    const double Cell = 24;

    static readonly IPen ArrowPen = new Avalonia.Media.Immutable.ImmutablePen(
        (Avalonia.Media.Immutable.ImmutableSolidColorBrush)Tokens.Neutral700Brush, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

    int column;
    int row;

    /// <summary>Which way each side is going: minus one shrinking, nought staying, one growing.</summary>
    int across;
    int down;

    public AnchorPicker(int column, int row)
    {
        this.column = column;
        this.row = row;

        Width = 3 * Cell;
        Height = 3 * Cell;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public event Action<int, int>? Chosen;

    /// <summary>Points the arrows the way the edges are going.</summary>
    public void Show(int across, int down)
    {
        if (this.across == across && this.down == down)
        {
            return;
        }

        (this.across, this.down) = (across, down);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var at = e.GetPosition(this);

        column = Math.Clamp((int)(at.X / Cell), 0, 2);
        row = Math.Clamp((int)(at.Y / Cell), 0, 2);

        e.Handled = true;
        InvalidateVisual();
        Chosen?.Invoke(column, row);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Tokens.BgBrush, new Rect(0, 0, 3 * Cell, 3 * Cell));

        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 3; x++)
            {
                var cell = new Rect(x * Cell + 0.5, y * Cell + 0.5, Cell - 1, Cell - 1);
                var chosen = x == column && y == row;

                context.DrawRectangle(chosen ? Tokens.AccentBrush : null, Tokens.DividerPen, cell);

                // Only the neighbours: an arrow two squares away from the anchor would say the far
                // edge moves twice as far, which it does not.
                var (dx, dy) = (x - column, y - row);

                if (chosen || Math.Abs(dx) > 1 || Math.Abs(dy) > 1)
                {
                    continue;
                }

                var direction = new Vector(dx * across, dy * down);

                if (direction.X == 0 && direction.Y == 0)
                {
                    continue;
                }

                DrawArrow(context, cell.Center, direction.Normalize());
            }
        }
    }

    static void DrawArrow(DrawingContext context, Point centre, Vector direction)
    {
        const double half = 5;
        const double head = 3.5;

        var tail = centre - direction * half;
        var tip = centre + direction * half;

        // The two strokes of the head, each swung back from the direction by forty-five degrees.
        var back = -direction * head;
        var left = new Vector(back.X * 0.7071 - back.Y * 0.7071, back.X * 0.7071 + back.Y * 0.7071);
        var right = new Vector(back.X * 0.7071 + back.Y * 0.7071, -back.X * 0.7071 + back.Y * 0.7071);

        context.DrawLine(ArrowPen, tail, tip);
        context.DrawLine(ArrowPen, tip, tip + left);
        context.DrawLine(ArrowPen, tip, tip + right);
    }
}
