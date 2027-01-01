// Our own (redesign T2/T3, design/editor-signal-flow/04-signal-flow-pro.html): the signal flow ENTRADA -> blocks -> SALIDA,
// including Dual Chain lanes (IN / A / B / OUT, merged in the mix box) and the FX loop SEND / RETURN.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>One cable between two flow elements, in flow-content coordinates.</summary>
/// <param name="Through">The part of the line inside an element (tile, loop pill, empty lane): the element draws it, dashed when the block is off.</param>
internal readonly record struct FlowCable(Point From, Point To, bool Dashed, bool Through = false, bool Hidden = false);

/// <summary>FX loop endpoints: group 0..3 (IN, A, B, OUT) and position inside the group (gap index, 0 = before its first block).</summary>
internal sealed record FxLoop(bool Parallel, int SendGroup, int SendPos, int ReturnGroup, int ReturnPos);

/// <summary>How the preset routes the signal; a serial chain has everything in <see cref="In"/>.</summary>
internal sealed record FlowRouting(byte[] In, byte[] A, byte[] B, byte[] Out, bool Dual, float Blend, int Align, bool InvertB, FxLoop? Loop)
{
    /// <summary>The 4 routing groups (IN, A, B, OUT by the chain cuts) that FX loop positions refer to; for a serial chain the cuts can still be set.</summary>
    internal byte[][]? LoopGroups { get; init; }
    /// <summary>The pan of branches A and B (−100..+100) when the editor knows it; the preset file does not carry it, the pedal reports it live.</summary>
    internal (int A, int B)? Pan { get; init; }

    internal static FlowRouting From(PresetDocument doc)
    {
        FxLoop? loop = null;
        try
        {
            uint word = doc.RoutingWord(1);
            uint mode = ChainFx.Mode(word);
            if (mode != 0)
            {
                byte send = (byte)word, ret = (byte)(word >> 8);
                loop = new FxLoop(mode == ChainFx.Parallel, send >> 4, send & 15, ret >> 4, ret & 15);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            loop = null; // No routing record for owner 1: no FX loop to draw.
        }
        if (!ChainRouting.Enabled(doc.FxLoopMode))
        {
            byte[][]? cuts = null;
            try { cuts = ChainRouting.Groups(doc); }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException) { cuts = null; }
            return new FlowRouting(doc.Chain.ToArray(), [], [], [], false, 50, 0, false, loop) { LoopGroups = cuts };
        }
        var groups = ChainRouting.Groups(doc);
        var (align, inverted) = ChainRouting.Alignment(doc);
        return new FlowRouting(groups[0], groups[1], groups[2], groups[3], true, ChainRouting.Blend(doc), align, inverted, loop);
    }
}

/// <summary>What the flow asks its owner to do; the owner edits the document (and the pedal when live).</summary>
internal interface IFlowActions
{
    /// <summary>Serial chain: move <paramref name="module"/> to final chain index <paramref name="destination"/>.</summary>
    void Move(byte module, int destination);
    /// <summary>Dual Chain: move to group 0..3 (IN, A, B, OUT) at <paramref name="rank"/> within it.</summary>
    void MoveToGroup(byte module, int group, int rank);
    /// <summary>FX loop: place SEND or RETURN at gap <paramref name="position"/> of a group.</summary>
    void MoveEndpoint(bool send, int group, int position);
    void Announce(string message);
    /// <summary>The "Cadena doble" switch: turn Dual Chain routing on or off. The editor implements it; the default does nothing.</summary>
    void SetDual(bool on) { }
    /// <summary>Why Dual Chain cannot be switched now (live pedal without the capability), or null when it can.</summary>
    string? DualUnavailableReason => null;
}

/// <summary>
/// Every measure of the flow's stage (artboard 04 at 100 %, roomy size set: --gap, --jack-w, --tw, --tile-h, --thru-y, --delta-h...).
/// The stage is laid out once with these numbers, whatever the zoom or the width of the window: the zoom scales the whole stage (main-fidelity L9).
/// </summary>
internal sealed record FlowMetrics(
    bool Dual, double TileWidth, double TileHeight, double Thru, double SummaryHeight, double Gap, double JackWidth,
    double Split, double Merge, double MixWidth, double MixHeight, double LanePad, double SendWidth, double ReturnWidth,
    double StageTop, double StageBottom, double LaneBottom, double MeterUp, TileMetrics Tile)
{
    internal const double LaneLabel = 18, LaneGap = 12, StagePad = 4, Plug = 20;
    /// <summary>The value lines under a tile (artboard .delta: 10.5 px on 13 px lines).</summary>
    internal double SummaryFont => 10.5;
    internal double SummaryLine => 13;
    internal double LaneHeight => LaneLabel + TileHeight + SummaryHeight + LaneBottom;

    /// <summary>Serial: tiles 112 x 128, port line at 87, summary room 48. Dual: tiles 100 x 104, port line at 72, summary room 44.</summary>
    internal static FlowMetrics For(bool dual)
    {
        double width = dual ? 100 : 112, height = dual ? 104 : 128, thru = dual ? 72 : 87;
        var tile = new TileMetrics(width, height, thru, dual ? 13 : 15, dual ? 16 : 18, dual ? 10 : 13, 8, dual ? 7 : 11, 1, false, Number: true);
        return new FlowMetrics(
            dual, width, height, thru, dual ? 44 : 48, 10, 40, 36, 30, 122, 124, 8, 40, 54,
            dual ? 6 : 24, dual ? 2 : 10, 4, dual ? 40 : 0, tile);
    }
}

internal sealed class SignalFlowView : Grid
{
    internal const int MinZoom = 50, MaxZoom = 150, ZoomStep = 10;

    enum ItemKind { Tile, Send, Return, Placeholder }
    /// <summary>One element of a row, in stage coordinates. Its box is as tall as a tile; the cable crosses it on the port line.</summary>
    sealed record Item(ItemKind Kind, byte Module, int Group, Rect Box);
    sealed class Plan
    {
        internal readonly List<Item>[] Rows = [[], [], [], []];
        internal Rect JackIn, JackOut, Mix, LaneA, LaneB;
        internal double Width, Height;
        internal readonly List<List<FlowCable>> Runs = [];
        internal Point MixA, MixB, MixOut;
        /// <summary>The box of the external pedals (FX loop) and the two wires: SEND up into it, out of it down to RETURN.</summary>
        internal Rect? LoopBox;
        internal readonly List<(Point From, Point To)> LoopWires = [];
    }

