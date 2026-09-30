using Avalonia;

namespace SnapShotKit.Editor;

/// <summary>
/// The two ways of giving a snapshot a new size by numbers rather than by dragging.
///
/// Resizing the canvas changes what gets exported and nothing else: every picture and annotation
/// stays exactly where it is, and the canvas is laid over them somewhere new. Resizing the image
/// changes everything, pictures and annotations alike, by the same factor, so that what comes out is
/// the same snapshot at another size.
///
/// Neither touches a pixel. A picture made smaller is only drawn smaller, and made larger again it
/// comes back as sharp as it went in, which is a promise no resize that resampled the pixels could
/// keep.
/// </summary>
public static class DocumentResize
{
    /// <summary>The smallest canvas either kind of resize will make, the same as dragging an edge allows.</summary>
    public const int Minimum = 16;

    /// <summary>
    /// The largest. Far past any screen, and short of a picture too large to hand to anything that
    /// might be asked to open it.
    /// </summary>
    public const int Maximum = 32000;

    /// <summary>
    /// Where a canvas of the given size goes, held by one of nine points of the canvas it replaces.
    ///
    /// The anchor is a column and a row, each nought, one or two: the left, middle or right, and the
    /// top, middle or bottom. Whatever is held stays put and the rest grows or shrinks away from it,
    /// so held by the middle, the space gained or lost is shared out equally on every side. When it
    /// does not share out evenly, the odd pixel goes to the right or the bottom.
    /// </summary>
    public static Rect Anchored(Rect current, int width, int height, int column, int row)
    {
        var x = current.X + Math.Floor((current.Width - width) * column / 2.0);
        var y = current.Y + Math.Floor((current.Height - height) * row / 2.0);

        return new Rect(x, y, width, height);
    }

    /// <summary>Sets the canvas to the given size, held by the given anchor, as a canvas set by hand.</summary>
    public static void Canvas(SnapshotDocument document, int width, int height, int column, int row)
    {
        var area = document.Canvas;
        var current = new Rect(area.X, area.Y, area.Width, area.Height);

        CanvasFit.SetByHand(document, Anchored(current, width, height, column, row));
    }

    /// <summary>
    /// Scales the whole snapshot, pictures and annotations, until the canvas is the given size.
    ///
    /// Everything is scaled about the canvas's top-left corner, so the canvas stays where it is and
    /// only its far edges move. Widths and heights scale on their own axes, so a snapshot can be
    /// squeezed; a stroke or a font has only one size, and takes the average of the two, which is
    /// the one that keeps an arrow looking as heavy against the picture as it did.
    /// </summary>
    /// <param name="empty">The canvas the document would fit with no pictures on it, as <see cref="CanvasFit.For"/> wants it.</param>
    public static void Image(SnapshotDocument document, int width, int height, Resampling resampling, Size empty)
    {
        var area = document.Canvas;

        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        var origin = new Point(area.X, area.Y);
        var across = (double)width / area.Width;
        var down = (double)height / area.Height;
        var weight = Math.Sqrt(across * down);

        Point Scaled(Point point) => new(
            Clean(origin.X + (point.X - origin.X) * across),
            Clean(origin.Y + (point.Y - origin.Y) * down));

        var pictures = document.Layers.OfType<ImageAnnotation>().ToList();

        foreach (var picture in pictures)
        {
            (picture.X, picture.Y) = Scaled(new Point(picture.X, picture.Y));
            picture.Width = Clean(picture.Width * across);
            picture.Height = Clean(picture.Height * down);
            picture.Resampling = resampling;
        }

        PictureLayout.MoveAll(document.Layers, (point, _) => Scaled(point));

        foreach (var layer in document.Layers)
        {
            switch (layer)
            {
                case ArrowAnnotation arrow:
                    arrow.Thickness *= weight;
                    break;

                case PenAnnotation pen:
                    pen.Thickness *= weight;
                    break;

                case BoxAnnotation box:
                    box.BorderThickness *= weight;
                    break;

                case TextAnnotation text:
                    text.FontSize *= weight;
                    text.BackgroundPadding *= weight;
                    break;

                case StepAnnotation step:
                    step.Diameter *= weight;
                    break;
            }
        }

        var scaled = new Rect(origin.X, origin.Y, width, height);

        // A canvas set by hand is set again, at its new size, with every picture recorded where it
        // stands now. Whatever reached past it before still reaches past it by the same proportion,
        // so a crop is still a crop. A blank canvas with nothing on it to fit has to be set too, or
        // it would fit nothing and go straight back to the size it started at.
        if (document.ManualCanvas is not null || pictures.Count == 0)
        {
            CanvasFit.SetByHand(document, scaled);
            return;
        }

        CanvasFit.Apply(document, CanvasFit.For(document, empty));
    }

    /// <summary>
    /// A scaled coordinate with the arithmetic's dust swept off it.
    ///
    /// A 1920 pixel picture scaled to 1000 comes out a hair either side of a thousand, and the canvas
    /// fits the pictures outward to whole pixels: a hair over would make it a pixel wider than asked.
    /// </summary>
    static double Clean(double value) => Math.Round(value, 6);
}
