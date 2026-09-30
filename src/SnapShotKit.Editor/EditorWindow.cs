using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SnapShotKit.Contracts;
using SnapShotKit.Ui;

namespace SnapShotKit.Editor;

/// <summary>
/// The editor: a menu bar, the drawing tools across the top, the capture on a mat in the middle with
/// the styles and settings for whatever is in hand down its right, and the recent captures and a
/// status line along the bottom.
///
/// Commands live in the menus and settings live in the sidebar; nothing floats over the picture.
/// </summary>
public sealed class EditorWindow : Window
{
    /// <summary>The strip holds a generous number; the library is one click away for the rest.</summary>
    const int RecentCount = 30;

    /// <summary>
    /// The zoom steps the buttons, the keys and the wheel move between.
    ///
    /// A ladder rather than a percentage a notch: the sizes worth having are few, and landing on
    /// 100% exactly matters far more than being able to reach 87%. It stops at 400%, which is where
    /// the canvas stops.
    /// </summary>
    static readonly double[] ZoomStops = [0.1, 0.15, 0.25, 0.33, 0.5, 0.67, 1, 1.5, 2, 3, 4];

    readonly Stack<SnapshotDocument> undo = new();
    readonly Stack<SnapshotDocument> redo = new();

    /// <summary>Which copied object was last pasted here, and how many times, so each paste lands a step further along.</summary>
    (string Copy, int Times) pasted;
    readonly ThumbnailCache thumbnails = new();

    /// <summary>What the editor remembers between sessions, read once as the window opens.</summary>
    readonly EditorState state = EditorState.Load();

    readonly MenuBar menu;
    readonly ToolBand band;
    readonly RecentStrip recent;
    readonly Border mat;
    readonly ScrollViewer scroller;
    readonly Panel canvasHost = new();
    readonly TextBlock status;

    /// <summary>The mat's interior: the picture on its scroller, and the layer that floats over it.</summary>
    readonly Panel matLayer = new();

    /// <summary>
    /// What the mat shows when no capture is open.
    ///
    /// The window stays rather than closing itself. Deleting the capture on the canvas is an edit
    /// to a library, not a reason to take away the window somebody is working in, and the strip
    /// along the bottom is still full of captures to open.
    /// </summary>
    readonly Control nothing = NothingOnTheMat();

    /// <summary>
    /// What floats over the mat, which today is only the bar that confirms a canvas resize.
    ///
    /// A canvas rather than an ordinary panel, because a canvas asks for no size of its own however
    /// large or far out its children are placed. An ordinary panel hands its children's extent up
    /// the tree, where it becomes a size the window has to satisfy: the bar would then push the
    /// window wider, which would move the picture, which would move the bar.
    /// </summary>
    readonly Canvas floating = new();

    readonly Border confirmBar;

    /// <summary>The framed working surface, kept because a canvas drag has to place it by hand for as long as it lasts.</summary>
    Blueprint? framedCanvas;

    CancellationTokenSource thumbnailWork = new();

    /// <summary>
    /// The open capture, or nothing.
    ///
    /// Nothing is a real state rather than an impossible one: deleting the capture on the canvas
    /// leaves the editor with no document, and the window stays open around it. These three are
    /// assigned and cleared together, so anything that acts on a capture only has to ask once.
    /// </summary>
    Snapshot? snapshot;

    BlurCache? blurs;
    CanvasView? canvas;
    EditorTool tool = EditorTool.Arrow;

    bool dirty;
    bool closeApproved;

    /// <summary>
    /// The last panel edit, as "annotation id|property". Repeating the same edit on the same
    /// annotation coalesces into the undo step already recorded, so working a setting is one
    /// undoable action rather than a step per click.
    /// </summary>
    string? lastBandEdit;

    /// <summary>Where the framed canvas sat when a canvas drag began, in the mat's own coordinates.</summary>
    Point pinned;

    /// <summary>
    /// What the status line should say about the document opening next, instead of "Opened".
    ///
    /// Cleared as it is used, so it only ever describes the one open it was set for. A snapshot
    /// opened from the strip or the library needs no explanation; one that has just been made out
    /// of somebody's PNG does.
    /// </summary>
    string? openedNote;

    /// <param name="opened">
    /// The snapshot to open, or null for an editor with nothing on the canvas, which is what the
    /// panel menu and the application launcher open: the recent captures along the bottom and a
    /// clipboard to paste from are a better place to start than a library window in the way.
    ///
    /// Named for what it is rather than after the field it fills. The field can hold nothing, and a
    /// parameter of the same name would shadow it here: anything deferred from this constructor
    /// would read the capture the window opened with for as long as the window lived, long after it
    /// had been closed and disposed.
    /// </param>
    public EditorWindow(Snapshot? opened)
    {
        if (opened is not null)
        {
            snapshot = opened;
            blurs = new BlurCache(opened);
            canvas = new CanvasView(opened, blurs);
        }

        Title = opened is null ? "SnapShotKit" : $"SnapShotKit - {Path.GetFileName(opened.Path)}";

        // Room for the sidebar beside a screenshot of any ordinary width at a size worth looking at.
        Width = 1440;
        Height = 760;
        Background = Tokens.BgBrush;

        WireCanvas();

        menu = new MenuBar("SnapShotKit");
        BuildMenus();

        band = new ToolBand();
        WireBand();

        recent = new RecentStrip();
        recent.Chosen += OpenSnapshot;
        recent.CopyRequested += CopySnapshot;
        recent.CopyLocationRequested += CopyLocation;
        recent.DeleteRequested += (path, answered) => _ = DeleteSnapshotAsync(path, answered);
        recent.RemoveRequested += RemoveFromStrip;
        recent.PinRequested += PinToStrip;
        recent.PinnedChanged += PinStrip;

        status = Labels.Body(string.Empty, 12, Tokens.Neutral600Brush);

        scroller = new ScrollViewer { Content = canvasHost };

        // The bar that applies or abandons a canvas resize or a crop. It lives on the mat rather than in the
        // canvas, because the mat is the part of the window where nothing happens: a question about
        // the picture must not be asked on top of the picture.
        confirmBar = new Border
        {
            IsVisible = false,
            Background = Tokens.BgBrush,
            BorderBrush = Tokens.DividerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = Tokens.Radius,
            BoxShadow = Tokens.ShadowMd,
            Padding = new Thickness(Tokens.Space.S2),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = Tokens.Space.S2,
                Children =
                {
                    // Quiet answer first and the decisive one last, which is the order every other
                    // question in this application is asked in.
                    Buttons.Secondary("Cancel", null, () => canvas?.CancelFrame()),
                    Buttons.Primary("Apply", null, () => canvas?.ApplyFrame())
                }
            }
        };

        floating.Children.Add(confirmBar);

        matLayer.Children.Add(scroller);
        matLayer.Children.Add(floating);

        // The capture sits on a mat as a framed object, the way the design treats every figure:
        // hairline border, registration marks, a shallow shadow to lift it off the ground.
        mat = new Border
        {
            Background = Tokens.Neutral200Brush,
            Padding = new Thickness(Tokens.Space.S8),
            Child = matLayer
        };

        if (opened is null)
        {
            // The same state deleting the capture on the canvas leaves, and put there the same way.
            CloseDocument();
        }
        else
        {
            framedCanvas = ShowCanvas();
            SetZoom(null);
        }

        var layout = new DockPanel();

        DockPanel.SetDock(menu, Dock.Top);
        layout.Children.Add(menu);

        DockPanel.SetDock(band, Dock.Top);
        layout.Children.Add(band);

        var footer = new Border
        {
            Background = Tokens.BgBrush,
            BorderBrush = Tokens.DividerBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(Tokens.Space.S6, Tokens.Space.S1),
            Child = Footer()
        };

        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        recent.HoldWhileOver(footer);

