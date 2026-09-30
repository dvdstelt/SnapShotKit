using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace SnapShotKit.Ui;

/// <summary>
/// The Lucide glyphs the design calls for, as path data on Lucide's own 24 by 24 grid.
///
/// Transcribed from lucide.dev rather than shipped as image assets, so they stay sharp at any size
/// and recolour with the interface. Every glyph is stroked, never filled, at stroke width 1.5:
/// the design system is explicit that thick icon strokes are wrong for it.
///
/// Rectangles from the original SVGs are written out as paths here, since Avalonia parses path data
/// but has no notion of an SVG rect element.
/// </summary>
public static class Lucide
{
    /// <summary>mouse-pointer-2. The select tool.</summary>
    public const string Select = "M4,4 L11.07,21 L13.58,13.61 L21,11.07 Z";

    /// <summary>arrow-up-right. The arrow tool.</summary>
    public const string Arrow = "M7,7 H17 V17 M7,17 L17,7";

    /// <summary>square. The box tool.</summary>
    public const string Box = "M5,3 H19 A2,2 0 0 1 21,5 V19 A2,2 0 0 1 19,21 H5 A2,2 0 0 1 3,19 V5 A2,2 0 0 1 5,3 Z";

    /// <summary>droplet. The blur tool.</summary>
    public const string Blur = "M12,22 A7,7 0 0 0 19,15 C19,13 18,11.1 16,9.5 "
        + "C14,7.9 12.5,5.5 12,3 C11.5,5.5 10,7.9 8,9.5 C6,11.1 5,13 5,15 A7,7 0 0 0 12,22 Z";

    /// <summary>type. The text tool.</summary>
    public const string Text = "M12,4 V20 M4,7 V4 H20 V7 M9,20 H6.5 M9,20 H15";

    /// <summary>hard-drive-download. Save to disk.</summary>
    public const string SaveToDisk = "M12,2 V10 M16,6 L12,10 L8,6 "
        + "M4,14 H20 A2,2 0 0 1 22,16 V20 A2,2 0 0 1 20,22 H4 A2,2 0 0 1 2,20 V16 A2,2 0 0 1 4,14 Z "
        + "M6,18 h0.01 M10,18 h0.01";

    /// <summary>square-pen. Open in editor.</summary>
    public const string OpenInEditor = "M12,3 H5 A2,2 0 0 0 3,5 V19 A2,2 0 0 0 5,21 H19 A2,2 0 0 0 21,19 V12 "
        + "M18.375,2.625 a1,1 0 0 1 3,3 L12.362,14.639 a2,2 0 0 1 -0.853,0.505 l-2.873,0.84 "
        + "a0.5,0.5 0 0 1 -0.62,-0.62 l0.84,-2.873 a2,2 0 0 1 0.506,-0.852 Z";

    /// <summary>clipboard-copy. Copy to clipboard.</summary>
    public const string CopyToClipboard = "M9,2 H15 A1,1 0 0 1 16,3 V5 A1,1 0 0 1 15,6 H9 A1,1 0 0 1 8,5 V3 A1,1 0 0 1 9,2 Z "
        + "M8,4 H6 A2,2 0 0 0 4,6 V20 A2,2 0 0 0 6,22 H8 "
        + "M16,4 H18 A2,2 0 0 1 20,6 V8 "
        + "M21,14 H11 M15,10 L11,14 L15,18";

    /// <summary>x. Cancel.</summary>
    public const string Cancel = "M18,6 L6,18 M6,6 L18,18";

    /// <summary>
    /// trash. Deleting a capture from disk.
    ///
    /// The plain one rather than trash-2, which rules the bin with two vertical lines. Those lines
    /// sit two units apart on the 24 unit grid, so on the badge that appears over a thumbnail they
    /// close up into a solid block and the whole glyph stops reading as a bin.
    /// </summary>
    public const string Delete = "M3,6 H21 M19,6 V20 A2,2 0 0 1 17,22 H7 A2,2 0 0 1 5,20 V6 "
        + "M8,6 V4 A2,2 0 0 1 10,2 H14 A2,2 0 0 1 16,4 V6";

    /// <summary>monitor. Whole screen.</summary>
    public const string WholeScreen = "M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H4 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z "
        + "M8,21 H16 M12,17 V21";

    /// <summary>circle with a one in it. The numbered marker, drawn rather than taken from the set, which has no numbered disc.</summary>
    public const string Step = "M12,3 A9,9 0 1 1 11.9,3 Z M10.6,9.6 L12.6,8.4 L12.6,15.6 M10.6,15.6 L14.6,15.6";

    /// <summary>chevron-down. Opens what is behind a field, such as the list of printers.</summary>
    public const string More = "M6,9 L12,15 L18,9";

    /// <summary>chevrons-down. Following something as it is scrolled.</summary>
    public const string Scroll = "M7,6 L12,11 L17,6 M7,13 L12,18 L17,13";

    /// <summary>scan. The four corners of a frame with nothing between them: the part left lit while the rest is dimmed.</summary>
    public const string Spotlight = "M3,7 V5 A2,2 0 0 1 5,3 H7 M17,3 H19 A2,2 0 0 1 21,5 V7 M21,17 V19 A2,2 0 0 1 19,21 H17 M7,21 H5 A2,2 0 0 1 3,19 V17 M9,9 H15 V15 H9 Z";