    readonly Canvas stage = new() { Name = "FlowStage", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    readonly CableLayer cables;
    readonly ScrollViewer viewport = new() { Name = "FlowViewport", HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock zoomLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 42, TextAlignment = TextAlignment.Center, FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, FontFeatures = [new FontFeature { Tag = "tnum", Value = 1 }] };
    readonly Dictionary<byte, TextBlock> summaries = [];
    readonly Dictionary<byte, StackPanel> columns = [];
    readonly Dictionary<byte, string> summaryText = [];
    readonly List<string> jackLabels = [];
    readonly List<string> legend = [];
    readonly Border dualSwitch = new() { Name = "DualSwitch" };
    readonly Dictionary<byte, ChainBlock> byModule = [];
    readonly Dictionary<string, Control> badges = [];
    readonly FlowRouting routing;
    readonly TextBlock usbText = new() { FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel liveTag = new() { Name = "LiveTag", Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    (int A, int B)? branchPan;
    bool live;
    readonly Border usbDot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center };
    readonly Jack jackIn, jackOut;
    readonly Button zoomOutButton, zoomInButton, fitButton;
    FlowLegend? flowLegend;
    readonly TextBlock message = new() { FontSize = 11.5, LineHeight = 16, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    /// <summary>The result of the last zoom or invalid drop (artboard .flowmsg): a small toast over the bottom-left of the canvas for a few seconds.</summary>
    readonly Border messageToast = new()
    {
        Name = "FlowMessage", IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(10, 0, 10, 10), Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
        Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2,
    };
    readonly Avalonia.Threading.DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    Plan plan = new();
    /// <summary>Scales the stage (vector, no bitmap cache): the scroll extent is the scaled size, so the viewport scrolls the canvas.</summary>
    readonly LayoutTransformControl zoomBox = new() { Name = "FlowZoom", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid stageHost = new() { Name = "FlowStageHost", Background = Brushes.Transparent };
    bool fitted, refit, adjusting;
    /// <summary>The flow is measured with no height limit (the editor's Auto row): its height follows the stage, so only the width limits a fit.</summary>
    bool autoHeight;
    Vector? pendingOffset;
    Point? panFrom;
    Vector panOrigin;
    double pinch;
    /// <summary>The zoom, pan and "Ajustar" state of the flow last shown in a window: the editor redraws the flow (and its whole
    /// workspace) on every edit or selection, and the new flow picks the view up when it is attached to the same window.</summary>
    sealed record ViewState(int Zoom, Vector Offset, bool Fitted);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, ViewState> sessions = new();
    string mixText = "";
    /// <summary>The L/R meter over SALIDA: the stereo pair the GP-200 sends over USB.</summary>
    internal LevelMeter Meter => jackOut.Bars;
    /// <summary>The meter over ENTRADA; the pedal sends one stereo pair over USB, so this one has no source and stays empty.</summary>
    internal LevelMeter InputMeter => jackIn.Bars;

    readonly IFlowActions? actions;

    internal SignalFlowView(IEnumerable<(ChainBlock Tile, string Summary)> blocks, FlowRouting routing, IFlowActions? actions = null)
    {
        this.routing = routing;
        this.actions = actions;
        Metrics = FlowMetrics.For(routing.Dual);
        branchPan = routing.Pan;
        // The header and the canvas: the legend that used to be a row under the canvas is a popover now (S7).
        RowDefinitions = new RowDefinitions("Auto,*");
        cables = new CableLayer(this);
        int count = 0;
        foreach (var (tile, summary) in blocks)
        {
            Tiles.Add(tile);
            byModule[tile.Module] = tile;
            var current = tile;
            tile.DropHandler = text => DropOn(current, text);
            tile.KeyDown += (_, e) => { if (HandleKey(current, e.Key, e.KeyModifiers)) e.Handled = true; };
            // The line through a block is dashed while it is off: keep the runs in step with the tile.
            tile.BypassChanged += _ => plan = BuildPlan(Metrics);
            summaryText[tile.Module] = summary;
            summaries[tile.Module] = SummaryBlock(summary);
            columns[tile.Module] = new StackPanel { Children = { tile, summaries[tile.Module] } };
            count++;
        }
        RoutingText = (routing.Dual ? MacText.T("Cadena doble") : MacText.T("Cadena en serie")) + $" · {count} " + MacText.T("bloques");
        jackLabels.Add(MacText.T("Entrada"));
        jackLabels.Add(MacText.T("Salida"));
        jackIn = new Jack(jackLabels[0], output: false);
        jackOut = new Jack(jackLabels[1], output: true);
        zoomOutButton = ZoomButton(Icons.ZoomMinus, MacText.T("Alejar"), ZoomOut);
        zoomInButton = ZoomButton(Icons.ZoomPlus, MacText.T("Acercar"), ZoomIn);
        fitButton = UiButtons.Text(ButtonKind.Zoom, MacText.T("Ajustar"));
        fitButton.Width = double.NaN;
        fitButton.MinWidth = 28;
        fitButton.Padding = new Thickness(9, 0);
        Avalonia.Automation.AutomationProperties.SetName(fitButton, MacText.T("Ajustar la cadena al ancho"));
        ToolTip.SetTip(fitButton, MacText.T("Ajustar la cadena al ancho"));
        fitButton.Click += (_, _) => ZoomToFit();

        Children.Add(Header());
        // The canvas: the stage is laid out once at 100 % and the zoom scales it. When it is smaller than the visible area the host fills
        // the viewport and centres it (horizontally and vertically); when it is bigger it scrolls and pans.
        stage.HorizontalAlignment = HorizontalAlignment.Left;
        stage.VerticalAlignment = VerticalAlignment.Top;
        zoomBox.Child = stage;
        stageHost.Children.Add(zoomBox);
        viewport.Content = stageHost;
        viewport.PropertyChanged += (_, e) =>
        {
            if (e.Property != ScrollViewer.ViewportProperty) return;
            stageHost.MinWidth = viewport.Viewport.Width;
            stageHost.MinHeight = viewport.Viewport.Height;
        };
        viewport.ScrollChanged += (_, _) => Remember();
        viewport.LayoutUpdated += (_, _) => Settle();
        WirePan();
        messageToast.Child = message;
        var canvas = new Grid { Name = "FlowCanvas", Children = { viewport, messageToast } };
        Grid.SetRow(canvas, 1);
        Children.Add(canvas);
        SetUsbAudio(false);
        ToolTip.SetTip(InputMeter, MacText.T("La GP-200 envía un solo par estéreo por USB: se mide en Salida."));
        Meter.Updated += () => jackOut.Reading.Text = !Meter.HasSignal ? "—" : Meter.PeakDb <= UsbAudioMeter.FloorDb ? "−∞ dB" : $"{Meter.PeakDb:0} dB".Replace('-', '−');
        messageTimer.Tick += (_, _) => ClearMessage();
        Relayout();
        ApplyZoom(100, null);
        viewport.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0) return;
            // "Ajustar" stays on while the area changes size: the stage is fitted again after the layout.
            if (fitted) refit = true;
        };
        viewport.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            // Cmd/Ctrl + wheel zooms around the pointer; a plain wheel or a two-finger swipe scrolls the canvas both ways.
            if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0 || e.Delta.Y == 0) return;
            int target = (int)Math.Round(ZoomPercent * Math.Pow(1.1, e.Delta.Y));
            if (target == ZoomPercent) target += Math.Sign(e.Delta.Y);
            SetZoom(target, e.GetPosition(viewport));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        viewport.AddHandler(Gestures.PointerTouchPadGestureMagnifyEvent, (_, e) => Magnify(e.Delta.X + e.Delta.Y, e.GetPosition(viewport)));
    }

    /// <summary>A trackpad pinch: the zoom follows the fingers (1 % at a time) around the pointer.</summary>
    internal void Magnify(double delta, Point at)
    {
        pinch += delta;
        int change = (int)Math.Round(ZoomPercent * pinch);
        if (change == 0) return;
        pinch = 0;
        SetZoom(ZoomPercent + change, at);
    }

    /// <summary>Dragging on empty canvas space pans it. Tiles, SEND / RETURN and the drop zones handle their own presses first.</summary>
    void WirePan()
    {
        stageHost.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed) return;
            panFrom = e.GetPosition(viewport);
            panOrigin = viewport.Offset;
            e.Pointer.Capture(stageHost);
            stageHost.Cursor = new Cursor(StandardCursorType.SizeAll);
            e.Handled = true;
        };
        stageHost.PointerMoved += (_, e) =>
        {
            if (panFrom is not { } from) return;
            var delta = from - e.GetPosition(viewport);
            ScrollTo(panOrigin + delta);
            e.Handled = true;
        };
        void End()
        {
            panFrom = null;
            stageHost.Cursor = null;
        }
        stageHost.PointerReleased += (_, e) =>
        {
            if (panFrom is null) return;
            e.Pointer.Capture(null);
            End();
            e.Handled = true;
        };
        stageHost.PointerCaptureLost += (_, _) => End();
    }

    /// <summary>Shows whether the GP-200 USB audio is being measured.</summary>
    internal void SetUsbAudio(bool present)
    {
        usbText.Text = present ? MacText.T("Niveles E/S: audio USB de la GP-200") : MacText.T("Niveles E/S: sin audio USB");
        usbDot.Background = present ? UiTheme.Live : Brushes.Transparent;
        usbDot.BorderBrush = present ? UiTheme.Live : UiTheme.Text3;
        if (!present) jackOut.Reading.Text = "—";
    }

    /// <summary>"● EN VIVO" in the header and the moving dots on the cables (artboard .livetag, #wires .wl) while the editor drives the pedal.</summary>
    internal void SetLive(bool on)
    {
        live = on;
        liveTag.IsVisible = on;
        cables.InvalidateVisual();
    }

    internal bool LiveDots => live;

    /// <summary>The pan of the two branches, shown next to the lane names ("RAMA A · pan −30").</summary>
    internal void SetBranchPan(int a, int b)
    {
        branchPan = (a, b);
        Relayout();
    }

    /// <summary>The "Cadena doble" switch shows the current routing; flipping it asks the editor to change it.</summary>
    internal bool DualSwitchOn => routing.Dual;
    internal void ToggleDual()
    {
        if (actions?.DualUnavailableReason is { } reason) { actions.Announce(reason); return; }
        actions?.SetDual(!routing.Dual);
    }
    internal IReadOnlyList<string> LegendItems => legend;

    // ---------- header and legend (artboard .flow-h and .flow-f) ----------

    Control Header()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto,Auto,Auto"), Height = 32, Margin = new Thickness(4, 0, 4, 0) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = MacText.T("RUTA DE LA SEÑAL"), FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
        var mode = new TextBlock { Text = RoutingText, FontSize = 11.5, Foreground = routing.Dual ? UiTheme.Accent : UiTheme.Text2, FontWeight = routing.Dual ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(routing.Dual
            ? new Border { Child = mode, Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(5), BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center }
            : mode);
        liveTag.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = UiTheme.Live, VerticalAlignment = VerticalAlignment.Center });
        liveTag.Children.Add(new TextBlock { Text = MacText.T("EN VIVO"), FontSize = 10.5, FontWeight = FontWeight.ExtraBold, LetterSpacing = 0.6, Foreground = UiTheme.Live, VerticalAlignment = VerticalAlignment.Center });
        if (routing.Loop is not null)
            heading.Children.Add(new TextBlock { Text = LoopText, FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
        heading.Children.Add(liveTag);
        bar.Children.Add(heading);

        var usb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        usb.Children.Add(usbDot);
        usb.Children.Add(usbText);
        ToolTip.SetTip(usb, MacText.T("Los niveles llegan por el audio USB de la GP-200, no por MIDI."));
        Grid.SetColumn(usb, 2);
        bar.Children.Add(usb);
        bar.Children.Add(Separator(3));

        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        zoom.Children.Add(zoomOutButton);
        zoom.Children.Add(zoomLabel);
        zoom.Children.Add(zoomInButton);
        zoom.Children.Add(fitButton);
        flowLegend = new FlowLegend(LegendEntries());
        zoom.Children.Add(flowLegend.Button);
        Grid.SetColumn(zoom, 4);
        bar.Children.Add(zoom);
        Grid.SetColumn(flowLegend.Popup, 4);
        bar.Children.Add(flowLegend.Popup);
        bar.Children.Add(Separator(5));

        var dual = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        dual.Children.Add(new TextBlock { Text = MacText.T("Cadena doble"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center });
        dual.Children.Add(BuildDualSwitch());
        Grid.SetColumn(dual, 6);
        bar.Children.Add(dual);
        return bar;
    }

    /// <summary>Artboard .sep: 1 x 22, with the row's gap of 10 on each side.</summary>
    static Border Separator(int column)
    {
        var line = new Border { Width = 1, Height = 22, Background = UiTheme.Line, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(line, column);
        return line;
    }

    /// <summary>The artboard's 34 x 20 switch (.tog); amber with the knob on the right when on.</summary>
    Border BuildDualSwitch()
    {
        bool on = routing.Dual;
        var knob = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = on ? UiTheme.AccentInk : UiTheme.Text2, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2) };
        dualSwitch.Width = 34;
        dualSwitch.Height = 20;
        dualSwitch.CornerRadius = new CornerRadius(10);
        dualSwitch.BorderThickness = new Thickness(1);
        dualSwitch.BorderBrush = on ? UiTheme.Accent : UiTheme.Line2;
        dualSwitch.Background = on ? UiTheme.Accent : UiTheme.Surface3;
        dualSwitch.Child = knob;
        dualSwitch.Focusable = true;
        dualSwitch.Cursor = new Cursor(StandardCursorType.Hand);
        dualSwitch.VerticalAlignment = VerticalAlignment.Center;
        Avalonia.Automation.AutomationProperties.SetName(dualSwitch, MacText.T("Cadena doble"));
        string? unavailable = actions?.DualUnavailableReason;
        ToolTip.SetTip(dualSwitch, unavailable ?? MacText.T("Cadena doble: divide la señal en las ramas A y B y las mezcla"));
        dualSwitch.IsEnabled = unavailable is null;
        dualSwitch.Opacity = unavailable is null ? 1 : 0.45;
        if (unavailable is not null) dualSwitch.Cursor = Cursor.Default;
        dualSwitch.PointerPressed += (_, args) =>
        {
            if (!args.GetCurrentPoint(dualSwitch).Properties.IsLeftButtonPressed) return;
            ToggleDual();
            args.Handled = true;
        };
        dualSwitch.KeyDown += (_, args) =>
        {
            if (args is not { Key: Key.Space or Key.Enter }) return;
            ToggleDual();
            args.Handled = true;
        };
        return dualSwitch;
    }

    /// <summary>The legend's rows (S7): the glyph and the text of each, in order; <see cref="LegendItems"/> has the texts.</summary>
    List<(Control Icon, string Text)> LegendEntries()
    {
        legend.Add(MacText.T("De izquierda a derecha: el orden en que suena"));
        legend.Add(MacText.T("Punteado: apagado, la señal pasa igual"));
        legend.Add(MacText.T("Ámbar: lo cambia la escena (antes→ahora)"));
        if (routing.Dual) legend.Add(MacText.T("Las ramas suenan a la vez; BLEND las mezcla"));
        legend.Add(routing.Dual ? MacText.T("Arrastra para reordenar") : MacText.T("Arrastra para reordenar · con teclado, ⌥ y flechas"));
        var entries = new List<(Control Icon, string Text)>();
        for (int i = 0; i < legend.Count; i++)
        {
            Control icon = i switch
            {
                0 => FlowArrow(),
                1 => new Avalonia.Controls.Shapes.Rectangle { Width = 16, Height = 11, RadiusX = 3, RadiusY = 3, Stroke = UiTheme.Text3, StrokeThickness = 1, StrokeDashArray = [3, 2] },
                2 => new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = UiTheme.Accent },
                3 when routing.Dual => new Border { BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0), Child = new TextBlock { Text = "A B", FontSize = 9.5, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text } },
                _ => Grip(),
            };
            entries.Add((icon, legend[i]));
        }
        return entries;
    }

    /// <summary>The legend popover's button (inside the flow's header, next to the zoom controls) and its open state.</summary>
    internal FlowLegend Legend => flowLegend!;

    /// <summary>What the toast over the canvas says right now (last zoom or invalid drop); empty when it is hidden.</summary>
    internal string Message => messageToast.IsVisible ? message.Text ?? "" : "";

    void ShowMessage(string text, bool bad = false)
    {
        message.Text = text;
        message.Foreground = bad ? UiTheme.Danger : UiTheme.Text;
        messageToast.IsVisible = true;
        messageTimer.Stop();
        messageTimer.Start();
    }

    void ClearMessage()
    {
        messageTimer.Stop();
        messageToast.IsVisible = false;
    }

    /// <summary>Artboard .lg-flow: an 18 x 2 line with a 6 px arrow head.</summary>
    static Control FlowArrow()
    {
        var arrow = new Canvas { Width = 20, Height = 10 };
        arrow.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, 5), EndPoint = new Point(15, 5), Stroke = UiTheme.Cable, StrokeThickness = 2 });
        arrow.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M 14 1 L 20 5 L 14 9 Z"), Fill = UiTheme.Cable });
        return arrow;
    }

    static Control Grip()
    {
        var grip = new Canvas { Width = 8, Height = 12 };
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 2; col++)
            {
                var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 2.2, Height = 2.2, Fill = UiTheme.Text2 };
                Canvas.SetLeft(dot, col * 4 + 0.9);
                Canvas.SetTop(dot, row * 4 + 0.9);
                grip.Children.Add(dot);
            }
        return grip;
    }

    /// <summary>"Name value" lines under a tile: the name dim, the value brighter and semibold (artboard .delta .ro).</summary>
    static TextBlock SummaryBlock(string summary)
    {
        var block = new TextBlock { Foreground = UiTheme.Text3, Padding = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.NoWrap, ClipToBounds = true, FontFeatures = [new FontFeature { Tag = "tnum", Value = 1 }] };
        var lines = summary.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) block.Inlines!.Add(new Avalonia.Controls.Documents.LineBreak());
            int cut = lines[i].LastIndexOf(' ');
            if (cut <= 0) { block.Inlines!.Add(new Avalonia.Controls.Documents.Run(lines[i])); continue; }
            // An en space stands for the artboard's 5 px gap between name and value.
            block.Inlines!.Add(new Avalonia.Controls.Documents.Run(lines[i][..cut] + "\u2002"));
            block.Inlines.Add(new Avalonia.Controls.Documents.Run(lines[i][(cut + 1)..]) { Foreground = UiTheme.Text2, FontWeight = FontWeight.SemiBold });
        }
        return block;
    }

    internal List<ChainBlock> Tiles { get; } = [];
    internal string RoutingText { get; }
    internal string MixText => mixText;
    internal string LoopText => routing.Loop is { } loop ? MacText.T("Loop de efectos") + " · " + MacText.T(loop.Parallel ? "paralelo" : "serie") : "";
    internal IReadOnlyList<string> JackLabels => jackLabels;
    internal int ZoomPercent { get; private set; }
    /// <summary>The fixed measures of the stage (100 %); the zoom does not change them.</summary>
    internal FlowMetrics Metrics { get; private set; }
    /// <summary>The size of the stage at 100 %, in stage coordinates.</summary>
    internal Size StageSize => new(plan.Width, plan.Height);
    /// <summary>The width of the stage on screen (scaled by the zoom).</summary>
    internal double ContentWidth => plan.Width * Scale;
    internal double ViewportWidth => viewport.Bounds.Width;
    internal Size ViewportSize => viewport.Bounds.Size;
    /// <summary>The zoom as a factor: the stage is drawn at this scale.</summary>
    internal double Scale => ZoomPercent / 100.0;
    /// <summary>How far the canvas is scrolled (panned), in screen pixels.</summary>
    internal Vector ViewOffset => viewport.Offset;
    internal string SummaryFor(byte module) => summaryText.GetValueOrDefault(module) ?? "";
    /// <summary>The value lines under a tile.</summary>
    internal TextBlock SummaryBlockFor(byte module) => summaries[module];
    internal double TileTop(byte module) => Box(module).Y;
    internal Point LeftPort(byte module) => new(Box(module).X, Box(module).Y + Metrics.Thru);
    internal Point RightPort(byte module) => new(Box(module).Right, Box(module).Y + Metrics.Thru);
    /// <summary>Where the lanes enter the mix box (A at 28 % of its height, B at 72 %) and where the mix leaves it.</summary>
    internal (Point A, Point B, Point Out) MixPorts => (plan.MixA, plan.MixB, plan.MixOut);
    internal Rect MixBox => plan.Mix;
    internal Rect LaneBox(int group) => group == 1 ? plan.LaneA : plan.LaneB;
    internal Point? LoopBadge(string label) => badges.TryGetValue(label, out var badge) ? new Point(Canvas.GetLeft(badge) + badge.Width / 2, Canvas.GetTop(badge) + badge.Height / 2) : null;
    /// <summary>Kept for the editor: a redrawn flow takes the view of the last one when it is attached to the window (see <see cref="ViewState"/>).</summary>
    internal void KeepZoom() { }

    protected override Size MeasureOverride(Size availableSize)
    {
        autoHeight = double.IsPositiveInfinity(availableSize.Height);
        return base.MeasureOverride(availableSize);
    }

    /// <summary>The app opens the first preset of a window fitted; off by default so tests start at 100 %.</summary>
    internal static bool FitOnFirstView { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        if (!sessions.TryGetValue(top, out var kept))
        {
            if (!FitOnFirstView) return;
            // First view in this window: the whole chain, fitted and centred (the 100 % stage is wider than most windows).
            fitted = true;
            refit = true;
            return;
        }
        // The pan waits for the first layout (the scroll extent must exist); a fitted stage is fitted again to this area.
        pendingOffset = kept.Offset;
        fitted = kept.Fitted;
        refit = kept.Fitted;
        ApplyZoom(kept.Zoom, null);
    }
    /// <summary>A point of a control of the flow, in stage (cable) coordinates, from the real layout.</summary>
    internal Point StagePoint(Visual visual, Point point) => visual.TranslatePoint(point, stage) ?? throw new InvalidOperationException("Not on the stage.");
    /// <summary>The plug circle of a jack, in stage coordinates, from the real layout.</summary>
    internal Rect JackPlug(bool output)
    {
        var plug = (output ? jackOut : jackIn).Plug;
        return new Rect(StagePoint(plug, default), plug.Bounds.Size);
    }
    /// <summary>The left port of a block, or null when the routing leaves that block out of every group (it is not drawn).</summary>
    internal Point? LeftPortOrDefault(byte module) => plan.Rows.SelectMany(r => r).Any(i => i.Kind == ItemKind.Tile && i.Module == module) ? LeftPort(module) : null;

    Rect Box(byte module) => plan.Rows.SelectMany(r => r).First(i => i.Kind == ItemKind.Tile && i.Module == module).Box;

    // ---------- layout: one plan (boxes and cables) from the metrics, then the controls placed on it ----------

    /// <summary>The elements of a group's row: its blocks, with SEND / RETURN in the gaps where the loop is, or a placeholder for an empty lane.</summary>
    List<(ItemKind Kind, byte Module)> RowItems(int group)
    {
        var row = new List<(ItemKind, byte)>();
        var modules = Group(group);
        var (sendBefore, sendAfter, returnBefore, returnAfter) = LoopAnchors();
        if (group == 0 && sendBefore is null && sendAfter is null && routing.Loop is not null) { row.Add((ItemKind.Send, 0)); row.Add((ItemKind.Return, 0)); }
        foreach (var module in modules)
        {
            if (!byModule.ContainsKey(module)) continue;
            if (sendBefore == module) row.Add((ItemKind.Send, 0));
            if (returnBefore == module) row.Add((ItemKind.Return, 0));
            row.Add((ItemKind.Tile, module));
            if (sendAfter == module) row.Add((ItemKind.Send, 0));
            if (returnAfter == module) row.Add((ItemKind.Return, 0));
        }
        if (routing.Dual && group is 1 or 2 && !row.Any(i => i.Item1 == ItemKind.Tile)) row.Add((ItemKind.Placeholder, 0));
        return row;
    }

    /// <summary>The block each loop endpoint sits before, or after when it is past the last block of its group.</summary>
    (byte? SendBefore, byte? SendAfter, byte? ReturnBefore, byte? ReturnAfter) LoopAnchors()
    {
        if (routing.Loop is not { } loop) return default;
        (byte? Before, byte? After) Anchor(int group, int pos)
        {
            var modules = LoopGroup(group);
            if (modules.Length > 0) return pos < modules.Length ? (modules[Math.Max(pos, 0)], null) : (null, modules[^1]);
            // Empty group: after the last block of the groups before it, or before the first block of the chain.
            var before = Enumerable.Range(0, Math.Clamp(group, 0, 4)).Reverse().Select(LoopGroup).FirstOrDefault(g => g.Length > 0);
            if (before is not null) return (null, before[^1]);
            var order = FullOrder;
            return order.Length > 0 ? (order[0], null) : (null, null);
        }
        var send = Anchor(loop.SendGroup, loop.SendPos);
        var ret = Anchor(loop.ReturnGroup, loop.ReturnPos);
        return (send.Before, send.After, ret.Before, ret.After);
    }

    double ItemWidth(ItemKind kind, FlowMetrics m) => kind switch { ItemKind.Send => m.SendWidth, ItemKind.Return => m.ReturnWidth, _ => m.TileWidth };

    /// <summary>Places every element and every cable for <paramref name="m"/>. Pure arithmetic on whole pixels: the controls are put on these boxes afterwards.</summary>
    Plan BuildPlan(FlowMetrics m)
    {
        var p = new Plan();
        double top = m.StageTop;
        // A serial chain with an FX loop keeps room over the row for the box of the external pedals.
        if (!m.Dual && routing.Loop is not null) top = Math.Max(top, LoopBoxSize(m).Height + 26);
        double laneA = top + FlowMetrics.LaneLabel, laneB = top + m.LaneHeight + FlowMetrics.LaneGap + FlowMetrics.LaneLabel;
        double common = m.Dual ? Math.Round((laneA + laneB) / 2) : top;
        double x = FlowMetrics.StagePad;
        p.JackIn = new Rect(x, common, m.JackWidth, m.TileHeight);
        x += m.JackWidth;
        void Row(int group, double y)
        {
            foreach (var (kind, module) in RowItems(group))
            {
                x += m.Gap;
                double width = ItemWidth(kind, m);
                p.Rows[group].Add(new Item(kind, module, group, new Rect(x, y, width, m.TileHeight)));
                x += width;
            }
        }
        Row(0, common);
        if (m.Dual)
        {
            double lanesLeft = x + m.Gap + m.Split, lanesRight = lanesLeft;
            foreach (int group in (int[])[1, 2])
            {
                x = lanesLeft + m.LanePad - m.Gap;
                Row(group, group == 1 ? laneA : laneB);
                lanesRight = Math.Max(lanesRight, x + m.LanePad);
            }
            p.LaneA = new Rect(lanesLeft, top, lanesRight - lanesLeft, m.LaneHeight);
            p.LaneB = new Rect(lanesLeft, top + m.LaneHeight + FlowMetrics.LaneGap, lanesRight - lanesLeft, m.LaneHeight);
            x = lanesRight + m.Merge + m.Gap;
            p.Mix = new Rect(x, common, m.MixWidth, m.MixHeight); // top aligned with the blocks (artboard); out port stays on the cable
            x += m.MixWidth;
            Row(3, common);
        }
        x += m.Gap;
        p.JackOut = new Rect(x, common, m.JackWidth, m.TileHeight);
        x += m.JackWidth;
        p.Width = x + FlowMetrics.StagePad;
        p.Height = m.Dual ? top + 2 * m.LaneHeight + FlowMetrics.LaneGap + m.StageBottom : top + m.TileHeight + m.SummaryHeight + m.StageBottom;

        // Cables. A run is one unbroken line: gap cable, through an element on its port line, gap cable...
        Point Left(Item i) => new(i.Box.X, i.Box.Y + m.Thru);
        Point Right(Item i) => new(i.Box.Right, i.Box.Y + m.Thru);
        bool parallel = routing.Loop?.Parallel == true;
        Point Link(List<FlowCable> run, Point from, List<Item> items)
        {
            // Between SEND and RETURN the signal is out in the pedals: the row keeps a dotted direct path (artboard #wires .wd),
            // and in series nothing joins SEND straight to RETURN.
            bool inside = false;
            ItemKind? previous = null;
            foreach (var item in items)
            {
                if (!inside) run.Add(new FlowCable(from, Left(item), false));
                else if (parallel || !(previous == ItemKind.Send && item.Kind == ItemKind.Return)) run.Add(new FlowCable(from, Left(item), true));
                else run.Add(new FlowCable(from, Left(item), false, Hidden: true));
                if (item.Kind == ItemKind.Send) inside = true;
                if (item.Kind == ItemKind.Return) inside = false;
                previous = item.Kind;
                bool off = item.Kind == ItemKind.Placeholder || (item.Kind == ItemKind.Tile && !byModule[item.Module].BypassChecked);
                run.Add(new FlowCable(Left(item), Right(item), off, Through: true));
                from = Right(item);
            }
            return from;
        }
        double plugY = common + m.Thru;
        var plugIn = new Point(p.JackIn.X + m.JackWidth / 2 + FlowMetrics.Plug / 2, plugY);
        var plugOut = new Point(p.JackOut.X + m.JackWidth / 2 - FlowMetrics.Plug / 2, plugY);
        var first = new List<FlowCable>();
        p.Runs.Add(first);
        var end = Link(first, plugIn, p.Rows[0]);
        if (!m.Dual)
        {
            first.Add(new FlowCable(end, plugOut, false));
            PlanLoop(p, m);
            return p;
        }
        p.MixA = new Point(p.Mix.X, p.Mix.Y + Math.Round(p.Mix.Height * 0.28));
        p.MixB = new Point(p.Mix.X, p.Mix.Y + Math.Round(p.Mix.Height * 0.72));
        p.MixOut = new Point(p.Mix.Right, plugY);
        foreach (int group in (int[])[1, 2])
        {
            // Fork into the lane, along it, on to the right edge of the lanes, then the merge into the lane's port of the mix box.
            var lane = new List<FlowCable>();
            p.Runs.Add(lane);
            var laneEnd = Link(lane, end, p.Rows[group]);
            var edge = new Point(p.LaneA.Right, laneEnd.Y);
            if (laneEnd.X < edge.X) lane.Add(new FlowCable(laneEnd, edge, false));
            lane.Add(new FlowCable(edge, group == 1 ? p.MixA : p.MixB, false));
            // An empty lane passes the signal dry: its whole branch is dashed, up to the edges of the empty box.
            if (p.Rows[group] is [{ Kind: ItemKind.Placeholder }])
                for (int i = 0; i < lane.Count; i++) lane[i] = lane[i] with { Dashed = true };
        }
        var last = new List<FlowCable>();
        p.Runs.Add(last);
        last.Add(new FlowCable(Link(last, p.MixOut, p.Rows[3]), plugOut, false));
        PlanLoop(p, m);
        return p;
    }

    /// <summary>The corner radius of a loop wire that turns into the side of the box.</summary>
    const double LoopElbow = 8;

    /// <summary>
    /// Artboard .loopbox: centred over SEND and RETURN, 26 px above the SEND column, kept between the jack of its side and the lanes;
    /// a wire rises from the top of SEND into it and one comes down to the top of RETURN (into its side when the pill is not under it).
    /// </summary>
    void PlanLoop(Plan p, FlowMetrics m)
    {
        var items = p.Rows.SelectMany(r => r).ToList();
        var send = items.FirstOrDefault(i => i.Kind == ItemKind.Send);
        var ret = items.FirstOrDefault(i => i.Kind == ItemKind.Return);
        if (send is null || ret is null) return;
        var (w, h) = LoopBoxSize(m);
        double Centre(Item i) => i.Box.X + i.Box.Width / 2;
        double PillTop(Item i) => i.Box.Y + m.Thru - 10;
        bool output = m.Dual && send.Group == 3;
        double lo = output ? p.LaneA.Right + 6 : p.JackIn.Right + 8;
        double hi = (m.Dual && !output ? p.LaneA.X - 6 : p.JackOut.X - 8) - w;
        double x = hi < lo ? Math.Round((lo + hi) / 2) : Math.Min(hi, Math.Max(lo, Math.Round((Centre(send) + Centre(ret)) / 2 - w / 2)));
        // 26 px over the top of the SEND column (the blocks of its row), not over the pill: the box never covers a block.
        double y = Math.Max(0, Math.Round(send.Box.Y - 26 - h));
        var box = new Rect(x, y, w, h);
        p.LoopBox = box;
        double mid = Math.Round(y + h / 2);
        Point Attach(Item pill)
        {
            double px = Centre(pill);
            if (px >= box.Left + 3 && px <= box.Right - 3) return new Point(px, box.Bottom);
            return new Point(px < box.Left + 3 ? box.Left : box.Right, mid);
        }
        p.LoopWires.Add((new Point(Centre(send), PillTop(send)), Attach(send)));
        p.LoopWires.Add((Attach(ret), new Point(Centre(ret), PillTop(ret))));
    }

    /// <summary>Padding 4 9 5, a bold 11 px title and a 10 px line of 14 px each, 1 px border.</summary>
    (double Width, double Height) LoopBoxSize(FlowMetrics m)
    {
        var (title, line) = LoopBoxTexts(m);
        title.Measure(Size.Infinity);
        line.Measure(Size.Infinity);
        double text = Math.Max(title.DesiredSize.Width, line.DesiredSize.Width);
        return (Math.Ceiling(text) + 2 * 9 + 2, 4 + 14 + 14 + 5 + 2);
    }

    string LoopBoxLine => MacText.T("loop de efectos") + " · " + MacText.T(routing.Loop?.Parallel == true ? "en paralelo" : "en serie");

    (TextBlock Title, TextBlock Line) LoopBoxTexts(FlowMetrics m) => (
        new TextBlock { Text = MacText.T("Pedales externos"), FontSize = 11, LineHeight = 14, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap },
        new TextBlock { Text = LoopBoxLine, FontSize = 10, LineHeight = 14, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap });

    Control LoopBoxControl(Rect box, FlowMetrics m)
    {
        var (title, line) = LoopBoxTexts(m);
        var control = new Grid { Name = "LoopBox", Width = box.Width, Height = box.Height };
        control.Children.Add(new Avalonia.Controls.Shapes.Rectangle { RadiusX = 8, RadiusY = 8, Fill = UiTheme.Surface2, Stroke = UiTheme.Text3, StrokeThickness = 1, StrokeDashArray = [3, 2] });
        control.Children.Add(new StackPanel { Margin = new Thickness(10, 5, 10, 6), Children = { title, line } });
        Avalonia.Automation.AutomationProperties.SetName(control, MacText.T("Pedales externos") + ", " + LoopBoxLine);
        Canvas.SetLeft(control, box.X);
        Canvas.SetTop(control, box.Y);
        return control;
    }

    /// <summary>Lays the stage out at its fixed 100 % measures and puts every control on its box. The zoom never calls it: it only scales the stage.</summary>
    void Relayout()
    {
        var m = Metrics;
        plan = BuildPlan(m);
        stage.Children.Clear();
        badges.Clear();
        emptyLanes.Clear();
        stage.Width = plan.Width;
        stage.Height = plan.Height;
        cables.Width = plan.Width;
        cables.Height = plan.Height;
        stage.Children.Add(cables);
        if (m.Dual)
        {
            stage.Children.Add(LaneBoxControl(MacText.T("Rama A"), branchPan?.A, plan.LaneA, m));
            stage.Children.Add(LaneBoxControl(MacText.T("Rama B"), branchPan?.B, plan.LaneB, m));
            GroupLabel(0, MacText.T("Común"), MacText.T("antes de dividir"));
            GroupLabel(3, MacText.T("Común"), MacText.T("salida"));
        }
        foreach (var item in plan.Rows.SelectMany(r => r))
        {
            Control control = item.Kind switch
            {
                ItemKind.Tile => TileColumn(item.Module, m),
                ItemKind.Placeholder => Placeholder(item.Group, m),
                _ => LoopPill(item.Kind == ItemKind.Send ? "SEND" : "RETURN", item, m),
            };
            if (item.Kind is ItemKind.Send or ItemKind.Return) continue; // the pill placed itself, centred on the port line
            Canvas.SetLeft(control, item.Box.X);
            Canvas.SetTop(control, item.Box.Y);
            stage.Children.Add(control);
        }
        for (int group = 0; group < 4; group++) PlaceGroupEnd(group, m);
        if (m.Dual) stage.Children.Add(MixControl(m));
        if (plan.LoopBox is { } loopBox) stage.Children.Add(LoopBoxControl(loopBox, m));
        foreach (var (jack, box) in new[] { (jackIn, plan.JackIn), (jackOut, plan.JackOut) })
        {
            jack.Apply(m);
            Canvas.SetLeft(jack, box.X);
            Canvas.SetTop(jack, box.Y);
            stage.Children.Add(jack);
        }
        cables.InvalidateVisual();
    }

    Control TileColumn(byte module, FlowMetrics m)
    {
        byModule[module].Apply(m.Tile);
        var summary = summaries[module];
        summary.IsVisible = true;
        summary.Width = m.TileWidth;
        summary.Height = m.SummaryHeight;
        summary.FontSize = m.SummaryFont;
        summary.LineHeight = m.SummaryLine;
        return columns[module];
    }

    /// <summary>The artboard's lane box (.lane): faint fill, dashed outline, the lane's name in the 18 px over its tiles.</summary>
    static Control LaneBoxControl(string label, int? pan, Rect box, FlowMetrics m)
    {
        var lane = new Grid { Name = "Lane", Width = box.Width, Height = box.Height, IsHitTestVisible = false };
        lane.Children.Add(new Avalonia.Controls.Shapes.Rectangle { RadiusX = 10, RadiusY = 10, Fill = new SolidColorBrush(Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)), Stroke = UiTheme.Line2, StrokeThickness = 1, StrokeDashArray = [3, 2] });
        lane.Children.Add(new Border
        {
            Height = FlowMetrics.LaneLabel, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(m.LanePad, 0),
            Child = LaneLabel(label, pan),
        });
        Canvas.SetLeft(lane, box.X);
        Canvas.SetTop(lane, box.Y);
        return lane;
    }

    /// <summary>Artboard .lane-lab: the lane name in bold capitals, then "· pan −30" in the regular weight when the pan is known.</summary>
    static TextBlock LaneLabel(string label, int? pan)
    {
        var text = new TextBlock { FontSize = 9.5, LetterSpacing = 0.7, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
        string name = label.ToUpper(System.Globalization.CultureInfo.CurrentUICulture);
        if (pan is not { } value)
        {
            text.Text = name;
            text.FontWeight = FontWeight.Bold;
            return text;
        }
        text.Inlines!.Add(new Avalonia.Controls.Documents.Run(name) { FontWeight = FontWeight.Bold });
        text.Inlines.Add(new Avalonia.Controls.Documents.Run(" · pan " + Signed(value)) { FontWeight = FontWeight.Medium });
        return text;
    }

    /// <summary>Artboard .grp-lab: "COMÚN · antes de dividir" 16 px over the common blocks; the one of the end grows to the left.</summary>
    void GroupLabel(int group, string name, string note)
    {
        var row = plan.Rows[group];
        if (row.Count == 0) return;
        var label = new TextBlock { FontSize = 9.5, LineHeight = 12, LetterSpacing = 0.7, Foreground = UiTheme.Text2, IsHitTestVisible = false };
        label.Inlines!.Add(new Avalonia.Controls.Documents.Run(name.ToUpper(System.Globalization.CultureInfo.CurrentUICulture)) { FontWeight = FontWeight.Bold });
        label.Inlines.Add(new Avalonia.Controls.Documents.Run(" · " + note) { FontWeight = FontWeight.Medium });
        label.Measure(Size.Infinity);
        double w = label.DesiredSize.Width, start = row[0].Box.X, end = Math.Max(group == 3 ? plan.Mix.Right : start, row[^1].Box.Right - w);
        // It moves to the other end of its group when a loop wire would rise through it (artboard .grp-lab.flip).
        var rising = row.Where(i => i.Kind is ItemKind.Send or ItemKind.Return).Select(i => i.Box.X + i.Box.Width / 2).ToList();
        bool Hit(double at) => rising.Any(x => x > at - 6 && x < at + w + 6);
        double own = group == 3 ? end : start, other = group == 3 ? start : end;
        Canvas.SetLeft(label, Hit(own) && !Hit(other) && row[^1].Box.Right - start >= w ? other : own);
        Canvas.SetTop(label, row[0].Box.Y - 16);
        stage.Children.Add(label);
    }

    /// <summary>
    /// An empty lane (artboard .ph): a dashed box at least as tall as a tile, with "Rama vacía · arrastra un bloque aquí" wrapped inside it.
    /// The branch cable stops at its left and right edges (nothing is drawn inside); it grows into the summary room when the text needs it.
    /// </summary>
    Control Placeholder(int group, FlowMetrics m)
    {
        const double Pad = 5;
        var text = new TextBlock
        {
            Text = MacText.T("Rama vacía · arrastra un bloque aquí"), Width = Math.Max(1, m.TileWidth - 2 * Pad), FontSize = 10, LineHeight = 13,
            Foreground = UiTheme.Text2, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
        };
        text.Measure(new Size(text.Width, double.PositiveInfinity));
        double height = Math.Min(m.TileHeight + m.SummaryHeight, Math.Max(m.TileHeight, Math.Ceiling(text.DesiredSize.Height) + 2 * Pad));
        text.MaxHeight = height - 2 * Pad;
        var zone = new Canvas { Name = "EmptyLane", Width = m.TileWidth, Height = height, Background = Brushes.Transparent };
        zone.Children.Add(new Avalonia.Controls.Shapes.Rectangle { Width = m.TileWidth, Height = height, RadiusX = 9, RadiusY = 9, Stroke = UiTheme.Line2, StrokeThickness = 1, StrokeDashArray = [3, 2] });
        Canvas.SetLeft(text, Pad);
        Canvas.SetTop(text, Math.Max(Pad, Math.Round((height - text.DesiredSize.Height) / 2)));
        zone.Children.Add(text);
        ToolTip.SetTip(zone, text.Text);
        DragDrop.SetAllowDrop(zone, true);
        zone.AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = DragDropEffects.Move; e.Handled = true; });
        zone.AddHandler(DragDrop.DropEvent, (_, e) => { if (DropOnEmptyLane(group, e.DataTransfer.TryGetText())) e.Handled = true; });
        emptyLanes.Add(group);
        return zone;
    }

    readonly HashSet<int> emptyLanes = [];

    // ---------- moves (drag and drop, keyboard) ----------

    byte[] Group(int g) => g switch { 0 => routing.In, 1 => routing.A, 2 => routing.B, _ => routing.Out };
    // Loop endpoints address the routing groups; in a serial chain those are the cuts, not the drawn row.
    byte[] LoopGroup(int g) => !routing.Dual && routing.LoopGroups is { } cuts ? cuts[Math.Clamp(g, 0, 3)] : Group(g);
    int LoopGroupOf(byte module) { for (int g = 0; g < 4; g++) if (Array.IndexOf(LoopGroup(g), module) >= 0) return g; return 0; }
    int GroupOf(byte module) => Array.IndexOf(routing.In, module) >= 0 ? 0 : Array.IndexOf(routing.A, module) >= 0 ? 1 : Array.IndexOf(routing.B, module) >= 0 ? 2 : 3;
    byte[] FullOrder => [.. routing.In, .. routing.A, .. routing.B, .. routing.Out];

    /// <summary>A drop of a block ("<module>") or a loop endpoint ("loop:SEND"/"loop:RETURN") onto <paramref name="target"/>.</summary>
    bool DropOn(ChainBlock target, string? text)
    {
        if (text is null) return false;
        if (text.StartsWith("loop:", StringComparison.Ordinal))
        {
            int group = LoopGroupOf(target.Module);
            return MoveLoopEndpoint(text == "loop:SEND", group, Array.IndexOf(LoopGroup(group), target.Module));
        }
        if (!byte.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var source) || source == target.Module || !byModule.ContainsKey(source))
            return false;
        if (!routing.Dual)
        {
            var order = FullOrder.ToList();
            int from = order.IndexOf(source), to = order.IndexOf(target.Module);
            actions?.Move(source, from < to ? to - 1 : to);
            return true;
        }
        int targetGroup = GroupOf(target.Module);
        var members = Group(targetGroup).Where(m => m != source).ToList();
        actions?.MoveToGroup(source, targetGroup, members.IndexOf(target.Module));
        return true;
    }

    /// <summary>Drop on the placeholder of an empty lane (1 = A, 2 = B).</summary>
    internal bool DropOnEmptyLane(int group, string? text)
    {
        if (!routing.Dual || !emptyLanes.Contains(group) || text is null || !byte.TryParse(text, out var source) || !byModule.ContainsKey(source))
            return false;
        actions?.MoveToGroup(source, group, 0);
        return true;
    }

    bool MoveLoopEndpoint(bool send, int group, int position)
    {
        if (routing.Loop is not { } loop) return false;
        byte sendByte = (byte)((send ? group : loop.SendGroup) << 4 | (send ? position : loop.SendPos));
        byte returnByte = (byte)((send ? loop.ReturnGroup : group) << 4 | (send ? loop.ReturnPos : position));
        if (!ChainFx.ValidPair(sendByte, returnByte))
        {
            bool sameGroup = sendByte >> 4 == returnByte >> 4;
            string why = MacText.T(sameGroup ? "RETURN no puede ir antes que SEND en el mismo grupo." : "Esa combinación de SEND y RETURN no es válida en el pedal.");
            actions?.Announce(why);
            ShowMessage(why, bad: true);
            return false;
        }
        actions?.MoveEndpoint(send, group, position);
        return true;
    }

    /// <summary>Alt+←/→ moves a block one step; Alt+↑/↓ moves it to lane A/B (Dual Chain only).</summary>
    internal bool HandleKey(ChainBlock tile, Key key, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.Alt) return false;
        if (key is Key.Up or Key.Down)
        {
            if (!routing.Dual)
            {
                actions?.Announce(MacText.T("Activa la cadena doble para mover bloques entre ramas."));
                return true;
            }
            int lane = key == Key.Up ? 1 : 2;
            actions?.MoveToGroup(tile.Module, lane, Group(lane).Count(m => m != tile.Module));
            actions?.Announce($"{PresetDocument.Modules[tile.Module]} → " + MacText.T(lane == 1 ? "rama A" : "rama B"));
            return true;
        }
        if (key is not (Key.Left or Key.Right)) return false;
        int delta = key == Key.Right ? 1 : -1;
        if (!routing.Dual)
        {
            var order = FullOrder;
            int index = Array.IndexOf(order, tile.Module), next = index + delta;
            if (next < 0 || next >= order.Length) return true;
            actions?.Move(tile.Module, next);
            actions?.Announce($"{PresetDocument.Modules[tile.Module]} · " + MacText.T("posición") + $" {next + 1}");
            return true;
        }
        int group = GroupOf(tile.Module);
        var members = Group(group);
        int rank = Array.IndexOf(members, tile.Module) + delta;
        if (rank >= 0 && rank < members.Length)
        {
            actions?.MoveToGroup(tile.Module, group, rank);
            actions?.Announce($"{PresetDocument.Modules[tile.Module]} · " + MacText.T("posición") + $" {rank + 1}");
            return true;
        }
        // Past the edge of its group: start -> lane A, lanes -> end; going back, end -> lane A, lanes -> start.
        int target = delta > 0 ? group switch { 0 => 1, 1 or 2 => 3, _ => -1 } : group switch { 3 => 1, 1 or 2 => 0, _ => -1 };
        if (target < 0) return true;
        int targetRank = delta > 0 ? 0 : Group(target).Count(m => m != tile.Module);
        actions?.MoveToGroup(tile.Module, target, targetRank);
        actions?.Announce($"{PresetDocument.Modules[tile.Module]} → " + GroupName(target));
        return true;
    }

    static string GroupName(int group) => MacText.T(group switch { 0 => "inicio de la cadena", 1 => "rama A", 2 => "rama B", _ => "final de la cadena" });

    /// <summary>Drop of a block on the gap after the last block of a group (Dual Chain): it becomes that group's last block.</summary>
    internal bool DropAtGroupEnd(int group, string? text)
    {
        if (!routing.Dual || text is null || !byte.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var source) || !byModule.ContainsKey(source))
            return false;
        actions?.MoveToGroup(source, group, Group(group).Count(m => m != source));
        actions?.Announce($"{PresetDocument.Modules[source]} → " + GroupName(group));
        return true;
    }

    /// <summary>A drop target over the gap that follows the last element of a group (Dual Chain).</summary>
    void PlaceGroupEnd(int group, FlowMetrics m)
    {
        if (!routing.Dual || Group(group).Length == 0 || plan.Rows[group].Count == 0) return;
        var last = plan.Rows[group][^1].Box;
        double width = Math.Max(m.Gap, 12);
        var zone = new Border { Name = "GroupEnd", Width = width, Height = m.TileHeight, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6) };
        DragDrop.SetAllowDrop(zone, true);
        zone.AddHandler(DragDrop.DragEnterEvent, (_, _) => zone.Background = UiTheme.AccentBg);
        zone.AddHandler(DragDrop.DragLeaveEvent, (_, _) => zone.Background = Brushes.Transparent);
        zone.AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = DragDropEffects.Move; e.Handled = true; });
        zone.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            zone.Background = Brushes.Transparent;
            if (DropAtGroupEnd(group, e.DataTransfer.TryGetText())) e.Handled = true;
        });
        Canvas.SetLeft(zone, last.Right + (m.Gap - width) / 2);
        Canvas.SetTop(zone, last.Y);
        stage.Children.Add(zone);
    }

    /// <summary>A jack (.jack): the plug on the port line, its name under it at the outer edge, the L/R meter over the plug.</summary>
    sealed class Jack : Canvas
    {
        internal readonly Border Plug;
        internal readonly TextBlock Reading = new() { Text = "—", Height = 11, FontSize = 9.5, LineHeight = 11, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center, FontFeatures = [new FontFeature { Tag = "tnum", Value = 1 }] };
        internal readonly LevelMeter Bars = new() { HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock name;
        readonly StackPanel meter = new() { Spacing = 2, Width = MeterBox };
        readonly bool output;
        const double MeterBox = 64;

        internal Jack(string label, bool output)
        {
            this.output = output;
            Plug = new Border
            {
                Name = "JackPlug", Width = FlowMetrics.Plug, Height = FlowMetrics.Plug, CornerRadius = new CornerRadius(FlowMetrics.Plug / 2), BorderBrush = UiTheme.Cable, BorderThickness = new Thickness(2),
                // radial-gradient(circle, #05080b 0 4px, #5b6878 5px 100%) on the 8 px radius inside the border.
                Background = new RadialGradientBrush { GradientStops = { new GradientStop(Color.Parse("#05080B"), 0), new GradientStop(Color.Parse("#05080B"), 0.5), new GradientStop(Color.Parse("#5B6878"), 0.625), new GradientStop(Color.Parse("#5B6878"), 1) } },
            };
            name = new TextBlock { Text = label, FontSize = 10, LineHeight = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap };
            meter.Children.Add(Reading);
            meter.Children.Add(Bars);
            meter.Children.Add(new TextBlock { Text = "LR", Height = 9, FontSize = 8.5, LineHeight = 9, FontWeight = FontWeight.Bold, LetterSpacing = 2.5, Margin = new Thickness(2.5, 0, 0, 0), Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center });
            Children.Add(Plug);
            Children.Add(name);
            Children.Add(meter);
        }

        internal void Apply(FlowMetrics m)
        {
            Width = m.JackWidth;
            Height = m.TileHeight;
            SetLeft(Plug, m.JackWidth / 2 - FlowMetrics.Plug / 2);
            SetTop(Plug, m.Thru - FlowMetrics.Plug / 2);
            name.FontSize = 10;
            name.Measure(Size.Infinity);
            SetLeft(name, output ? m.JackWidth - name.DesiredSize.Width : 0);
            SetTop(name, m.Thru + 14);
            // Over the plug, from the top of the jack (40 px higher in dual) to 15 px above the port line.
            double height = m.Thru - 15 + m.MeterUp;
            meter.Height = height;
            Bars.Height = Math.Max(8, height - 11 - 9 - 2 * 2);
            SetLeft(meter, m.JackWidth / 2 - MeterBox / 2);
            SetTop(meter, -m.MeterUp);
        }
    }

    static string Signed(int value) => value > 0 ? $"+{value}" : value < 0 ? $"−{-value}" : "0";

    /// <summary>Padding 8 8 0 22; the lines never wrap or clip (white-space: nowrap).</summary>
    const double MixPadLeft = 22, MixPadRight = 8;

    static TextBlock MixCaption() => new()
    {
        Text = MacText.T("MEZCLA A/B"), FontSize = 10.5, LineHeight = 13, FontWeight = FontWeight.Bold, LetterSpacing = 0.9,
        Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>The mix box (.mix): where lanes A and B meet. BLEND with its bar, ALIGN and the phase of B; "A" and "B" mark the two ports.</summary>
    Control MixControl(FlowMetrics m)
    {
        string blend = $"{routing.Blend:0}", align = "ALIGN " + Signed(routing.Align);
        string phase = routing.InvertB ? MacText.T("Fase B invertida") : MacText.T("Fase B normal");
        mixText = $"{MacText.T("MEZCLA A/B")} BLEND {blend} ALIGN {routing.Align} {phase}";
        TextBlock Line(string text) => new() { Text = text, FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap };
        var lines = new StackPanel();
        lines.Children.Add(MixCaption());
        var big = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 6) };
        big.Children.Add(new TextBlock { Text = "BLEND", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1.5) });
        big.Children.Add(new TextBlock { Text = blend, FontSize = 16, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom });
        lines.Children.Add(big);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 0, 0, 3), ClipToBounds = false };
        bar.Children.Add(new Border { Background = UiTheme.Line2, CornerRadius = new CornerRadius(2) });
        double inner = m.MixWidth - 2 - MixPadLeft - MixPadRight;
        bar.Width = inner;
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(new Border { Width = 4, Height = 10, CornerRadius = new CornerRadius(2), Background = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Math.Round(inner * Math.Clamp(routing.Blend, 0, 100) / 100) - 2, -3, 0, -3) });
        lines.Children.Add(bar);
        {
            var ab = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            ab.Children.Add(new TextBlock { Text = "A", FontSize = 9.5, LineHeight = 13, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Left });
            ab.Children.Add(new TextBlock { Text = "B", FontSize = 9.5, LineHeight = 13, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Right });
            lines.Children.Add(ab);
            lines.Children.Add(Line(align + " " + MacText.T("muestras")));
            lines.Children.Add(Line(phase));
        }
        var content = new Grid { ClipToBounds = false };
        var free = new Canvas { Children = { lines } };
        lines.MinWidth = inner;
        Canvas.SetLeft(lines, MixPadLeft);
        Canvas.SetTop(lines, 8);
        content.Children.Add(free);
        // "A" and "B" next to the ports: 28 % and 72 % of the height, where the lane cables arrive.
        var ports = new Canvas { IsHitTestVisible = false };
        foreach (var (letter, at) in new[] { ("A", 0.28), ("B", 0.72) })
        {
            var port = new TextBlock { Text = letter, FontSize = 10, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text };
            port.Measure(Size.Infinity);
            Canvas.SetLeft(port, 7 - 1);
            Canvas.SetTop(port, Math.Round(m.MixHeight * at) - 1 - port.DesiredSize.Height / 2);
            ports.Children.Add(port);
        }
        content.Children.Add(ports);
        var box = new Border
        {
            Name = "MixBox", Width = m.MixWidth, Height = m.MixHeight, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 14, Color = Color.FromArgb(0x66, 0, 0, 0) }), Child = content,
        };
        Avalonia.Automation.AutomationProperties.SetName(box, mixText);
        Canvas.SetLeft(box, plan.Mix.X);
        Canvas.SetTop(box, plan.Mix.Y);
        return box;
    }

    /// <summary>SEND or RETURN (.lph .pill): a pill in the row, between blocks, on the port line. Drag it over a block to move that end of the loop.</summary>
    Control LoopPill(string label, Item item, FlowMetrics m)
    {
        var pill = new Border
        {
            Name = "Loop" + label, Width = item.Box.Width, Height = 20, Background = UiTheme.Surface2, BorderBrush = UiTheme.Cable, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10),
            Child = new TextBlock { Text = label, FontSize = 9, FontWeight = FontWeight.ExtraBold, LetterSpacing = 0.4, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DragCursor.Apply(pill);
        Canvas.SetLeft(pill, item.Box.X);
        Canvas.SetTop(pill, item.Box.Y + m.Thru - 10);
        Avalonia.Automation.AutomationProperties.SetName(pill, label);
        ToolTip.SetTip(pill, MacText.T("Arrastra sobre un bloque para mover este punto del loop"));
        pill.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(pill).Properties.IsLeftButtonPressed) return;
            e.Handled = true; // a drag of the pill, not a pan of the canvas
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText($"loop:{label}"));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        };
        stage.Children.Add(pill);
        badges[label] = pill;
        return pill;
    }

    /// <summary>The cables that are drawn between elements, in stage coordinates (the line inside an element is the element's own).</summary>
    internal IReadOnlyList<FlowCable> Cables => [.. plan.Runs.SelectMany(run => run).Where(c => !c.Through && !c.Hidden)];

    /// <summary>The box of the external pedals, in stage coordinates, when the preset has an FX loop.</summary>
    internal Rect? LoopBoxRect => plan.LoopBox;
    /// <summary>The two loop wires: SEND (top of the pill) into the box, the box down to RETURN (top of the pill).</summary>
    internal IReadOnlyList<(Point From, Point To)> LoopWires => plan.LoopWires;

    /// <summary>
    /// Every unbroken line of the flow, segment by segment: a serial chain is one run from the input plug to the output plug;
    /// a dual chain is four (common start, lane A, lane B, common end). Inside a run each segment starts where the one before ends.
    /// </summary>
    internal IReadOnlyList<IReadOnlyList<FlowCable>> CableRuns => plan.Runs;

    /// <summary>Cmd + / Cmd − / Cmd 0 (Ctrl on other systems).</summary>
    internal bool HandleZoomKey(Key key, KeyModifiers modifiers)
    {
        if (modifiers is not (KeyModifiers.Meta or KeyModifiers.Control) && modifiers != (KeyModifiers.Meta | KeyModifiers.Shift)) return false;
        switch (key)
        {
            case Key.OemPlus or Key.Add: ZoomIn(); return true;
            case Key.OemMinus or Key.Subtract: ZoomOut(); return true;
            case Key.D0 or Key.NumPad0: SetZoom(100, say: true); return true;
            default: return false;
        }
    }

    /// <summary>To the next multiple of 10 (a fitted 73 % goes to 80 %).</summary>
    internal void ZoomIn() => SetZoom((ZoomPercent / ZoomStep + 1) * ZoomStep);
    /// <summary>To the previous multiple of 10 (a fitted 73 % goes to 70 %).</summary>
    internal void ZoomOut() => SetZoom((ZoomPercent + ZoomStep - 1) / ZoomStep * ZoomStep - ZoomStep);
    /// <summary>"Ajustar": the largest zoom (50 %-150 %) that shows the whole stage, centred.</summary>
    internal void ZoomToFit()
    {
        Fit();
        if (TopLevel.GetTopLevel(this) is not null)
            ShowMessage(MacText.T("Zoom de la ruta") + $": {ZoomPercent} %" + MacText.T(", ajustada al ancho") + ".");
    }
    /// <summary>Pressed while the stage is fitted ("Ajustar"); any other zoom releases it.</summary>
    internal bool FitPressed => fitted;

    void Fit()
    {
        var area = viewport.Bounds.Size;
        fitted = true;
        if (area.Width <= 0 || area.Height <= 0 || plan.Width <= 0) { refit = true; FitLook(); return; }
        refit = false;
        double scale = autoHeight ? area.Width / plan.Width : Math.Min(area.Width / plan.Width, area.Height / plan.Height);
        ApplyZoom(Math.Clamp((int)Math.Floor(scale * 100 + 1e-6), MinZoom, MaxZoom), null);
        // Centred: when even 50 % is bigger than the area, the view shows the middle of the stage.
        Layout();
        ScrollTo(new Vector((viewport.Extent.Width - viewport.Viewport.Width) / 2, (viewport.Extent.Height - viewport.Viewport.Height) / 2));
        Remember();
    }

    /// <param name="anchor">A point of the viewport that keeps showing the same point of the stage (the pointer); the centre when null.</param>
    void SetZoom(int percent, Point? anchor = null, bool say = false)
    {
        int zoom = Math.Clamp(percent, MinZoom, MaxZoom);
        bool wasFitted = fitted;
        fitted = false;
        if (zoom == ZoomPercent && !say)
        {
            if (wasFitted) { FitLook(); Remember(); }
            return;
        }
        ApplyZoom(zoom, anchor ?? new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2));
        // The editor rebuilds the flow and steps it back to the zoom it had before showing it: only a zoom the user sees is reported.
        if (TopLevel.GetTopLevel(this) is null) return;
        ShowMessage(MacText.T("Zoom de la ruta") + $": {zoom} %.");
    }

    void ApplyZoom(int zoom, Point? anchor)
    {
        // The stage point under the anchor, before the scale changes.
        Point? fixedPoint = anchor is { } at && TopLevel.GetTopLevel(this) is not null && viewport.Bounds.Width > 0 ? viewport.TranslatePoint(at, stage) : null;
        ZoomPercent = zoom;
        zoomLabel.Text = $"{zoom} %";
        zoomOutButton.IsEnabled = zoom > MinZoom;
        zoomInButton.IsEnabled = zoom < MaxZoom;
        zoomBox.LayoutTransform = new ScaleTransform(Scale, Scale);
        FitLook();
        if (fixedPoint is { } point && anchor is { } screen)
        {
            Layout();
            if (stage.TranslatePoint(point, stageHost) is { } now) ScrollTo(new Vector(now.X - screen.X, now.Y - screen.Y));
        }
        Remember();
    }

    /// <summary>Artboard .zb.fit[aria-pressed="true"]: pressed while the stage is fitted.</summary>
    void FitLook()
    {
        fitButton.Background = fitted ? UiTheme.Surface3 : UiTheme.Surface2;
        fitButton.BorderBrush = fitted ? UiTheme.Text2 : UiTheme.Line2;
    }

    /// <summary>Lays the canvas out now, so the scroll extent matches the new scale before the view is moved.</summary>
    void Layout()
    {
        adjusting = true;
        try { viewport.UpdateLayout(); }
        finally { adjusting = false; }
    }

    /// <summary>Scrolls (pans) the canvas, kept inside the scaled stage.</summary>
    void ScrollTo(Vector offset)
    {
        double maxX = Math.Max(0, viewport.Extent.Width - viewport.Viewport.Width), maxY = Math.Max(0, viewport.Extent.Height - viewport.Viewport.Height);
        viewport.Offset = new Vector(Math.Clamp(offset.X, 0, maxX), Math.Clamp(offset.Y, 0, maxY));
    }

    /// <summary>After a layout: a kept pan is restored once the stage has its size, a fitted stage is fitted again to a new area.</summary>
    void Settle()
    {
        if (adjusting || viewport.Bounds.Width <= 0 || viewport.Extent.Width <= 0) return;
        if (refit)
        {
            pendingOffset = null;
            Fit();
            return;
        }
        if (pendingOffset is not { } offset) return;
        pendingOffset = null;
        ScrollTo(offset);
        Remember();
    }

    /// <summary>Keeps the view for the next redraw of the flow in this session.</summary>
    void Remember()
    {
        if (pendingOffset is not null || TopLevel.GetTopLevel(this) is not { } top) return;
        sessions.AddOrUpdate(top, new ViewState(ZoomPercent, viewport.Offset, fitted));
    }

    /// <summary>Marks the blocks the selected scene changes (amber border and a badge with the scene); an empty set clears the marks.</summary>
    internal void MarkSceneChanges(IReadOnlySet<byte> modules, string? scene = null)
    {
        foreach (var tile in Tiles)
        {
            tile.SceneName = scene;
            tile.SceneChanged = modules.Contains(tile.Module);
        }
    }

    /// <summary>Artboard .zb: 28 x 28, the minus and plus drawn as 10 px strokes so they sit on the centre.</summary>
    static Button ZoomButton(string icon, string name, Action action)
    {
        var button = UiButtons.IconOnly(ButtonKind.Zoom, icon, 28, 28, 1.8);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Draws the cables under the tiles (artboard #wires): straight on one row, an S-curve between rows (fork and merge).</summary>
    sealed class CableLayer : Control
    {
        // A dark 6 px shadow under a 2 px cable, round caps.
        static readonly Pen Shadow = new(new SolidColorBrush(Color.FromArgb(0xB3, 0x05, 0x08, 0x0B)), 6, lineCap: PenLineCap.Round);
        static readonly Pen Solid = new(UiTheme.Cable, 2, lineCap: PenLineCap.Round);
        static readonly Pen Dashed = new(UiTheme.Text3, 1.5, new DashStyle([2 / 1.5, 4 / 1.5], 0));
        // Artboard #wires .wl: 2 px live-green dots 18 px apart over the cables while live.
        static readonly Pen LiveDots = new(UiTheme.Live, 2, new DashStyle([0.5, 8.5], 0), lineCap: PenLineCap.Round);
        readonly SignalFlowView owner;

        internal CableLayer(SignalFlowView owner)
        {
            this.owner = owner;
            IsHitTestVisible = false;
        }

        static void Trace(StreamGeometryContext g, FlowCable cable)
        {
            g.BeginFigure(cable.From, false);
            if (Math.Abs(cable.From.Y - cable.To.Y) < 0.5) g.LineTo(cable.To);
            else
            {
                double mid = (cable.From.X + cable.To.X) / 2;
                g.CubicBezierTo(new Point(mid, cable.From.Y), new Point(mid, cable.To.Y), cable.To);
            }
            g.EndFigure(false);
        }

        /// <summary>A loop wire: straight up or down when the pill is under the box, else up to the box's middle, a rounded corner and into its side.</summary>
        static void TraceLoop(StreamGeometryContext g, (Point From, Point To) wire, bool up)
        {
            var (pill, box) = up ? (wire.From, wire.To) : (wire.To, wire.From);
            if (Math.Abs(pill.X - box.X) < 0.5)
            {
                g.BeginFigure(wire.From, false);
                g.LineTo(wire.To);
                g.EndFigure(false);
                return;
            }
            bool left = pill.X < box.X;
            double k = Math.Min(LoopElbow, Math.Abs(box.X - pill.X));
            var corner = new Point(pill.X, box.Y + k);
            var turn = new Point(pill.X + (left ? k : -k), box.Y);
            if (up)
            {
                g.BeginFigure(pill, false);
                g.LineTo(corner);
                g.QuadraticBezierTo(new Point(pill.X, box.Y), turn);
                g.LineTo(box);
            }
            else
            {
                g.BeginFigure(box, false);
                g.LineTo(turn);
                g.QuadraticBezierTo(new Point(pill.X, box.Y), corner);
                g.LineTo(pill);
            }
            g.EndFigure(false);
        }

        public override void Render(DrawingContext context)
        {
            var drawn = owner.Cables;
            var wires = owner.LoopWires;
            foreach (bool dashed in new[] { false, true })
            {
                var geometry = new StreamGeometry();
                bool any = false;
                using (var g = geometry.Open())
                {
                    foreach (var cable in drawn.Where(c => c.Dashed == dashed))
                    {
                        Trace(g, cable);
                        any = true;
                    }
                    if (!dashed)
                        for (int i = 0; i < wires.Count; i++)
                        {
                            TraceLoop(g, wires[i], up: i == 0);
                            any = true;
                        }
                }
                if (!any) continue;
                if (!dashed) context.DrawGeometry(null, Shadow, geometry);
                context.DrawGeometry(null, dashed ? Dashed : Solid, geometry);
                if (!dashed && owner.live) context.DrawGeometry(null, LiveDots, geometry);
            }
        }
    }
}
