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
}

/// <summary>
/// Every measure of the flow at one zoom and size set (artboard 04: --gap, --jack-w, --tw, --tile-h, --thru-y, --delta-h...).
/// Tiles, jacks, mix box and cables are all placed from these numbers: nothing is scaled with a transform.
/// </summary>
internal sealed record FlowMetrics(
    bool Dual, bool Compact, int Zoom, double TileWidth, double TileHeight, double Thru, double SummaryHeight, double Gap, double JackWidth,
    double Split, double Merge, double MixWidth, double MixHeight, double LanePad, double SendWidth, double ReturnWidth,
    double StageTop, double StageBottom, double LaneBottom, double MeterUp, double Type, TileMetrics Tile)
{
    internal const int LowZoom = 80;
    internal const double LaneLabel = 18, LaneGap = 12, StagePad = 4, Plug = 20;
    /// <summary>Under 80 % the blocks are tighter (smaller paddings and names); numbers, summaries and the mix caption stay (main-fidelity L8).</summary>
    internal bool Low => Zoom < LowZoom;
    /// <summary>The value lines under a tile: they follow the zoom below 100 %, never under 9 px.</summary>
    internal double SummaryFont => SummaryFontFor(Compact, Zoom, Type);
    internal double SummaryLine => SummaryLineFor(Compact, Zoom, Type);
    static double SummaryFontFor(bool compact, int zoom, double type) => Math.Max(9, (compact ? 10 : 10.5) * (zoom < 100 ? zoom / 100.0 : type));
    static double SummaryLineFor(bool compact, int zoom, double type) => Math.Round(13 * SummaryFontFor(compact, zoom, type) / (compact ? 10 : 10.5));
    internal double LaneHeight => LaneLabel + TileHeight + SummaryHeight + LaneBottom;

    /// <param name="tile100">Width of a tile at 100 % (the chain fits the stage); the zoom scales it.</param>
    internal static FlowMetrics For(bool dual, bool compact, bool shortWindow, int zoom, double tile100)
    {
        double z = zoom / 100.0;
        bool low = zoom < LowZoom;
        double zh = z < 1 ? 1 - (1 - z) * 0.8 : 1 + (z - 1) * 0.5;
        double zf = z < 1 ? Math.Max(0.8, z) : 1 + (z - 1) * 0.4;
        double type = Math.Max(1, zf);
        double gap = compact ? (dual ? 7 : 8) : 10, jack = compact ? 32 : 40;
        double baseTile = dual ? 104 : 128, baseThru = dual ? 72 : 87, baseSummary = dual ? 44 : 48;
        double nameSize = dual ? (compact ? 11 : 13) : compact ? (shortWindow ? 12 : 13) : 15, nameLine = dual ? 16 : 18;
        double tileHeight = Math.Max(70, Math.Round(baseTile * zh));
        double thru = Math.Round(tileHeight * baseThru / baseTile);
        // A summary is up to three lines under a 5 px pad (TileColumn): never less, or zooms under 100 % cut it.
        double summary = Math.Max(5 + 3 * SummaryLineFor(compact, zoom, type), Math.Round(baseSummary * (z > 1 ? 1 + (z - 1) * 1.2 : zh)));
        double width = Math.Floor(Math.Max(z < 1 ? 60 : 0, z * tile100));
        double mix = compact ? 96 : 122;
        var tile = new TileMetrics(
            width, tileHeight, thru,
            low ? 10.5 : Math.Clamp(nameSize * zf, 10.5, 19), low ? 12 : Math.Max(12, Math.Round(nameLine * zf)),
            low ? 4 : Math.Max(4, Math.Round((dual ? 10 : 13) * zh)), z < 1 || (dual && compact) ? 3 : compact ? 6 : 8,
            low ? 3 : Math.Max(3, Math.Round((dual ? 7 : 11) * zh)), type, low, Number: true);
        return new FlowMetrics(
            dual, compact, zoom, width, tileHeight, thru, summary,
            Math.Round(Math.Max(6, gap * z)), 2 * Math.Round(Math.Max(jack, jack * z) / 2),
            Math.Round(Math.Max(14, (compact ? (dual ? 20 : 24) : 36) * z)), Math.Round(Math.Max(12, (compact ? (dual ? 16 : 18) : 30) * z)),
            Math.Round(Math.Max(low ? 92 : mix, mix * z)), low ? 80 : 124, compact ? (dual ? 3 : 4) : 8,
            compact ? (dual ? 32 : 34) : 40, compact ? (dual ? 44 : 46) : 54,
            dual ? 6 : 24, low ? 6 : dual ? 2 : 10, low ? 0 : 4, dual ? 40 : 0, type, tile);
    }
}