    /// <summary>pencil. Drawing by hand.</summary>
    public const string Pen = "M17,3 L21,7 L8,20 L3,21 L4,16 Z M14,6 L18,10";

    /// <summary>zoom-in. A lens over part of the picture.</summary>
    public const string Magnify = "M11,3 A8,8 0 1 1 10.9,3 Z M21,21 L16.7,16.7 M11,8 V14 M8,11 H14";

    /// <summary>plus. Zooming in.</summary>
    public const string Plus = "M5,12 H19 M12,5 V19";

    /// <summary>minus. Zooming out.</summary>
    public const string Minus = "M5,12 H19";

    /// <summary>scissors. Cutting a band out of the picture.</summary>
    public const string Cut = "M9,6 A3,3 0 1 1 3,6 A3,3 0 1 1 9,6 Z M8.12,8.12 L12,12 M20,4 L8.12,15.88 "
        + "M9,18 A3,3 0 1 1 3,18 A3,3 0 1 1 9,18 Z M14.8,14.8 L20,20";

    /// <summary>crop. Cropping a picture.</summary>
    public const string Crop = "M6,2 V16 A2,2 0 0 0 8,18 H22 M18,22 V8 A2,2 0 0 0 16,6 H2";

    /// <summary>frame. Resizing the canvas, which is not cropping any one picture and should not look like it.</summary>
    public const string Frame = "M22,6 H2 M22,18 H2 M6,2 V22 M18,2 V22";

    /// <summary>folder. The library.</summary>
    public const string Library = "M4,20 A2,2 0 0 1 2,18 V5 A2,2 0 0 1 4,3 H9 L12,6 H20 A2,2 0 0 1 22,8 V18 A2,2 0 0 1 20,20 Z";

    /// <summary>pin. Keeping something where it is: the strip up, or a capture at the front of it.</summary>
    public const string Pin = "M12,17 V22 M9,10.76 a2,2 0 0 1 -1.11,1.79 l-1.78,0.9 A2,2 0 0 0 5,15.24 V16 "
        + "a1,1 0 0 0 1,1 H18 a1,1 0 0 0 1,-1 V15.24 a2,2 0 0 0 -1.11,-1.79 l-1.78,-0.9 A2,2 0 0 1 15,10.76 V7 "
        + "a1,1 0 0 1 1,-1 a2,2 0 0 0 0,-4 H8 a2,2 0 0 0 0,4 a1,1 0 0 1 1,1 Z";

    /// <summary>link. Where a file is, rather than what is in it.</summary>
    public const string Location = "M10,13 a5,5 0 0 0 7.54,0.54 l3,-3 a5,5 0 0 0 -7.07,-7.07 l-1.72,1.71 "
        + "M14,11 a5,5 0 0 0 -7.54,-0.54 l-3,3 a5,5 0 0 0 7.07,7.07 l1.71,-1.71";

    /// <summary>undo-2. Taking the last change back.</summary>
    public const string Undo = "M9,14 L4,9 L9,4 M4,9 H14.5 A5.5,5.5 0 0 1 20,14.5 A5.5,5.5 0 0 1 14.5,20 H11";

    /// <summary>redo-2. Doing again what was just taken back.</summary>
    public const string Redo = "M15,14 L20,9 L15,4 M20,9 H9.5 A5.5,5.5 0 0 0 4,14.5 A5.5,5.5 0 0 0 9.5,20 H13";

    /// <summary>bring-to-front. Raising the selection over whatever it overlaps.</summary>
    public const string Forward = "M10,8 H14 A2,2 0 0 1 16,10 V14 A2,2 0 0 1 14,16 H10 A2,2 0 0 1 8,14 V10 A2,2 0 0 1 10,8 Z "
        + "M4,10 A2,2 0 0 1 2,8 V4 A2,2 0 0 1 4,2 H8 A2,2 0 0 1 10,4 "
        + "M14,20 A2,2 0 0 0 16,22 H20 A2,2 0 0 0 22,20 V16 A2,2 0 0 0 20,14";

    /// <summary>send-to-back. Lowering the selection under whatever it overlaps.</summary>
    public const string Backward = "M16,14 H20 A2,2 0 0 1 22,16 V20 A2,2 0 0 1 20,22 H16 A2,2 0 0 1 14,20 V16 A2,2 0 0 1 16,14 Z "
        + "M4,2 H8 A2,2 0 0 1 10,4 V8 A2,2 0 0 1 8,10 H4 A2,2 0 0 1 2,8 V4 A2,2 0 0 1 4,2 Z "
        + "M7,14 V15 A2,2 0 0 0 9,17 H10 M14,7 H15 A2,2 0 0 1 17,9 V10";

    /// <summary>check. A box that is ticked.</summary>
    public const string Check = "M20,6 L9,17 L4,12";

    /// <summary>
    /// Builds a glyph at a given size.
    ///
    /// A Viewbox rather than a stretched path, because Lucide's stroke width is expressed on the
    /// 24 unit grid: scaling the whole drawing scales the stroke with it, exactly as the browser
    /// does, where stretching the path alone would leave a 1.5 pixel stroke on a 17 pixel icon.
    /// </summary>
    public static Control Icon(string geometry, double size, IBrush stroke) => new Viewbox
    {
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Path
        {
            Data = Geometry.Parse(geometry),
            Width = 24,
            Height = 24,
            Stroke = stroke,
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round
        }
    };
}