        // The picture, the sidebar beside it and the strip below both. A grid rather than more of
        // the dock, so the strip is in one place whether or not it is pinned: pinned, the picture
        // and the sidebar stop above it; unpinned, they run to the bottom and the strip slides up
        // over them. Moving the strip between two parents instead would take its context menu
        // with it, and a popup moved to a new parent stops opening.
        //
        // The strip spans both columns, so it keeps the whole width of the window whether it is
        // docked or floating, and the sidebar stops above it rather than beside it.
        //
        // Clipped, because a strip waiting below the edge is only moved out of the way, not taken
        // out of the layout, and would otherwise be drawn over the status line.
        var middle = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("*,Auto"),
            ClipToBounds = true
        };

        Grid.SetColumn(band.Sidebar, 1);
        middle.Children.Add(mat);
        middle.Children.Add(band.Sidebar);

        // Along the foot of the picture only, not under the sidebar: its lowest settings are still
        // meant to be reachable without the strip coming up over them.
        Grid.SetRowSpan(recent.Handle, 2);
        middle.Children.Add(recent.Handle);

        Grid.SetRow(recent, 1);
        Grid.SetColumnSpan(recent, 2);
        middle.Children.Add(recent);

        LayOutStrip(state.Strip.Pinned);

        layout.Children.Add(middle);
        Content = layout;

        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;

        // A held key whose window goes away never reports being let go, and a hand left holding the
        // picture would then take the next click.
        Deactivated += (_, _) => { if (canvas is not null) canvas.Panning = false; };

        // On the mat rather than on the picture, so the wheel zooms anywhere over the working area
        // rather than only over whatever the picture happens to cover.
        mat.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);

        SetTool(EditorTool.Arrow);
        RefreshRecent();
        UpdateChrome();
    }

    /// <summary>The status line along the foot of the window, with the canvas size and the zoom at its right.</summary>
    Control Footer()
    {
        var row = new DockPanel();

        DockPanel.SetDock(band.ViewControls, Dock.Right);
        row.Children.Add(band.ViewControls);

        status.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(status);

        return row;
    }

    static Control NothingOnTheMat()
    {
        var heading = Labels.Heading("NOTHING OPEN", 13, 0.18, Tokens.Neutral600Brush);
        heading.HorizontalAlignment = HorizontalAlignment.Center;

        var hint = Labels.Body("Choose a capture from the strip along the bottom edge, press Print to take one, or Ctrl+V to paste a picture.",
            13, Tokens.Neutral500Brush);
        hint.HorizontalAlignment = HorizontalAlignment.Center;

        return new StackPanel
        {
            Spacing = Tokens.Space.S2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { heading, hint }
        };
    }

    /// <summary>
    /// Puts the editor back to holding nothing.
    ///
    /// What happens when the capture on the canvas is deleted. The document goes with its file
    /// rather than staying behind as unsaved work: it has nowhere left to be saved to, and keeping
    /// it would mean every capture opened afterwards had to step over a question about work the
    /// user has already thrown away.
    /// </summary>
    void CloseDocument()
    {
        canvasHost.Children.Clear();
        canvasHost.Children.Add(nothing);

        // Both hold full-resolution bitmaps in native memory the collector cannot see, so they are
        // released deliberately rather than left to finalisers.
        blurs?.Dispose();
        snapshot?.Dispose();

        snapshot = null;
        blurs = null;
        canvas = null;
        framedCanvas = null;

        undo.Clear();
        redo.Clear();
        lastBandEdit = null;
        dirty = false;

        // The drawing tools are about a capture, and there is none. The menus thin out on their
        // own, since their entries are built afresh each time they are opened.
        band.IsVisible = false;
        band.Sidebar.IsVisible = false;
        band.ViewControls.IsVisible = false;
        confirmBar.IsVisible = false;

        // Back to the state fitting leaves the mat in. A scroller that can scroll offers whatever
        // it holds infinite room, and the next capture opened into an empty editor is fitted: it
        // would have nothing finite to fit to.
        scroller.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        scroller.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;

        Title = "SnapShotKit";

        // Nothing to work on, so the captures to choose from are put in front of the user rather
        // than left below the edge for them to find.
        recent.Offer();
    }

    Blueprint ShowCanvas()
    {
        canvasHost.Children.Clear();

        var shell = new Border
        {
            Background = Tokens.BgBrush,
            BoxShadow = Tokens.ShadowSm,
            CornerRadius = Tokens.Radius,
            ClipToBounds = true,
            Child = canvas
        };

        var framed = new Blueprint
        {
            Child = shell,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        canvasHost.Children.Add(framed);
        return framed;
    }

    /// <summary>
    /// Holds the picture still for the length of a canvas drag.
    ///
    /// The working surface is centred on its mat, so one growing to the right would move half as
    /// far to the left, sliding the picture out from under the pointer that is sizing the canvas.
    /// Anchoring it where it already sits, and then following its own corner, keeps every pixel of
    /// the capture exactly where it is and leaves only the boundary moving. It goes back to being
    /// centred when the drag ends, which is also when it settles into whatever size it now needs.
    ///
    /// Usually there is nothing to follow: the surface only changes when the canvas is dragged
    /// clean out of it, and until then this holds the picture exactly where it already was.
    /// </summary>
    void PinCanvas()
    {
        if (framedCanvas is null)
        {
            return;
        }

        pinned = framedCanvas.Bounds.Position;

        framedCanvas.HorizontalAlignment = HorizontalAlignment.Left;
        framedCanvas.VerticalAlignment = VerticalAlignment.Top;
        framedCanvas.Margin = new Thickness(pinned.X, pinned.Y, 0, 0);
    }

    void MoveCanvas(Vector shift)
    {
        if (framedCanvas is not null)
        {
            framedCanvas.Margin = new Thickness(pinned.X + shift.X, pinned.Y + shift.Y, 0, 0);
        }
    }

    void UnpinCanvas()
    {
        if (framedCanvas is null)
        {
            return;
        }

        framedCanvas.Margin = default;
        framedCanvas.HorizontalAlignment = HorizontalAlignment.Center;
        framedCanvas.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>The gap between the working surface and the bar that confirms it.</summary>
    const double BarGap = 12;

    /// <summary>
    /// Puts the confirm bar on the mat, clear of the picture.
    ///
    /// Under the working surface where there is room for it, and beside or above it where there is
    /// not: a tall capture leaves no room below and plenty either side. It never sits on the
    /// picture, which is the whole reason it is here rather than inside the canvas.
    ///
    /// Called after every layout pass, so it follows the picture through a zoom, a resize of the
    /// window and every step of a drag. It assigns only when the answer has changed, since a margin
    /// set during layout starts another pass and would otherwise never settle.
    /// </summary>
    void PlaceConfirmBar()
    {
        if (canvas is null)
        {
            confirmBar.IsVisible = false;
            return;
        }

        confirmBar.IsVisible = canvas.IsFraming;

        if (!confirmBar.IsVisible || canvas.TranslatePoint(default, floating) is not { } corner)
        {
            return;
        }

        var surface = new Rect(corner, canvas.Bounds.Size);
        var bar = confirmBar.DesiredSize;
        var room = new Rect(floating.Bounds.Size);

        var middle = surface.Center.X - bar.Width / 2;
        var centre = surface.Center.Y - bar.Height / 2;

        var wanted = new[]
        {
            new Point(middle, surface.Bottom + BarGap),
            new Point(middle, surface.Y - BarGap - bar.Height),
            new Point(surface.Right + BarGap, centre),
            new Point(surface.X - BarGap - bar.Width, centre)
        };

        var at = wanted.FirstOrDefault(candidate => room.Contains(new Rect(candidate, bar)));

        // Nowhere on the mat is clear of the picture, which happens only when the picture fills it
        // in both directions. Under the foot of the surface, held inside the mat.
        if (at == default)
        {
            at = new Point(
                Math.Clamp(middle, 0, Math.Max(room.Width - bar.Width, 0)),
                Math.Clamp(surface.Bottom - bar.Height - BarGap, 0, Math.Max(room.Height - bar.Height, 0)));
        }

        // Only when it has actually moved. This runs after every layout pass, and a placement that
        // asks for another pass every time it runs is a layout that never settles.
        if (Moved(Canvas.GetLeft(confirmBar), at.X) || Moved(Canvas.GetTop(confirmBar), at.Y))
        {
            Canvas.SetLeft(confirmBar, at.X);
            Canvas.SetTop(confirmBar, at.Y);
        }
    }

    /// <summary>
    /// Whether a coordinate wants setting.
    ///
    /// A canvas coordinate that has never been set reads as not-a-number, and every comparison with
    /// that is false, including the one that would have noticed it needed a value.
    /// </summary>
    static bool Moved(double current, double wanted) => double.IsNaN(current) || Math.Abs(current - wanted) > 0.5;

    /// <summary>What a menu offers when there is no capture to offer it about.</summary>
    static readonly MenuEntry[] NoCapture = [MenuEntry.Note("No capture open")];

    /// <summary>
    /// The menus.
    ///
    /// Each menu's entries are built afresh every time it is opened, so a menu with nothing to act
    /// on says so rather than listing commands that would do nothing. The commands still guard
    /// themselves: the keys reach them too, and the keys are not rebuilt.
    /// </summary>
    void BuildMenus()
    {
        menu.Add("File", FileMenu);

        menu.Add("Edit", () => snapshot is null ? [MenuEntry.Item("Paste picture", "Ctrl+V", () => _ = PasteAsync())] :
        [
            MenuEntry.Item("Undo", "Ctrl+Z", Undo),
            MenuEntry.Item("Redo", "Ctrl+Shift+Z", Redo),
            MenuEntry.Separator,
            MenuEntry.Item("Copy", "Ctrl+C", CopySelected),
            MenuEntry.Item("Paste", "Ctrl+V", () => _ = PasteAsync()),
            MenuEntry.Item("Delete", "Del", () => canvas?.DeleteSelected()),
            MenuEntry.Item("Deselect", "Esc", () => canvas?.Select(null)),
            MenuEntry.Separator,
            MenuEntry.Item("Crop picture", "R", () => SetTool(EditorTool.Crop)),
            MenuEntry.Item("Canvas size…", null, () => _ = ResizeAsync(ResizeKind.Canvas)),
            MenuEntry.Item("Image size…", null, () => _ = ResizeAsync(ResizeKind.Image)),
            MenuEntry.Item("Fit canvas to pictures", null, FitCanvasToPictures),
            MenuEntry.Separator,
            MenuEntry.Item("Cut out a band", "X", () => SetTool(EditorTool.Cut)),
            MenuEntry.Item("Put every cut back", null, () => canvas?.Uncut(everywhere: true)),
            MenuEntry.Separator,
            MenuEntry.Item("Bring to front", "Ctrl+Shift+]", () => Arrange(Order.Front)),
            MenuEntry.Item("Bring forward", "Ctrl+]", () => Arrange(Order.Forward)),
            MenuEntry.Item("Send backward", "Ctrl+[", () => Arrange(Order.Backward)),
            MenuEntry.Item("Send to back", "Ctrl+Shift+[", () => Arrange(Order.Back)),
            MenuEntry.Separator,
            MenuEntry.Item("Flip horizontally", null, () => canvas?.Flip(horizontally: true)),
            MenuEntry.Item("Flip vertically", null, () => canvas?.Flip(horizontally: false)),
            MenuEntry.Item("Actual size", null, () => canvas?.RestorePictureSize())
        ]);

        menu.Add("Draw", () => snapshot is null ? NoCapture :
        [
            MenuEntry.Item("Select", "V", () => SetTool(EditorTool.Select)),
            MenuEntry.Item("Arrow", "A", () => SetTool(EditorTool.Arrow)),
            MenuEntry.Item("Box", "B", () => SetTool(EditorTool.Box)),
            MenuEntry.Item("Pen", "P", () => SetTool(EditorTool.Pen)),
            MenuEntry.Item("Blur", "L", () => SetTool(EditorTool.Blur)),
            MenuEntry.Item("Magnify", "G", () => SetTool(EditorTool.Magnify)),
            MenuEntry.Item("Take a colour from the picture", "I", PickColour),
            MenuEntry.Item("Spotlight", "O", () => SetTool(EditorTool.Spotlight)),
            MenuEntry.Item("Text", "T", () => SetTool(EditorTool.Text)),
            MenuEntry.Item("Numbered marker", "N", () => SetTool(EditorTool.Step)),
            MenuEntry.Separator,
            MenuEntry.Item("New line in text", "Shift+Enter", () => { }),
            MenuEntry.Item("Finish text", "Enter", () => canvas?.CommitEdit())
        ]);

        menu.Add("View", () => snapshot is null ? NoCapture :
        [
            MenuEntry.Item("Zoom in", "Ctrl++", () => StepZoom(1)),
            MenuEntry.Item("Zoom out", "Ctrl+-", () => StepZoom(-1)),
            MenuEntry.Separator,
            MenuEntry.Item("Fit to window", "Ctrl+0", () => SetZoom(null)),
            MenuEntry.Separator,
            MenuEntry.Item("Move the picture", "Space and drag", () => { }),
            MenuEntry.Separator,
            MenuEntry.Item("50%", null, () => SetZoom(0.5)),
            MenuEntry.Item("100%", null, () => SetZoom(1)),
            MenuEntry.Item("200%", null, () => SetZoom(2)),
            MenuEntry.Item("400%", null, () => SetZoom(4))
        ]);

        menu.Add("Library", () =>
        [
            MenuEntry.Item("Open library", "Ctrl+L", OpenLibrary),
            MenuEntry.Separator,
            MenuEntry.Item(recent.Pinned ? "Let the recent strip hide" : "Keep the recent strip up", null,
                () => PinStrip(!recent.Pinned)),
            .. state.Strip.RemovedCaptures.Count == 0
                ? Array.Empty<MenuEntry>()
                : [MenuEntry.Item("Put removed captures back on the strip", null, RestoreStrip)]
        ]);

        menu.Add("Help", () =>
        [
            MenuEntry.Item("Snapshots folder", null, () => Report(SnapShotKitPaths.Snapshots)),
            MenuEntry.Item("Exports folder", null, () => Report(SnapShotKitPaths.Exports))
        ]);
    }

    /// <summary>
    /// The File menu.
    ///
    /// Starting a canvas, opening one and closing the window make sense with an empty editor.
    /// Saving, exporting, copying and printing do not, and are left out rather than listed and
    /// refused.
    /// </summary>
    IReadOnlyList<MenuEntry> FileMenu()
    {
        List<MenuEntry> entries =
        [
            MenuEntry.Item("New", "Ctrl+N", () => _ = NewBlankAsync()),
            MenuEntry.Item("Open…", "Ctrl+O", OpenLibrary),
            MenuEntry.Item("Open image…", "Ctrl+Shift+O", () => _ = OpenImageAsync()),
            MenuEntry.Separator
        ];

        if (snapshot is not null)
        {
            entries.AddRange(
            [
                MenuEntry.Item("Save", "Ctrl+S", Save),
                MenuEntry.Item("Save as…", "Ctrl+Shift+S", () => _ = SaveAsAsync()),
                MenuEntry.Separator,
                MenuEntry.Item("Export…", "Ctrl+E", () => _ = ExportAsync()),
                MenuEntry.Item("Copy to clipboard", canvas?.Selected is null ? "Ctrl+C" : null, CopyToClipboard),
                MenuEntry.Item("Print…", "Ctrl+P", () => _ = PrintAsync()),
                MenuEntry.Separator
            ]);
        }

        entries.Add(MenuEntry.Item("Close", "Ctrl+W", Close));
        return entries;
    }

    void WireBand()
    {
        band.ToolChosen += SetTool;
        band.UndoRequested += Undo;
        band.RedoRequested += Redo;
        band.BackwardRequested += () => Arrange(Order.Backward);
        band.ForwardRequested += () => Arrange(Order.Forward);

        band.StyleChosen += ApplyStyle;

        // Every setting below writes to the capture on the canvas, and the band is not shown when
        // there is none. The guards are the brace to that belt: an event that arrives anyway is
        // dropped rather than reaching for a document that is not there.
        band.CutDirectionChosen += axis =>
        {
            if (canvas is null) return;

            canvas.Defaults.CutDirection = axis;
            UpdateChrome();
        };

        band.ColourChosen += ApplyColour;
        band.PickColourRequested += PickColour;

        band.WeightChosen += weight =>
        {
            if (canvas is null) return;

            if (BandTarget() == EditorTool.Box)
            {
                canvas.Defaults.BoxBorderThickness = weight;
                Apply<BoxAnnotation>("weight", box => box.BorderThickness = weight);
            }
            else if (BandTarget() == EditorTool.Pen)
            {
                canvas.Defaults.PenThickness = weight;
                Apply<PenAnnotation>("weight", pen => pen.Thickness = weight);
            }
            else
            {
                canvas.Defaults.ArrowThickness = weight;
                Apply<ArrowAnnotation>("weight", arrow => arrow.Thickness = weight);
            }
        };

        band.HeadsChosen += heads =>
        {
            if (canvas is null) return;

            canvas.Defaults.ArrowHeads = heads;
            Apply<ArrowAnnotation>("head", arrow => arrow.Heads = heads);
        };

        band.ShapeChosen += ellipse =>
        {
            if (canvas is null) return;

            canvas.Defaults.BoxEllipse = ellipse;
            Apply<BoxAnnotation>("shape", box => box.Ellipse = ellipse);
        };

        band.LensChosen += zoom =>
        {
            if (canvas is null) return;

            canvas.Defaults.MagnifyZoom = zoom;
            Apply<MagnifyAnnotation>("zoom", magnify => magnify.Zoom = zoom);
        };

        band.DimChosen += amount =>
        {
            if (canvas is null) return;

            canvas.Defaults.SpotlightDim = amount;
            Apply<SpotlightAnnotation>("dim", spotlight => spotlight.Dim = amount);
        };

        band.HideChosen += mode =>
        {
            if (canvas is null) return;

            canvas.Defaults.HideMode = mode;
            Apply<BlurAnnotation>("hide", blur => blur.Mode = mode);
        };

        band.FillChosen += kind =>
        {
            if (canvas is null) return;

            var filled = kind is not BoxFill.None;
            var faded = kind is BoxFill.Gradient;

            canvas.Defaults.BoxFilled = filled;
            canvas.Defaults.BoxGradient = faded;

            // Turning a fill off keeps the colour it had, so turning it back on restores it rather
            // than starting over at the default. A gradient keeps the fill colour as the one it
            // starts from, so a solid black box made a gradient is black fading out.
            Apply<BoxAnnotation>("fill", box =>
            {
                box.FillColor = filled
                    ? (box.HasFill ? box.FillColor : canvas.Defaults.BoxFillColor)
                    : string.Empty;

                box.GradientTo = faded
                    ? (box.HasGradient ? box.GradientTo : canvas.Defaults.BoxGradientTo)
                    : string.Empty;

                if (faded && !box.HasGradient)
                {
                    box.GradientAngle = canvas.Defaults.BoxGradientAngle;
                }
            });

            UpdateChrome();
        };

        band.BorderChosen += bordered =>
        {
            if (canvas is null) return;

            canvas.Defaults.BoxBordered = bordered;
            Apply<BoxAnnotation>("border", box => box.HasBorder = bordered);

            // The border's colour and weight come and go with it.
            UpdateChrome();
        };

        band.GradientToChosen += to =>
        {
            if (canvas is null) return;

            canvas.Defaults.BoxGradientTo = to;
            Apply<BoxAnnotation>("gradient-to", box => box.GradientTo = to);
        };

        band.GradientAngleChosen += angle =>
        {
            if (canvas is null) return;

            canvas.Defaults.BoxGradientAngle = angle;
            Apply<BoxAnnotation>("gradient-angle", box => box.GradientAngle = angle);
        };

        band.FillColourChosen += fill =>
        {
            if (canvas is null) return;

            canvas.Defaults.BoxFillColor = fill;
            Apply<BoxAnnotation>("fill-colour", box => box.FillColor = fill);
        };

        band.BlurChosen += strength =>
        {
            if (canvas is null) return;

            canvas.Defaults.BlurStrength = strength;
            Apply<BlurAnnotation>("strength", blur => blur.Strength = strength);
        };

        band.TextSizeChosen += size =>
        {
            if (canvas is null) return;

            canvas.Defaults.TextSize = size;
            Apply<TextAnnotation>("size", text => text.FontSize = size);
        };

        band.TextBackChosen += backed =>
        {
            if (canvas is null) return;

            canvas.Defaults.TextBackgrounded = backed;

            Apply<TextAnnotation>("background", text => text.Background = backed
                ? (text.HasBackground ? text.Background : canvas.Defaults.TextBackgroundColor)
                : string.Empty);

            UpdateChrome();
        };

        band.TailChosen += tailed =>
        {
            if (canvas is null) return;

            canvas.Defaults.TextTailed = tailed;

            // A tail is drawn in the plate's colour, so asking for one asks for a plate as well.
            if (tailed)
            {
                canvas.Defaults.TextBackgrounded = true;
            }

            Apply<TextAnnotation>("callout", text =>
            {
                if (!tailed)
                {
                    text.HasTail = false;
                    return;
                }

                if (!text.HasBackground)
                {
                    text.Background = canvas.Defaults.TextBackgroundColor;
                }

                text.PointSomewhere();
            });

            UpdateChrome();
        };

        band.TextBackColourChosen += background =>
        {
            if (canvas is null) return;

            canvas.Defaults.TextBackgroundColor = background;
            Apply<TextAnnotation>("background-colour", text => text.Background = background);
        };

        band.StepNumberChosen += number => Apply<StepAnnotation>("number", step => step.Number = number);

        band.StepSizeChosen += diameter =>
        {
            if (canvas is null) return;

            canvas.Defaults.StepDiameter = diameter;
            Apply<StepAnnotation>("size", step => step.Diameter = diameter);
        };

        // The canvas keeps its top-left corner when it is given a size outright. A typed width says
        // how wide, not which way to grow, and growing from the corner already on screen is the
        // answer that needs no explaining. Nothing is applied yet: the fields propose, exactly as
        // dragging an edge does, and the resize is confirmed as a whole.
        band.CanvasWidthChosen += width => canvas?.ProposeCanvasSize(width, null);
        band.CanvasHeightChosen += height => canvas?.ProposeCanvasSize(null, height);
        band.CanvasFitRequested += FitCanvasToPictures;

        // The readout opens a resize, and a second click on it backs out of one, the same as
        // clicking an active tool would if tools could be let go of.
        band.CanvasResizeRequested += () =>
        {
            if (canvas is null)
            {
                return;
            }

            if (canvas.IsResizingCanvas)
            {
                canvas.CancelFrame();
            }
            else
            {
                SetTool(EditorTool.Canvas);
            }
        };

        band.PictureFlipRequested += horizontally => canvas?.Flip(horizontally);
        band.PictureCropRequested += () => SetTool(EditorTool.Crop);
        band.PictureUncutRequested += () => canvas?.Uncut(everywhere: false);
        band.WholePictureRequested += () => canvas?.ProposeWholePicture();
        band.PictureSizeRestoreRequested += () => canvas?.RestorePictureSize();

        band.ZoomStepped += direction => StepZoom(direction);
        band.ZoomFitRequested += () => SetZoom(null);
    }

    /// <summary>
    /// Hands the canvas back to the pictures, undoing whatever crop, padding or size it was given.
    ///
    /// A proposal while the canvas is being resized, and an edit in its own right otherwise, since
    /// the menu offers it whatever tool happens to be in hand. The view owns both, because it owns
    /// what is being negotiated.
    /// </summary>
    void FitCanvasToPictures() => canvas?.FitCanvasToPictures();

    /// <summary>Asks for a new size for the canvas or the whole image, and makes it one undoable step.</summary>
    async Task ResizeAsync(ResizeKind kind)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        var area = snapshot.Document.Canvas;
        var request = await ResizeDialog.AskAsync(this, new PixelSize(area.Width, area.Height), kind);

        if (request is null || canvas is null)
        {
            return;
        }

        switch (request)
        {
            case CanvasSizeRequest sized:
                canvas.SetCanvasSize(sized.Width, sized.Height, sized.Column, sized.Row);
                break;

            case ImageSizeRequest scaled:
                canvas.SetImageSize(scaled.Width, scaled.Height, scaled.Resampling);
                break;
        }

        Report($"Resized to {request.Width} × {request.Height}");
    }

    /// <summary>
    /// Takes a ready-made look, for the next annotation drawn and for the selected one.
    ///
    /// The same two places every other setting in the sidebar lands in, and one undoable step for the
    /// whole look rather than one per property it happens to cover.
    /// </summary>
    void ApplyStyle(AnnotationStyle style)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        canvas.Defaults.Adopt(style.Look);

        if (canvas.Selected is { } target && target.GetType() == style.Look.GetType())
        {
            var edit = $"{target.Id}|style {style.Name}";
            if (edit != lastBandEdit)
            {
                Record();
                lastBandEdit = edit;
            }

            target.AdoptStyle(style.Look);

            // A look changed while text is being typed has to reach the editor too, or the words
            // keep the old colour until the edit ends.
            canvas.RefreshEditing();

            dirty = true;
            canvas.InvalidateVisual();
        }

        UpdateChrome();
    }

    /// <summary>Which tool's settings the sidebar is currently showing, which is the selection's kind when there is one.</summary>
    EditorTool BandTarget() => canvas?.Selected switch
    {
        ArrowAnnotation => EditorTool.Arrow,
        BoxAnnotation => EditorTool.Box,
        BlurAnnotation => EditorTool.Blur,
        SpotlightAnnotation => EditorTool.Spotlight,
        PenAnnotation => EditorTool.Pen,
        MagnifyAnnotation => EditorTool.Magnify,
        TextAnnotation => EditorTool.Text,
        StepAnnotation => EditorTool.Step,
        ImageAnnotation => EditorTool.Select,
        _ => tool
    };

    /// <summary>Edits the selection when it is of the given kind, coalescing repeats of the same setting into one undo step.</summary>
    void Apply<T>(string property, Action<T> change) where T : Annotation
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        if (canvas.Selected is not T target)
        {
            return;
        }

        var edit = $"{target.Id}|{property}";
        if (edit != lastBandEdit)
        {
            Record();
            lastBandEdit = edit;
        }

        change(target);

        // A style change made while text is being typed has to reach the editor too, or the words
        // keep the old size and colour until the edit ends.
        canvas.RefreshEditing();

        dirty = true;
        canvas.InvalidateVisual();
        UpdateChrome();
    }

    void WireCanvas()
    {
        if (canvas is null)
        {
            return;
        }

        canvas.BeforeChange += Record;
        canvas.Abandoned += () => { if (undo.Count > 0) undo.Pop(); };
        canvas.Changed += () => { dirty = true; UpdateChrome(); };
        canvas.SelectionChanged += () => { lastBandEdit = null; UpdateChrome(); };

        canvas.ColourPicked += colour =>
        {
            ApplyColour(colour);
            UpdateChrome();
            Report($"Took {colour} from the picture");
        };
        canvas.ZoomChanged += () => band.ShowZoom(canvas.EffectiveScale);
        canvas.CanvasResizeStarted += PinCanvas;
        canvas.CanvasResizeMoved += MoveCanvas;
        canvas.CanvasResizeEnded += UnpinCanvas;
        canvas.CanvasProposalChanged += UpdateChrome;
        canvas.LayoutUpdated += (_, _) => PlaceConfirmBar();

        // Dragging the picture to the right looks further left, which is what taking the movement
        // off the offset does.
        canvas.Panned += delta => scroller.Offset -= delta;

        // Applied or abandoned, the mode is done with. Select is where it hands back to, since the
        // thing just resized is the picture rather than anything on it.
        canvas.CanvasResizeFinished += () => SetTool(EditorTool.Select);
    }

    /// <summary>Takes an undo snapshot. Anything newly done invalidates whatever had been undone.</summary>
    void Record()
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        lastBandEdit = null;
        undo.Push(snapshot.Document.Copy());
        redo.Clear();
    }

    /// <summary>
    /// Sets the zoom, or null to fit.
    ///
    /// The scroll bars are turned off while fitting. That is what makes fitting work at all: a
    /// scroll viewer offers infinite room in any direction it can scroll, and a canvas measured
    /// against infinity has nothing to fit to.
    /// </summary>
    void SetZoom(double? zoom, Point? anchor = null)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        var bars = zoom is null
            ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;

        scroller.HorizontalScrollBarVisibility = bars;
        scroller.VerticalScrollBarVisibility = bars;

        // Which bit of the picture is under the anchor now, so that the same bit can be put back
        // under it afterwards.
        var held = anchor is { } point && scroller.TranslatePoint(point, canvas) is { } onCanvas
            ? canvas.ToImagePoint(onCanvas)
            : (Point?)null;

        canvas.Zoom = zoom;
        band.ShowZoom(zoom ?? canvas.EffectiveScale);

        if (held is { } image && anchor is { } stay)
        {
            KeepUnderPointer(image, stay);
        }
    }

    /// <summary>
    /// Scrolls so that a point of the picture lands back under the pointer.
    ///
    /// Zooming about the middle of the viewport is the wrong answer for a screenshot: the thing
    /// being looked at is under the pointer, which is exactly where it should still be afterwards.
    /// </summary>
    void KeepUnderPointer(Point image, Point anchor)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        // The new size and the new scroll extent have to exist before anything can be measured
        // against them, and the layout pass would otherwise not run until after this returns.
        scroller.UpdateLayout();

        if (canvas.TranslatePoint(canvas.ToViewPoint(image), scroller) is not { } landed)
        {
            return;
        }

        scroller.Offset += new Vector(landed.X - anchor.X, landed.Y - anchor.Y);
    }

    /// <summary>
    /// Moves one rung up or down the ladder from wherever the picture is now.
    ///
    /// From the scale in use rather than from the last one asked for, so the first step out of
    /// fitting goes to the nearest sensible size rather than jumping to whatever was set last.
    /// </summary>
    void StepZoom(int direction, Point? anchor = null)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        var current = canvas.EffectiveScale;

        var next = direction > 0
            ? ZoomStops.FirstOrDefault(stop => stop > current + 0.001, ZoomStops[^1])
            : ZoomStops.LastOrDefault(stop => stop < current - 0.001, ZoomStops[0]);

        SetZoom(next, anchor);
    }

    /// <summary>
    /// The wheel zooms about the pointer.
    ///
    /// Taken before the scroll viewer sees it, which is why the handler is tunnelled: the viewer
    /// treats a wheel as a scroll and marks it handled, and a bubbling handler would never run.
    /// Shift is left alone, so the viewer still has a wheel gesture of its own for panning across a
    /// picture too big to fit.
    /// </summary>
    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Delta.Y == 0)
        {
            return;
        }

        StepZoom(e.Delta.Y > 0 ? 1 : -1, e.GetPosition(scroller));
        e.Handled = true;
    }

    void SetTool(EditorTool selected)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        // With nothing selected and no capture, there is no telling which picture was meant, and
        // a crop tool that opened on none would be a mode with nothing in it.
        if (selected == EditorTool.Crop && canvas.CropTarget() is null)
        {
            Report("Select the picture to crop first");
            return;
        }

        tool = selected;

        // Picking the canvas or crop tool opens a resize, and leaving it abandons one that was
        // never applied. The view owns that, because it owns what is being negotiated.
        canvas.Tool = selected;

        canvas.Focus();
        UpdateChrome();
    }

    /// <summary>
    /// Sets the colour of whatever the sidebar is showing: the selection when there is one, and the
    /// tool in hand, for what it draws next, when there is not. The swatches and the eyedropper
    /// both end here, so a colour taken off the picture behaves exactly like one picked from the row.
    /// </summary>
    void ApplyColour(string colour)
    {
        if (canvas is null) return;

        switch (BandTarget())
        {
            case EditorTool.Box:
                canvas.Defaults.BoxBorderColor = colour;
                Apply<BoxAnnotation>("colour", box => box.BorderColor = colour);
                break;

            case EditorTool.Text:
                canvas.Defaults.TextColor = colour;
                Apply<TextAnnotation>("colour", text => text.Color = colour);
                break;

            case EditorTool.Step:
                canvas.Defaults.StepColor = colour;
                Apply<StepAnnotation>("colour", step => step.Color = colour);
                break;

            case EditorTool.Pen:
                canvas.Defaults.PenColor = colour;
                Apply<PenAnnotation>("colour", pen => pen.Color = colour);
                break;

            default:
                canvas.Defaults.ArrowColor = colour;
                Apply<ArrowAnnotation>("colour", arrow => arrow.Color = colour);
                break;
        }
    }

    /// <summary>
    /// Arms the eyedropper: the next click on the canvas takes the colour under it.
    ///
    /// Only where a colour would go anywhere. With a tool or a selection that has no colour to set,
    /// a blur or a lens, the click would take a colour and do nothing with it.
    /// </summary>
    void PickColour()
    {
        if (canvas is null)
        {
            return;
        }

        if (BandTarget() is not (EditorTool.Arrow or EditorTool.Box or EditorTool.Text or EditorTool.Step or EditorTool.Pen))
        {
            Report("Nothing here takes a colour. Choose an arrow, box, pen, text or marker first.");
            return;
        }

        canvas.PickingColour = true;
        Report("Click the picture to take a colour from it. Esc to cancel.");
    }

    /// <summary>
    /// Moves the selection through the stacking order.
    ///
    /// The layer list is the stacking order, so this is a move within it. Drawing something puts it
    /// on top, which is right almost always and wrong often enough to need a way out.
    ///
    /// Nothing drawn goes underneath every picture. The capture used to be a backdrop that "back"
    /// could never get behind, and now that it is a layer the bottom of the list is below it: an
    /// arrow sent there is an arrow nobody sees again, and a blur sent there has no picture under
    /// it left to blur, so what it was hiding comes out in the export as plain as it was taken.
    /// Between two pictures is still somewhere to be, which is how a blur hides one and not the
    /// other.
    /// </summary>
    void Arrange(Order order)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        if (canvas.Selected is not { } target)
        {
            return;
        }

        var layers = snapshot.Document.Layers;
        var at = layers.IndexOf(target);

        var to = order switch
        {
            Order.Front => layers.Count - 1,
            Order.Back => 0,
            Order.Forward => Math.Min(at + 1, layers.Count - 1),
            _ => Math.Max(at - 1, 0)
        };

        if (at < 0)
        {
            return;
        }

        var arranged = layers.ToList();
        arranged.RemoveAt(at);
        arranged.Insert(to, target);
        KeepPicturesUnderneath(arranged);

        if (arranged.SequenceEqual(layers))
        {
            return;
        }

        Record();

        layers.Clear();
        layers.AddRange(arranged);

        dirty = true;
        canvas.InvalidateVisual();
        UpdateChrome();
    }

    /// <summary>
    /// Lifts whatever has ended up below every picture to just above the lowest one, in the order
    /// it was in.
    ///
    /// Done to the order a move comes to rather than to where the move may go, because a picture
    /// raised off the bottom strands what was above it just as surely as an arrow sent to the back
    /// strands itself.
    /// </summary>
    static void KeepPicturesUnderneath(List<Annotation> layers)
    {
        var lowest = layers.FindIndex(layer => layer is ImageAnnotation);

        if (lowest <= 0)
        {
            return;
        }

        var stranded = layers.GetRange(0, lowest);
        layers.RemoveRange(0, lowest);
        layers.InsertRange(1, stranded);
    }

    void Undo() => Step(undo, redo);

    void Redo() => Step(redo, undo);

    /// <summary>Moves one step between the two histories, which is the same operation in both directions.</summary>
    void Step(Stack<SnapshotDocument> from, Stack<SnapshotDocument> to)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        if (from.Count == 0)
        {
            return;
        }

        to.Push(snapshot.Document.Copy());

        var previous = from.Pop();
        snapshot.Document.Layers.Clear();
        snapshot.Document.Layers.AddRange(previous.Layers);

        // The canvas is part of the document too. Restoring only the layers would undo a resize
        // by leaving the canvas where it was put. Whether it was sized by hand goes with it, or
        // undoing a resize would leave the canvas refusing to follow the pictures for a size
        // nobody had set any more. Crops and cuts are on the pictures, so they came back with them.
        snapshot.Document.Canvas = previous.Canvas;
        snapshot.Document.ManualCanvas = previous.ManualCanvas;

        lastBandEdit = null;
        dirty = true;

        canvas.Select(null);

        // A resize being negotiated is pointed at the restored canvas rather than left describing
        // the one that has just been stepped away from. Undo is reachable from the keys, the band
        // and the menu while the mode is open, and a proposal is not in the history at all.
        canvas.SeedResize();
        canvas.CanvasResized();
        UpdateChrome();
    }

    void Save()
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        canvas.CommitEdit();

        try
        {
            snapshot.Save();
            dirty = false;
            RefreshRecent();
            Report($"Saved {Path.GetFileName(snapshot.Path)}");
        }
        catch (Exception exception)
        {
            Report($"Could not save: {exception.Message}");
        }
    }

    async Task SaveAsAsync()
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save snapshot as",
            SuggestedFileName = Path.GetFileName(snapshot.Path),
            DefaultExtension = "ssk",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(SnapShotKitPaths.Snapshots),
            FileTypeChoices = [new FilePickerFileType("SnapShotKit snapshot") { Patterns = ["*.ssk"] }]
        });

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            snapshot.SaveAs(path);
            dirty = false;
            RefreshRecent();
            UpdateChrome();
            Report($"Saved {Path.GetFileName(path)}");
        }
        catch (Exception exception)
        {
            Report($"Could not save: {exception.Message}");
        }
    }

    /// <summary>
    /// Asks how the page should look, then prints it, or writes it out as a PDF.
    ///
    /// Rendered once, before the dialog opens, and that same picture is what the dialog shows on
    /// its sheet and what goes to the printer: what was seen is what comes out. Flattened onto
    /// white, because paper is, and a transparent margin would otherwise be left to the PDF reader
    /// or the printer to fill with whatever it thinks nothing looks like.
    ///
    /// The settings are remembered as soon as they are chosen, the same as an export's, so a job
    /// the printer refuses does not also lose the paper and the margins just set.
    /// </summary>
    async Task PrintAsync()
    {
        if (snapshot is null || canvas is null || blurs is null)
        {
            return;
        }

        canvas.CommitEdit();

        var png = Export.ToPng(snapshot, blurs, Colors.White);
        var title = Path.GetFileNameWithoutExtension(snapshot.Path);

        PrintRequest? request;

        using (var stream = new MemoryStream(png))
        using (var picture = new Avalonia.Media.Imaging.Bitmap(stream))
        {
            request = await PrintDialog.AskAsync(this, state.Print, picture);
        }

        if (request is null)
        {
            return;
        }

        state.RememberPrint(request.Settings);

        try
        {
            var pdf = Printing.ToPdf(png, request.Layout, title);

            if (request.Printer is { } printer)
            {
                await Printing.SendAsync(pdf, printer, request.Copies, request.Settings, title);
                Report(request.Copies == 1 ? $"Sent to {printer}" : $"Sent {request.Copies} copies to {printer}");
                return;
            }

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the page as PDF",
                SuggestedFileName = title + ".pdf",
                DefaultExtension = "pdf",
                SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(SnapShotKitPaths.Exports),
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }]
            });

            if (file?.TryGetLocalPath() is { } path)
            {
                await File.WriteAllBytesAsync(path, pdf);
                Report($"Saved {Path.GetFileName(path)}");
            }
        }
        catch (Exception exception)
        {
            Report($"Printing failed: {exception.Message}");
        }
    }

    /// <summary>
    /// Asks what the file should be, then where it goes, then writes it.
    ///
    /// The settings are remembered as soon as they are chosen rather than once the file is written,
    /// so a picker closed by mistake does not also lose the format and quality just set.
    /// </summary>
    async Task ExportAsync()
    {
        if (snapshot is null || canvas is null || blurs is null)
        {
            return;
        }

        canvas.CommitEdit();

        if (await ExportDialog.AskAsync(this, state.Export, snapshot.OriginFolder) is not { } settings)
        {
            return;
        }

        state.RememberExport(settings);

        // Exports belong with the user's pictures by default, not beside the working document. An
        // imported snapshot can also be sent back where its picture came from, which for somebody
        // working through a folder of images is the only folder that matters.
        var folder = settings.Folder == ExportFolder.Origin && snapshot.OriginFolder is { } origin
            ? origin
            : SnapShotKitPaths.Exports;

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception)
        {
            // Only decides where the picker opens. Somewhere is better than nowhere, and the picker
            // falls back on its own.
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Export as {settings.Extension.ToUpperInvariant()}",
            SuggestedFileName = Path.GetFileNameWithoutExtension(snapshot.Path) + "." + settings.Extension,
            DefaultExtension = settings.Extension,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder),
            FileTypeChoices =
            [
                new FilePickerFileType(settings.Extension.ToUpperInvariant())
                {
                    Patterns = [$"*.{settings.Extension}"]
                }
            ]
        });

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            Export.ToFile(snapshot, blurs, path, settings);
            Report($"Exported {Path.GetFileName(path)}");
        }
        catch (Exception exception)
        {
            Report($"Export failed: {exception.Message}");
        }
    }

    /// <summary>Copies the annotated capture, which is what is on screen rather than the untouched original.</summary>
    void CopyToClipboard()
    {
        if (snapshot is null || canvas is null || blurs is null)
        {
            return;
        }

        canvas.CommitEdit();

        try
        {
            var png = Export.ToPng(snapshot, blurs);

            Report(WaylandClipboard.TryCopyPng(png, out var error)
                ? "Copied to the clipboard"
                : $"Could not copy: {error}");
        }
        catch (Exception exception)
        {
            Report($"Could not copy: {exception.Message}");
        }
    }

    /// <summary>
    /// Copies the selected object, to be pasted back as many times as it is wanted.
    ///
    /// The object itself rather than a picture of it, so what is pasted is an arrow that can still
    /// be bent and recoloured. Nothing else can use that, so another application pasting after this
    /// finds nothing; Ctrl+C with nothing selected is still how the picture is copied for them.
    /// </summary>
    void CopySelected()
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        canvas.CommitEdit();

        if (canvas.Selected is not { } selected)
        {
            Report("Nothing selected to copy. Select something first, or press Ctrl+C with nothing selected to copy the whole picture.");
            return;
        }

        var copied = new ObjectClipboard.Copied
        {
            From = snapshot.Path,
            Annotation = selected.Copy(),
            Picture = selected is ImageAnnotation picture ? snapshot.PngOf(picture.Source) : null
        };

        Report(ObjectClipboard.TryCopy(copied, out var error)
            ? $"Copied the {NameOf(selected)}. Ctrl+V pastes it, as often as you like."
            : $"Could not copy: {error}");
    }

    static string NameOf(Annotation annotation) => annotation switch
    {
        ArrowAnnotation => "arrow",
        BoxAnnotation => "box",
        BlurAnnotation => "blur",
        SpotlightAnnotation => "spotlight",
        PenAnnotation => "drawing",
        MagnifyAnnotation => "lens",
        TextAnnotation => "text",
        StepAnnotation => "marker",
        _ => "picture"
    };

    /// <summary>
    /// Pastes a copied object, a step further along each time the same copy is pasted.
    ///
    /// Into the snapshot it came from, even the first paste stands clear of the original, since a
    /// copy exactly on top of what it copied looks like nothing happened. Into another it lands
    /// where the original stood, which is the one place worth guessing.
    /// </summary>
    void PasteObject(ObjectClipboard.Copied copied)
    {
        if (snapshot is null || canvas is null)
        {
            return;
        }

        var annotation = copied.Annotation;

        if (annotation is ImageAnnotation picture)
        {
            if (copied.Picture is null)
            {
                Report("Could not paste: the copied picture came without its pixels.");
                return;
            }

            try
            {
                picture.Source = snapshot.AddImage(copied.Picture);
            }
            catch (Exception exception)
            {
                Report($"Could not paste: {exception.Message}");
                return;
            }

            // A picture is picked up only by the select tool, and the next thing done with a
            // pasted one is nearly always moving it.
            SetTool(EditorTool.Select);
        }

        pasted = pasted.Copy == copied.Id ? (copied.Id, pasted.Times + 1) : (copied.Id, 1);

        var steps = pasted.Times - (copied.From == snapshot.Path ? 0 : 1);

        // A step that reads the same on screen at any zoom, in whole pixels of the picture.
        var step = Math.Max(1, Math.Round(PasteStep / canvas.EffectiveScale));

        canvas.PasteObject(annotation, new Vector(step * steps, step * steps));
        Report($"Pasted the {NameOf(annotation)}");
    }

    /// <summary>How far along each paste of the same copy lands from the one before, in screen pixels.</summary>
    const double PasteStep = 16;

    /// <summary>
    /// Whether the file at <paramref name="path"/> is the snapshot on the canvas.
    ///
    /// A blank canvas that has never been saved is no file at all, whatever its path says. The name
    /// it was given is only a suggestion until the first save, and another window may have saved
    /// under it since: taking that file for this canvas would copy the wrong picture, refuse to
    /// open the right one, and delete somebody's saved work along with a canvas it never was.
    /// </summary>
    bool IsOpen(string path) => snapshot is { OnDisk: true } && string.Equals(path, snapshot.Path, StringComparison.Ordinal);

    /// <summary>
    /// Copies a capture the strip was asked about.
    ///
    /// The one on the canvas is copied as it stands, unsaved changes and all, because that is what
    /// the user is looking at. Any other is rendered from its file, since what is on disk is the
    /// whole of it.
    /// </summary>
    void CopySnapshot(string path)
    {
        if (IsOpen(path))
        {
            CopyToClipboard();
            return;
        }

        try
        {
            using var other = Snapshot.Open(path);

            // Both hold full-resolution bitmaps in native memory the collector cannot see, so a copy
            // made from the strip releases them rather than leaving them to finalisers.
            using var blurs = new BlurCache(other);

            var png = Export.ToPng(other, blurs);

            Report(WaylandClipboard.TryCopyPng(png, out var error)
                ? $"Copied {Path.GetFileName(path)} to the clipboard"
                : $"Could not copy: {error}");
        }
        catch (Exception exception)
        {
            Report($"Could not copy {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    /// <summary>
    /// Deletes a capture the strip was asked about, off disk.
    ///
    /// Deleting the one on the canvas is allowed, and closes it: the editor is left empty rather
    /// than holding a document with no file behind it. Keeping it would mean the next capture
    /// opened had to answer a question about saving work the user has just thrown away, and there
    /// is nowhere left to save it to. Refusing instead would make the capture being looked at the
    /// one capture that cannot be tidied away.
    /// </summary>
    /// <param name="answered">
    /// The user held shift, which is them answering the question in advance. Somebody clearing out a
    /// run of junk captures should not have to say so once per capture. It does not carry as far as
    /// unsaved work on the canvas, which is asked about however the delete was asked for.
    /// </param>
    async Task DeleteSnapshotAsync(string path, bool answered)
    {
        var name = Path.GetFileName(path);
        var onCanvas = IsOpen(path);

        // Deleting a capture is not undoable, so it gets a question. The wording says what will be
        // gone rather than asking whether the user is sure.
        //
        // Shift says not to ask about the file. It does not say to throw away annotations that were
        // never written to it, so the question survives a held shift when the capture on the canvas
        // has unsaved changes: that is the one thing here that no library still holds a copy of.
        var unsaved = onCanvas && dirty;

        var question = unsaved
            ? $"{name} will be deleted permanently, and the changes on the canvas that have not been saved go with it."
            : onCanvas
                ? $"{name} will be deleted permanently.\nIt is the capture on the canvas, so the editor will be left empty."
                : $"{name} will be deleted permanently.\nAny images you already exported are unaffected.";

        if ((!answered || unsaved) && !await Confirm.DeleteAsync(this, "Delete capture", question))
        {
            return;
        }

        try
        {
            SnapshotLibrary.Delete(path);
        }
        catch (Exception exception)
        {
            Report($"Could not delete {name}: {exception.Message}");
            return;
        }

        if (onCanvas)
        {
            CloseDocument();
        }

        RefreshRecent();

        // The chrome first and the message second: the readouts overwrite the status line, so
        // reporting before them would say something and then immediately take it back.
        UpdateChrome();
        Report(onCanvas ? $"Deleted {name}, and closed it" : $"Deleted {name}");
    }

    /// <summary>
    /// Puts a blank canvas in the window, for pasting pictures onto.
    ///
    /// Not a new capture, which is what this used to be: Print and the panel menu already take one,
    /// and a second way to do the same thing left no way at all to start from a picture somebody
    /// already had. False when there is unsaved work and the answer was to keep it.
    /// </summary>
    async Task<bool> NewBlankAsync()
    {
        if (dirty && !await ConfirmDiscardAsync())
        {
            return false;
        }

        Present(Snapshot.Blank(), "New canvas. Paste a picture onto it with Ctrl+V.");
        return true;
    }

    /// <summary>
    /// Pastes what is on the clipboard onto the canvas, or onto a new blank one when nothing is
    /// open: an object copied out of SnapShotKit as that object, and anything else as a picture.
    ///
    /// The select tool is taken up as it lands, because the picture arrives selected and the next
    /// thing done with a pasted picture is nearly always moving it. With a drawing tool in hand the
    /// first press on it would draw rather than pick it up.
    /// </summary>
    internal async Task PasteAsync()
    {
        // Asked of the application that copied, which can take its time. What is on the canvas by
        // the time it answers may not be what was there when Ctrl+V was pressed.
        var pastingInto = snapshot;

        if (await ObjectClipboard.ReadAsync() is { } copied)
        {
            if (!ReferenceEquals(snapshot, pastingInto))
            {
                return;
            }

            if (snapshot is null && !await NewBlankAsync())
            {
                return;
            }

            PasteObject(copied);
            return;
        }

        var (png, problem) = await ClipboardPicture.ReadAsync();

        if (!ReferenceEquals(snapshot, pastingInto))
        {
            return;
        }

        if (png is null)
        {
            Report(problem);
            return;
        }

        // Nothing open is somewhere to start rather than nowhere to paste. Only once there turns
        // out to be a picture, so an empty clipboard does not leave an empty canvas behind it.
        if (snapshot is null && !await NewBlankAsync())
        {
            return;
        }

        if (snapshot is null || canvas is null)
        {
            return;
        }

        string source;

        try
        {
            source = snapshot.AddImage(png);
        }
        catch (Exception exception)
        {
            Report($"Could not paste: {exception.Message}");
            return;
        }

        var size = snapshot.BitmapOf(source)!.PixelSize;

        SetTool(EditorTool.Select);
        canvas.Paste(source, size, VisibleCentre());

        Report($"Pasted a {size.Width} × {size.Height} picture");
    }

    /// <summary>The middle of the part of the picture on screen, in image pixels.</summary>
    Point VisibleCentre()
    {
        if (canvas is null)
        {
            return default;
        }

        var middle = new Point(scroller.Bounds.Width / 2, scroller.Bounds.Height / 2);

        return scroller.TranslatePoint(middle, canvas) is { } onCanvas
            ? canvas.ToImagePoint(onCanvas)
            : default;
    }

    /// <summary>A blank canvas asked for from the library, with the clipboard's picture on it when that was asked for too.</summary>
    async Task NewFromLibraryAsync(bool paste)
    {
        if (await NewBlankAsync() && paste)
        {
            await PasteAsync();
        }
    }

    void OpenLibrary()
    {
        var window = new LibraryWindow();
        window.Chosen += OpenSnapshot;
        window.NewRequested += paste => _ = NewFromLibraryAsync(paste);
        window.Show(this);
    }

    /// <summary>
    /// Brings a picture from anywhere on disk in, and opens it.
    ///
    /// It becomes a snapshot on the way in rather than being edited where it lies. Annotations are
    /// objects kept beside the picture, so there is nowhere to put them in a PNG, and writing over
    /// somebody's file to make room for them would be the one thing this editor promises not to do.
    /// </summary>
    async Task OpenImageAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open an image",
            AllowMultiple = false,
            FileTypeFilter = [ImageImport.Filter()]
        });

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } picked)
        {
            return;
        }

        OpenImage(picked);
    }

    /// <summary>Brings the picture at <paramref name="picked"/> in as a snapshot, and opens it.</summary>
    void OpenImage(string picked)
    {
        string path;

        try
        {
            path = ImageImport.Create(picked);
        }
        catch (Exception exception)
        {
            Report($"Could not open {Path.GetFileName(picked)}: {exception.Message}");
            return;
        }

        // Said once, and said instead of the plain "Opened" the strip and the library get: a
        // snapshot appearing under a name the user did not choose is worth explaining the first
        // time, and afterwards it is an ordinary document like any other.
        openedNote = $"Imported {Path.GetFileName(picked)} as {Path.GetFileName(path)}";
        OpenSnapshot(path);
    }

    /// <summary>
    /// Opens another snapshot in this window.
    ///
    /// In place rather than by opening a second window and closing this one. Closing the window that
    /// happens to be the application's main window is a good way to take the whole process down with
    /// it, and swapping the document keeps the window where the user put it.
    /// </summary>
    async void OpenSnapshot(string path)
    {
        // Taken now rather than read at the end, so an open that is declined or fails cannot leave
        // a note behind to describe the next one.
        var note = openedNote;
        openedNote = null;

        if (IsOpen(path))
        {
            return;
        }

        // The strip opens on a single click, which makes a misclick cheap. Losing every annotation
        // since the last save must not be.
        if (dirty && !await ConfirmDiscardAsync())
        {
            RefreshRecent();
            return;
        }

        Snapshot next;

        try
        {
            next = Snapshot.Open(path);
        }
        catch (Exception exception)
        {
            Report($"Could not open {Path.GetFileName(path)}: {exception.Message}");
            return;
        }

        // Opened on purpose, from the library or a file manager, which is somebody wanting it back
        // in their working set. Without this, a capture taken off the strip could only ever come
        // back by putting every one of them back.
        if (state.Strip.RemovedCaptures.Contains(path))
        {
            state.ChangeStrip(strip => strip.RemovedCaptures.Remove(path));
        }

        Present(next, note ?? $"Opened {Path.GetFileName(next.Path)}");
    }

    /// <summary>
    /// Puts a snapshot in the window in place of whatever was there.
    ///
    /// Anything unsaved has already been asked about. Whether the snapshot came off disk or was
    /// made just now makes no difference from here on.
    /// </summary>
    void Present(Snapshot next, string message)
    {
        var previousSnapshot = snapshot;
        var previousBlurs = blurs;

        // The zoom carries over from the capture being put down, so opening one after another
        // keeps the working magnification. From an empty editor there is none to carry, and fitting
        // is what a capture arriving in an empty window should do.
        var zoom = canvas?.Zoom;

        snapshot = next;
        blurs = new BlurCache(next);
        canvas = new CanvasView(next, blurs) { Zoom = zoom };
        WireCanvas();
        framedCanvas = ShowCanvas();
        band.IsVisible = true;
        band.Sidebar.IsVisible = true;
        band.ViewControls.IsVisible = true;

        // Both hold full-resolution bitmaps in native memory the collector cannot see, so leaving
        // them to finalisers would let every click in the strip stack another capture in memory.
        previousBlurs?.Dispose();
        previousSnapshot?.Dispose();

        undo.Clear();
        redo.Clear();
        lastBandEdit = null;
        dirty = false;

        Title = $"SnapShotKit - {Path.GetFileName(next.Path)}";

        SetTool(tool);
        RefreshRecent();

        Report(message);
    }

    void RefreshRecent()
    {
        // Cancel thumbnails still loading for the previous list, so switching snapshots does not
        // leave work running for tiles that no longer exist.
        thumbnailWork.Cancel();
        thumbnailWork.Dispose();
        thumbnailWork = new CancellationTokenSource();

        var library = SnapshotLibrary.List();
        var pinned = state.Strip.PinnedCaptures.ToHashSet(StringComparer.Ordinal);
        var removed = state.Strip.RemovedCaptures.ToHashSet(StringComparer.Ordinal);

        // Pinned captures first, in the order they were pinned, and never counted against the
        // newest: pinning something is asking for it to stay, however many captures come after.
        var byPath = library.ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        var front = state.Strip.PinnedCaptures.Where(byPath.ContainsKey).Select(path => byPath[path]);
        var rest = library.Where(entry => !pinned.Contains(entry.Path) && !removed.Contains(entry.Path)).Take(RecentCount);

        var entries = front.Concat(rest).ToList();
        recent.Show(SnapshotItem.Build(entries, thumbnails, thumbnailWork.Token),
            snapshot is { OnDisk: true } ? snapshot.Path : string.Empty, pinned);
    }

    /// <summary>Puts the strip below the picture, or lets it float over the picture's lower edge.</summary>
    void LayOutStrip(bool pinned)
    {
        Grid.SetRowSpan(mat, pinned ? 1 : 2);
        Grid.SetRowSpan(band.Sidebar, pinned ? 1 : 2);
        recent.Pinned = pinned;
    }

    void PinStrip(bool pinned)
    {
        state.ChangeStrip(strip => strip.Pinned = pinned);
        LayOutStrip(pinned);
    }

    /// <summary>
    /// Pins a capture to the front of the strip, or lets it go.
    ///
    /// A pinned capture that had been taken off the strip is put back on it: pinning is the
    /// clearer of the two requests, and a capture both pinned and removed would be nowhere.
    /// </summary>
    void PinToStrip(string path, bool pin)
    {
        state.ChangeStrip(strip =>
        {
            strip.PinnedCaptures.Remove(path);
            strip.RemovedCaptures.Remove(path);

            if (pin)
            {
                strip.PinnedCaptures.Add(path);
            }
        });

        RefreshRecent();
        Report(pin ? $"Pinned {Path.GetFileName(path)} to the front of the strip" : $"Unpinned {Path.GetFileName(path)}");
    }

    /// <summary>
    /// Takes a capture off the strip, leaving it where it is on disk.
    ///
    /// The strip is a working set rather than the library, and a shot that is finished with, or
    /// was a mistake worth keeping, should be able to leave it without being deleted. Opening it
    /// again from the library brings it back.
    /// </summary>
    void RemoveFromStrip(string path)
    {
        state.ChangeStrip(strip =>
        {
            strip.PinnedCaptures.Remove(path);

            if (!strip.RemovedCaptures.Contains(path))
            {
                strip.RemovedCaptures.Add(path);
            }
        });

        RefreshRecent();
        Report($"Took {Path.GetFileName(path)} off the strip. It is still in the library.");
    }

    /// <summary>Puts every capture taken off the strip back on it.</summary>
    void RestoreStrip()
    {
        state.ChangeStrip(strip => strip.RemovedCaptures.Clear());
        RefreshRecent();
        Report("Every capture is back on the strip");
    }

    /// <summary>
    /// Puts a capture's location on the clipboard as text.
    ///
    /// The snapshot file itself, since that is the capture: an export may not exist, and if it
    /// does there may be several.
    /// </summary>
    void CopyLocation(string path) =>
        Report(WaylandClipboard.TryCopyText(path, out var error)
            ? $"Copied the location of {Path.GetFileName(path)}"
            : $"Could not copy: {error}");

    /// <summary>Points the tools, the sidebar, the menu bar and the status line at whatever is true now.</summary>
    void UpdateChrome()
    {
        // Nothing open: the band is not on screen and the status line has nothing to measure. The
        // mat already says so in the middle of the window, which is a better place to say it than
        // a line of small print along the bottom.
        if (snapshot is null || canvas is null)
        {
            menu.ShowNothing();
            status.Text = string.Empty;
            return;
        }

        band.Sync(tool, canvas.Defaults, canvas.Selected);
        band.ShowAvailable(undo.Count > 0, redo.Count > 0, canvas.Selected is not null);
        band.ShowZoom(canvas.EffectiveScale);
        menu.Show(Path.GetFileName(snapshot.Path), dirty);

        // The canvas being proposed while one is being resized, and the document's own otherwise:
        // the readouts follow what is on screen, which is what the user is working on. The size
        // fields follow a crop too, since they are how a crop is given an exact size; the readout
        // at the foot stays on the canvas, which a crop has not changed yet.
        var size = canvas.ShownCanvas;
        band.ShowCanvasSize((int)canvas.Proposal.Width, (int)canvas.Proposal.Height);
        band.ShowCanvas((int)canvas.ShownCanvas.Width, (int)canvas.ShownCanvas.Height,
            snapshot.Document.ManualCanvas is not null, canvas.IsResizingCanvas);

        var selection = canvas.Selected switch
        {
            // Nothing is selected while a picture is being cropped, and which one it is is the
            // thing worth saying.
            _ when canvas.IsCroppingCapture => "cropping the capture",
            _ when canvas.IsCropping => "cropping a picture",
            ArrowAnnotation => "arrow selected",
            BoxAnnotation => "box selected",
            BlurAnnotation => "blur selected",
            SpotlightAnnotation => "spotlight selected",
            PenAnnotation => "drawing selected",
            MagnifyAnnotation => "lens selected",
            TextAnnotation => "text selected",
            StepAnnotation => "marker selected",
            ImageAnnotation { IsCapture: true } => "capture selected",
            ImageAnnotation => "picture selected",
            _ => "nothing selected"
        };

        // What the file would come out as, which is the canvas. The capture's own size is worth
        // saying only once the canvas has stopped fitting the pictures, which is exactly when
        // "1920 × 1080" on its own would be ambiguous.
        var laid = size;

        var dimensions = laid == canvas.PicturesRect()
            ? $"{laid.Width} × {laid.Height}"
            : snapshot.Bitmap is { PixelSize: var capture }
                ? $"{laid.Width} × {laid.Height} canvas on a {capture.Width} × {capture.Height} capture"
                : $"{laid.Width} × {laid.Height} canvas";

        var cuts = canvas.CutCount switch
        {
            0 => string.Empty,
            1 => "   ·   1 cut",
            var many => $"   ·   {many} cuts"
        };

        // The capture is a layer, but not an object anybody put there.
        var objects = snapshot.Document.Layers.Count(layer => layer is not ImageAnnotation { IsCapture: true });

        status.Text = $"{dimensions}{cuts}   ·   {objects} object(s)   ·   {selection}";
    }

    /// <summary>Where in the stacking order to move something.</summary>
    enum Order
    {
        Forward,
        Backward,
        Front,
        Back
    }

    void Report(string message) => status.Text = message;

    /// <summary>
    /// Asks what to do about unsaved changes, and does it. True means carry on.
    ///
    /// Saving is offered alongside discarding, because it is usually the answer: a dialog that only
    /// offers losing the work or going back leaves the user to dismiss it and save by hand.
    /// </summary>
    async Task<bool> ConfirmDiscardAsync()
    {
        // Nothing open is nothing to lose. The question is only ever reached through the dirty
        // flag, which an empty editor does not carry, but an unanswerable question is worse than
        // a redundant guard.
        if (snapshot is null)
        {
            return true;
        }

        var chosen = await Confirm.AskAsync(this, "Unsaved changes",
            $"{Path.GetFileName(snapshot.Path)} has changes that have not been saved.",
            new Choice("Keep editing"),
            new Choice("Discard changes"),
            new Choice("Save", Tone.Primary));

        // Closing the dialog outright means the question was not answered, which is the same as
        // deciding to carry on editing.
        var answer = chosen switch
        {
            1 => Unsaved.Discard,
            2 => Unsaved.Save,
            _ => Unsaved.KeepEditing
        };

        if (answer == Unsaved.Save)
        {
            Save();

            // Only carry on if it actually got written; a failed save must not lose the work.
            return !dirty;
        }

        return answer == Unsaved.Discard;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (dirty && !closeApproved)
        {
            e.Cancel = true;
            CloseAfterConfirmationAsync();
        }

        base.OnClosing(e);
    }

    async void CloseAfterConfirmationAsync()
    {
        if (await ConfirmDiscardAsync())
        {
            closeApproved = true;
            Close();
        }
    }

    void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && canvas is not null)
        {
            canvas.Panning = false;
        }
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        // With nothing open, only the keys that are about the window rather than about a capture
        // still mean anything. The rest do nothing, and the empty mat is what says why.
        if (snapshot is null || canvas is null)
        {
            switch (e.Key)
            {
                case Key.O when control && shift:
                    _ = OpenImageAsync();
                    break;

                case Key.O or Key.L when control:
                    OpenLibrary();
                    break;

                case Key.N when control:
                    _ = NewBlankAsync();
                    break;

                case Key.V when control:
                    _ = PasteAsync();
                    break;

                case Key.W when control:
                    Close();
                    break;

                case Key.Escape:
                    menu.CloseAll();
                    break;
            }

            return;
        }

        if (control)
        {
            switch (e.Key)
            {
                case Key.Z when shift:
                    Redo();
                    return;

                case Key.Z:
                    Undo();
                    return;

                case Key.S when shift:
                    _ = SaveAsAsync();
                    return;

                case Key.S:
                    Save();
                    return;

                case Key.E:
                    _ = ExportAsync();
                    return;

                case Key.P:
                    _ = PrintAsync();
                    return;

                // The selection when there is one, and the whole picture when there is not, which
                // is what Ctrl+C did before anything could be copied on its own.
                case Key.C when canvas.Selected is not null:
                    CopySelected();
                    return;

                case Key.C:
                    CopyToClipboard();
                    return;

                case Key.V:
                    _ = PasteAsync();
                    return;

                case Key.N:
                    _ = NewBlankAsync();
                    return;

                case Key.O when shift:
                    _ = OpenImageAsync();
                    return;

                case Key.O or Key.L:
                    OpenLibrary();
                    return;

                case Key.W:
                    Close();
                    return;

                // Both the key beside the digits and the one on the number pad, and both with and
                // without shift: everyone reaches for a different one of these.
                case Key.OemPlus or Key.Add:
                    StepZoom(1);
                    return;

                case Key.OemMinus or Key.Subtract:
                    StepZoom(-1);
                    return;

                case Key.D0 or Key.NumPad0:
                    SetZoom(null);
                    return;

                case Key.OemCloseBrackets:
                    Arrange(shift ? Order.Front : Order.Forward);
                    return;

                case Key.OemOpenBrackets:
                    Arrange(shift ? Order.Back : Order.Backward);
                    return;
            }

            return;
        }

        // Single letters are hostile while typing, so with a caret in a text field the editor's
        // shortcuts stand down apart from Escape as a way back out.
        if (FocusManager?.GetFocusedElement() is TextBox)
        {
            if (e.Key == Key.Escape)
            {
                canvas.Focus();
                e.Handled = true;
            }

            return;
        }

        // A band still being dragged out is abandoned rather than taken, since letting go is what
        // takes it and there has to be a way back from a drag begun by accident.
        if (canvas.IsCutting && e.Key == Key.Escape)
        {
            canvas.CancelCut();
            e.Handled = true;
            return;
        }

        // A resize or a crop is a question with two answers, and these are the two keys that answer
        // it anywhere else in the system.
        if (canvas.IsFraming && e.Key is Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Enter)
            {
                canvas.ApplyFrame();
            }
            else
            {
                canvas.CancelFrame();
            }

            e.Handled = true;
            return;
        }

        // Held, not pressed: space is a mode for as long as it is down, and the key repeats while
        // it is, so entering the mode twice has to cost nothing.
        if (e.Key == Key.Space)
        {
            canvas.Panning = true;
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            // A pixel at a time, or ten with shift: the last pixel is the one a mouse cannot do.
            case Key.Left or Key.Right or Key.Up or Key.Down when canvas.Selected is not null:
                var step = shift ? 10 : 1;

                canvas.Nudge(
                    e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0,
                    e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0);

                e.Handled = true;
                break;

            case Key.Delete or Key.Back:
                canvas.DeleteSelected();
                break;

            case Key.Escape when canvas.PickingColour:
                canvas.PickingColour = false;
                Report("Colour not taken");
                break;

            case Key.Escape:
                menu.CloseAll();
                canvas.Select(null);
                break;

            case Key.I:
                PickColour();
                break;

            case Key.V:
                SetTool(EditorTool.Select);
                break;

            case Key.A:
                SetTool(EditorTool.Arrow);
                break;

            case Key.B:
                SetTool(EditorTool.Box);
                break;

            case Key.P:
                SetTool(EditorTool.Pen);
                break;

            case Key.L:
                SetTool(EditorTool.Blur);
                break;

            case Key.O:
                SetTool(EditorTool.Spotlight);
                break;

            case Key.G:
                SetTool(EditorTool.Magnify);
                break;

            case Key.T:
                SetTool(EditorTool.Text);
                break;

            case Key.N:
                SetTool(EditorTool.Step);
                break;

            case Key.C:
                SetTool(EditorTool.Canvas);
                break;

            case Key.R:
                SetTool(EditorTool.Crop);
                break;

            case Key.X:
                SetTool(EditorTool.Cut);
                break;
        }
    }
}