internal sealed class SignalFlowView : Grid
{
    const int MinZoom = 60, MaxZoom = 150, ZoomStep = 10;
    /// <summary>The artboard switches to its compact size set when the main area is under 1168 px; the stage is that minus the flow's 2 x 12 padding.</summary>
    const double CompactBelow = 1168 - 24;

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
    readonly WrapPanel legendItems = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock message = new() { FontSize = 11.5, LineHeight = 16, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, IsVisible = false };
    readonly Avalonia.Threading.DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    TextBlock? dragHint;
    Plan plan = new();
    bool? compactOverride;
    bool compact, shortWindow;
    double stageWidth;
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
        branchPan = routing.Pan;
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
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
        // The chain is centred in the visible area: when the splitter makes the flow taller (or the window wider),
        // the stage host fills the viewport and centres the stage; it only scrolls when the chain is bigger.
        var stageHost = new Grid { Name = "FlowStageHost" };
        stageHost.Children.Add(stage);
        stage.VerticalAlignment = VerticalAlignment.Center;
        viewport.Content = stageHost;
        viewport.PropertyChanged += (_, e) =>
        {
            if (e.Property != ScrollViewer.ViewportProperty) return;
            stageHost.MinWidth = viewport.Viewport.Width;
            stageHost.MinHeight = viewport.Viewport.Height;
        };
        Grid.SetRow(viewport, 1);
        Children.Add(viewport);
        var footer = Legend();
        Grid.SetRow(footer, 2);
        Children.Add(footer);
        SetUsbAudio(false);
        ToolTip.SetTip(InputMeter, MacText.T("La GP-200 envía un solo par estéreo por USB: se mide en Salida."));
        Meter.Updated += () => jackOut.Reading.Text = !Meter.HasSignal ? "—" : Meter.PeakDb <= UsbAudioMeter.FloorDb ? "−∞ dB" : $"{Meter.PeakDb:0} dB".Replace('-', '−');
        messageTimer.Tick += (_, _) => ClearMessage();
        ApplyZoom(100);
        viewport.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0) return;
            var top = TopLevel.GetTopLevel(this);
            bool nowCompact = compactOverride ?? e.NewSize.Width < CompactBelow;
            bool nowShort = top is not null && top.ClientSize.Height <= 820;
            if (dragHint is not null && top is not null && !routing.Dual)
                dragHint.Text = top.ClientSize.Width <= 1240 ? MacText.T("Arrastra para reordenar") : legend[^1];
            if (Math.Abs(e.NewSize.Width - 2 * FlowMetrics.StagePad - stageWidth) < 0.5 && nowCompact == compact && nowShort == shortWindow) return;
            stageWidth = e.NewSize.Width - 2 * FlowMetrics.StagePad;
            compact = nowCompact;
            shortWindow = nowShort;
            Relayout();
        };
        viewport.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            // Cmd/Ctrl + wheel zooms; a plain wheel scrolls.
            if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0 || e.Delta.Y == 0) return;
            if (e.Delta.Y > 0) ZoomIn(); else ZoomOut();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        double pinch = 0;
        viewport.AddHandler(Gestures.PointerTouchPadGestureMagnifyEvent, (_, e) =>
        {
            pinch += e.Delta.X + e.Delta.Y;
            if (Math.Abs(pinch) < 0.1) return;
            if (pinch > 0) ZoomIn(); else ZoomOut();
            pinch = 0;
            e.Handled = true;
        });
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
    internal void ToggleDual() => actions?.SetDual(!routing.Dual);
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
        Grid.SetColumn(zoom, 4);
        bar.Children.Add(zoom);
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
        ToolTip.SetTip(dualSwitch, MacText.T("Cadena doble: divide la señal en las ramas A y B y las mezcla"));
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

    Control Legend()
    {
        legend.Add(MacText.T("De izquierda a derecha: el orden en que suena"));
        legend.Add(MacText.T("Punteado: apagado, la señal pasa igual"));
        legend.Add(MacText.T("Ámbar: lo cambia la escena (antes→ahora)"));
        if (routing.Dual) legend.Add(MacText.T("Las ramas suenan a la vez; BLEND las mezcla"));
        legend.Add(routing.Dual ? MacText.T("Arrastra para reordenar") : MacText.T("Arrastra para reordenar · con teclado, ⌥ y flechas"));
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
            icon.VerticalAlignment = VerticalAlignment.Center;
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 14, 3) };
            item.Children.Add(icon);
            var text = new TextBlock { Text = legend[i], FontSize = 11.5, LineHeight = 16, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
            if (i == legend.Count - 1) dragHint = text;
            item.Children.Add(text);
            legendItems.Children.Add(item);
        }
        // The result of the last zoom or invalid drop takes the place of the legend for a few seconds (artboard .flowmsg).
        var row = new Grid { Children = { legendItems, message } };
        return new Border { Child = row, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(4, 4, 4, 0), Padding = new Thickness(0, 5, 0, 0), MinHeight = 22 };
    }

    /// <summary>What the legend row says right now instead of the legend; empty when the legend shows.</summary>
    internal string Message => message.IsVisible ? message.Text ?? "" : "";

    void ShowMessage(string text, bool bad = false)
    {
        message.Text = text;
        message.Foreground = bad ? UiTheme.Danger : UiTheme.Text;
        message.IsVisible = true;
        legendItems.Opacity = 0;
        messageTimer.Stop();
        messageTimer.Start();
    }

    void ClearMessage()
    {
        messageTimer.Stop();
        message.IsVisible = false;
        legendItems.Opacity = 1;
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
    internal FlowMetrics Metrics { get; private set; } = FlowMetrics.For(false, false, false, 100, 112);
    internal double ContentWidth => plan.Width;
    internal double ViewportWidth => viewport.Bounds.Width;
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
    /// <summary>Kept for the editor: the flow used to fit itself on first show; 100 % now fits by definition.</summary>
    internal void KeepZoom() { }
    /// <summary>A point of a control of the flow, in stage (cable) coordinates, from the real layout.</summary>
    internal Point StagePoint(Visual visual, Point point) => visual.TranslatePoint(point, stage) ?? throw new InvalidOperationException("Not on the stage.");
    /// <summary>The plug circle of a jack, in stage coordinates, from the real layout.</summary>
    internal Rect JackPlug(bool output)
    {
        var plug = (output ? jackOut : jackIn).Plug;
        return new Rect(StagePoint(plug, default), plug.Bounds.Size);
    }
    /// <summary>The compact size set (artboard .app.compact). Set by the width of the stage; assigning it fixes it.</summary>
    internal bool Compact
    {
        get => compact;
        set { compactOverride = value; compact = value; Relayout(); }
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
            p.Mix = new Rect(x, Math.Round(common + m.Thru - m.MixHeight / 2), m.MixWidth, m.MixHeight);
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

    /// <summary>Padding 4 9 5, a bold 11 px title and a 10 px line of 14 px each (the line goes under 80 %), 1 px border.</summary>
    (double Width, double Height) LoopBoxSize(FlowMetrics m)
    {
        var (title, line) = LoopBoxTexts(m);
        title.Measure(Size.Infinity);
        line.Measure(Size.Infinity);
        double text = Math.Max(title.DesiredSize.Width, m.Low ? 0 : line.DesiredSize.Width);
        return (Math.Ceiling(text) + 2 * 9 + 2, 4 + 14 + (m.Low ? 0 : 14) + 5 + 2);
    }

    string LoopBoxLine => MacText.T("loop de efectos") + " · " + MacText.T(routing.Loop?.Parallel == true ? "en paralelo" : "en serie");

    (TextBlock Title, TextBlock Line) LoopBoxTexts(FlowMetrics m) => (
        new TextBlock { Text = MacText.T("Pedales externos"), FontSize = 11, LineHeight = 14, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap },
        new TextBlock { Text = LoopBoxLine, FontSize = 10, LineHeight = 14, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap, IsVisible = !m.Low });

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

    /// <summary>The metrics for the current zoom, size set and stage width: at 100 % the chain fits the stage, tiles capped at 112 (100 in dual).</summary>
    FlowMetrics ComputeMetrics()
    {
        bool dual = routing.Dual;
        double cap = dual ? 100 : 112, tile100 = cap;
        if (stageWidth > 0)
        {
            // Everything that is not a tile, measured on a plan at 100 % with tiles of no width.
            var bare = BuildPlan(FitMixCaption(FlowMetrics.For(dual, compact, shortWindow, 100, 0)));
            int tiles(int g) => bare.Rows[g].Count(i => i.Kind is ItemKind.Tile or ItemKind.Placeholder);
            int cols = Math.Max(1, tiles(0) + Math.Max(tiles(1), tiles(2)) + tiles(3));
            tile100 = Math.Clamp(Math.Floor((stageWidth + 2 * FlowMetrics.StagePad - bare.Width) / cols), 40, cap);
            // Lanes of different length: the longer lane in tiles is not always the wider one without them.
            while (tile100 > 40 && BuildPlan(FitMixCaption(FlowMetrics.For(dual, compact, shortWindow, 100, tile100))).Width > stageWidth + 2 * FlowMetrics.StagePad) tile100--;
        }
        return FitMixCaption(FlowMetrics.For(dual, compact, shortWindow, ZoomPercent, tile100));
    }

    /// <summary>Recomputes the measures and puts every control on its box. Called on zoom, on a new stage width and on a change of size set.</summary>
    void Relayout()
    {
        var m = Metrics = ComputeMetrics();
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
            Text = MacText.T("Rama vacía · arrastra un bloque aquí"), Width = Math.Max(1, m.TileWidth - 2 * Pad), FontSize = m.Compact ? 9.5 : 10, LineHeight = m.Compact ? 12 : 13,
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
            name.FontSize = m.Dual && m.Compact ? 9.5 : 10;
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

    /// <summary>Padding 8 8 0 22 (19 / 4 at the sides in compact, 6 4 0 17 simplified); the lines never wrap or clip (white-space: nowrap).</summary>
    static (double Left, double Right) MixPads(FlowMetrics m) => (m.Low ? 17 : m.Compact ? 19 : 22, m.Low || m.Compact ? 4 : 8);

    /// <summary>"MEZCLA A/B": kept at every zoom (main-fidelity L8), tighter in the simplified and compact boxes.</summary>
    static TextBlock MixCaption(FlowMetrics m) => new()
    {
        Text = MacText.T("MEZCLA A/B"), FontSize = m.Low || m.Compact ? 9.5 : 10.5, LineHeight = 13, FontWeight = FontWeight.Bold, LetterSpacing = m.Low || m.Compact ? 0.4 : 0.9,
        Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>The simplified and compact mix boxes are never narrower than their caption and paddings; the roomy one keeps the artboard's 122.</summary>
    static FlowMetrics FitMixCaption(FlowMetrics m)
    {
        if (!m.Dual || !(m.Low || m.Compact)) return m;
        var caption = MixCaption(m);
        caption.Measure(Size.Infinity);
        var (left, right) = MixPads(m);
        return m with { MixWidth = Math.Max(m.MixWidth, Math.Ceiling(caption.DesiredSize.Width) + left + right + 2) };
    }

    /// <summary>The mix box (.mix): where lanes A and B meet. BLEND with its bar, ALIGN and the phase of B; "A" and "B" mark the two ports.</summary>
    Control MixControl(FlowMetrics m)
    {
        bool low = m.Low;
        string blend = $"{routing.Blend:0}", align = "ALIGN " + Signed(routing.Align);
        string phase = routing.InvertB ? MacText.T("Fase B invertida") : MacText.T("Fase B normal");
        mixText = $"{MacText.T("MEZCLA A/B")} BLEND {blend} ALIGN {routing.Align} {phase}";
        TextBlock Line(string text) => new() { Text = text, FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap };
        var lines = new StackPanel();
        lines.Children.Add(MixCaption(m));
        var big = new StackPanel { Orientation = low ? Orientation.Vertical : Orientation.Horizontal, Margin = low ? new Thickness(0, 0, 0, 5) : new Thickness(0, 3, 0, 6) };
        big.Children.Add(new TextBlock { Text = "BLEND", FontSize = low ? 10 : 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, low ? 0 : 1.5) });
        big.Children.Add(new TextBlock { Text = blend, FontSize = low ? 15 : 16, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, Margin = new Thickness(low ? 0 : 3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom });
        lines.Children.Add(big);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 0, 0, 3), ClipToBounds = false };
        bar.Children.Add(new Border { Background = UiTheme.Line2, CornerRadius = new CornerRadius(2) });
        var (padLeft, padRight) = MixPads(m);
        double inner = m.MixWidth - 2 - padLeft - padRight;
        bar.Width = inner;
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(new Border { Width = 4, Height = 10, CornerRadius = new CornerRadius(2), Background = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Math.Round(inner * Math.Clamp(routing.Blend, 0, 100) / 100) - 2, -3, 0, -3) });
        lines.Children.Add(bar);
        if (!low)
        {
            var ab = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            ab.Children.Add(new TextBlock { Text = "A", FontSize = 9.5, LineHeight = 13, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Left });
            ab.Children.Add(new TextBlock { Text = "B", FontSize = 9.5, LineHeight = 13, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Right });
            lines.Children.Add(ab);
            lines.Children.Add(Line(m.Compact ? align : align + " " + MacText.T("muestras")));
            lines.Children.Add(Line(phase));
        }
        var content = new Grid { ClipToBounds = false };
        var free = new Canvas { Children = { lines } };
        lines.MinWidth = inner;
        Canvas.SetLeft(lines, padLeft);
        Canvas.SetTop(lines, low ? 6 : 8);
        content.Children.Add(free);
        // "A" and "B" next to the ports: 28 % and 72 % of the height, where the lane cables arrive.
        var ports = new Canvas { IsHitTestVisible = false };
        foreach (var (letter, at) in new[] { ("A", 0.28), ("B", 0.72) })
        {
            var port = new TextBlock { Text = letter, FontSize = 10, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text };
            port.Measure(Size.Infinity);
            Canvas.SetLeft(port, (low ? 5 : 7) - 1);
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
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = label, FontSize = m.Compact ? 8.5 : 9, FontWeight = FontWeight.ExtraBold, LetterSpacing = m.Compact ? 0.1 : 0.4, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Canvas.SetLeft(pill, item.Box.X);
        Canvas.SetTop(pill, item.Box.Y + m.Thru - 10);
        Avalonia.Automation.AutomationProperties.SetName(pill, label);
        ToolTip.SetTip(pill, MacText.T("Arrastra sobre un bloque para mover este punto del loop"));
        pill.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(pill).Properties.IsLeftButtonPressed) return;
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

    internal void ZoomIn() => SetZoom(ZoomPercent + ZoomStep);
    internal void ZoomOut() => SetZoom(ZoomPercent - ZoomStep);
    /// <summary>"Ajustar": 100 % is, by definition, the chain fitted to the width of the stage.</summary>
    internal void ZoomToFit() => SetZoom(100, say: true);
    internal bool FitPressed => ZoomPercent == 100;

    void SetZoom(int percent, bool say = false)
    {
        int zoom = Math.Clamp(percent, MinZoom, MaxZoom);
        if (zoom == ZoomPercent && !say) return;
        ApplyZoom(zoom);
        // The editor rebuilds the flow and steps it back to the zoom it had before showing it: only a zoom the user sees is reported.
        if (TopLevel.GetTopLevel(this) is null) return;
        string detail = zoom == 100 ? MacText.T(", ajustada al ancho") : zoom < FlowMetrics.LowZoom ? MacText.T(", bloques simplificados") : "";
        ShowMessage(MacText.T("Zoom de la ruta") + $": {zoom} %{detail}.");
    }

    void ApplyZoom(int zoom)
    {
        ZoomPercent = zoom;
        zoomLabel.Text = $"{zoom} %";
        zoomOutButton.IsEnabled = zoom > MinZoom;
        zoomInButton.IsEnabled = zoom < MaxZoom;
        // Artboard .zb.fit[aria-pressed="true"]: pressed while the chain is fitted.
        fitButton.Background = FitPressed ? UiTheme.Surface3 : UiTheme.Surface2;
        fitButton.BorderBrush = FitPressed ? UiTheme.Text2 : UiTheme.Line2;
        Relayout();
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
