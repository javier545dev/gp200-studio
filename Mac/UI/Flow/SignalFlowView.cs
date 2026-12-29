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
internal readonly record struct FlowCable(Point From, Point To, bool Dashed);

/// <summary>FX loop endpoints: group 0..3 (IN, A, B, OUT) and position inside the group (gap index, 0 = before its first block).</summary>
internal sealed record FxLoop(bool Parallel, int SendGroup, int SendPos, int ReturnGroup, int ReturnPos);

/// <summary>How the preset routes the signal; a serial chain has everything in <see cref="In"/>.</summary>
internal sealed record FlowRouting(byte[] In, byte[] A, byte[] B, byte[] Out, bool Dual, float Blend, int Align, bool InvertB, FxLoop? Loop)
{
    /// <summary>The 4 routing groups (IN, A, B, OUT by the chain cuts) that FX loop positions refer to; for a serial chain the cuts can still be set.</summary>
    internal byte[][]? LoopGroups { get; init; }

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

internal sealed class SignalFlowView : Grid
{
    const int MinZoom = 60, MaxZoom = 150, ZoomStep = 10;
    // Artboard 04 measures (--gap, --jack-w, --split, --mix-w), at 100 % zoom.
    const double Gap = 10, Step = ChainBlock.TileWidth + Gap, JackWidth = 40, JackSize = 20, ForkSpace = 36, MixWidth = 122, Pad = 8, StageTop = 24, LaneLabel = 20;
    /// <summary>Summaries are hidden below this zoom so a whole chain fits.</summary>
    internal const int SummaryZoom = 70;
    const double SummaryHeight = 48, RowHeight = ChainBlock.TileHeight + SummaryHeight;

    readonly Canvas stage = new();
    readonly CableLayer cables;
    readonly Grid content = new();
    readonly LayoutTransformControl zoomHost = new();
    readonly ScrollViewer viewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock zoomLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 42, TextAlignment = TextAlignment.Center, FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text };
    readonly Dictionary<byte, TextBlock> summaries = [];
    readonly Dictionary<byte, string> summaryText = [];
    readonly List<string> jackLabels = [];
    readonly List<string> legend = [];
    readonly Border dualSwitch = new() { Name = "DualSwitch" };
    double midY, laneA, laneB;
    readonly Dictionary<byte, ChainBlock> byModule = [];
    readonly List<Control> jacks = [];
    readonly Dictionary<string, Control> badges = [];
    readonly FlowRouting routing;
    readonly TextBlock usbText = new() { FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly Border usbDot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock meterDb = new() { Text = "—", FontSize = 9.5, LineHeight = 11, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center };
    internal LevelMeter Meter { get; } = new();
    Border? mix;
    bool fittedOnce;

    readonly IFlowActions? actions;

    internal SignalFlowView(IEnumerable<(ChainBlock Tile, string Summary)> blocks, FlowRouting routing, IFlowActions? actions = null)
    {
        this.routing = routing;
        this.actions = actions;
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
            summaryText[tile.Module] = summary;
            summaries[tile.Module] = SummaryBlock(summary);
            count++;
        }
        RoutingText = (routing.Dual ? MacText.T("Cadena doble") : MacText.T("Cadena en serie")) + $" · {count} " + MacText.T("bloques");

        Children.Add(Header());
        Layout();
        content.Children.Add(cables);
        content.Children.Add(stage);
        zoomHost.Child = content;
        viewport.Content = zoomHost;
        Grid.SetRow(viewport, 1);
        Children.Add(viewport);
        var footer = Legend();
        Grid.SetRow(footer, 2);
        Children.Add(footer);
        SetUsbAudio(false);
        Meter.Updated += () => meterDb.Text = !Meter.HasSignal ? "—" : Meter.PeakDb <= UsbAudioMeter.FloorDb ? "−∞ dB" : $"{Meter.PeakDb:0} dB".Replace('-', '−');
        SetZoom(100);
        LayoutUpdated += (_, _) => cables.InvalidateVisual();
        viewport.SizeChanged += (_, e) =>
        {
            if (fittedOnce || e.NewSize.Width <= 0) return;
            fittedOnce = true;
            if (ZoomPercent == 100 && ContentWidth > e.NewSize.Width) ZoomToFit();
        };
    }

    /// <summary>Shows whether the GP-200 USB audio is being measured.</summary>
    internal void SetUsbAudio(bool present)
    {
        usbText.Text = MacText.T(present ? "Niveles E/S: audio USB" : "Niveles E/S: sin audio USB");
        usbDot.Background = present ? UiTheme.Live : Brushes.Transparent;
        usbDot.BorderBrush = present ? UiTheme.Live : UiTheme.Text3;
        if (!present) meterDb.Text = "—";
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
        if (routing.Loop is not null)
            heading.Children.Add(new TextBlock { Text = LoopText, FontSize = 11.5, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(heading);

        var usb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        usb.Children.Add(usbDot);
        usb.Children.Add(usbText);
        ToolTip.SetTip(usb, MacText.T("Los niveles llegan por el audio USB de la GP-200, no por MIDI."));
        Grid.SetColumn(usb, 2);
        bar.Children.Add(usb);
        bar.Children.Add(Separator(3));

        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        zoom.Children.Add(ZoomButton("−", MacText.T("Alejar"), ZoomOut));
        zoom.Children.Add(zoomLabel);
        zoom.Children.Add(ZoomButton("+", MacText.T("Acercar"), ZoomIn));
        zoom.Children.Add(ZoomButton(MacText.T("Ajustar"), MacText.T("Ajustar la cadena al ancho"), ZoomToFit));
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

    static Border Separator(int column)
    {
        var line = new Border { Width = 1, Height = 18, Background = UiTheme.Line, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center };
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
        var items = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < legend.Count; i++)
        {
            Control icon = i switch
            {
                0 => FlowArrow(),
                1 => new Avalonia.Controls.Shapes.Rectangle { Width = 16, Height = 11, RadiusX = 3, RadiusY = 3, Stroke = UiTheme.Text3, StrokeThickness = 1, StrokeDashArray = [2, 2] },
                2 => new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = UiTheme.Accent },
                3 when routing.Dual => new Border { BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0), Child = new TextBlock { Text = "A B", FontSize = 9.5, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text } },
                _ => Grip(),
            };
            icon.VerticalAlignment = VerticalAlignment.Center;
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 14, 3) };
            item.Children.Add(icon);
            item.Children.Add(new TextBlock { Text = legend[i], FontSize = 11.5, LineHeight = 16, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
            items.Children.Add(item);
        }
        return new Border { Child = items, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(4, 4, 4, 0), Padding = new Thickness(0, 5, 0, 0), MinHeight = 22 };
    }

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

    /// <summary>"Name value" lines under a tile: the name dim, the value bright (artboard .delta).</summary>
    static TextBlock SummaryBlock(string summary)
    {
        var block = new TextBlock { FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text3, Width = ChainBlock.TileWidth, Height = SummaryHeight, Padding = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ClipToBounds = true };
        var lines = summary.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) block.Inlines!.Add(new Avalonia.Controls.Documents.LineBreak());
            int cut = lines[i].LastIndexOf(' ');
            if (cut <= 0) { block.Inlines!.Add(new Avalonia.Controls.Documents.Run(lines[i])); continue; }
            block.Inlines!.Add(new Avalonia.Controls.Documents.Run(lines[i][..(cut + 1)]));
            block.Inlines.Add(new Avalonia.Controls.Documents.Run(lines[i][(cut + 1)..]) { Foreground = UiTheme.Text2, FontWeight = FontWeight.SemiBold });
        }
        return block;
    }


    internal List<ChainBlock> Tiles { get; } = [];
    internal string RoutingText { get; }
    internal string MixText => mix is null ? "" : string.Join(" ", ((StackPanel)mix.Child!).Children.OfType<TextBlock>().Select(t => t.Text));
    internal string LoopText => routing.Loop is { } loop ? MacText.T("Loop de efectos") + " · " + MacText.T(loop.Parallel ? "paralelo" : "serie") : "";
    internal IReadOnlyList<string> JackLabels => jackLabels;
    internal int ZoomPercent { get; private set; }
    internal double ContentWidth => stage.Width;
    internal double ViewportWidth => viewport.Bounds.Width;
    internal string SummaryFor(byte module) => summaryText.GetValueOrDefault(module) ?? "";
    internal double TileTop(byte module) => Canvas.GetTop((Control)byModule[module].Parent!);
    internal Point LeftPort(byte module) => Port(byModule[module], left: true);
    internal Point RightPort(byte module) => Port(byModule[module], left: false);
    internal (Point In, Point Out) MixPort => mix is null ? default : (Port(mix, true), Port(mix, false));
    internal Point? LoopBadge(string label) => badges.TryGetValue(label, out var badge) ? Centre(badge) : null;
    internal void KeepZoom() => fittedOnce = true;

    // Every element meets its cables on the port line (artboard --thru-y), not at mid height.
    Point Port(Control c, bool left) => c.TranslatePoint(new Point(left ? 0 : c.Bounds.Width, ChainBlock.ThruY), stage) ?? default;
    Point Centre(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), stage) ?? default;

    /// <summary>Places jacks, tiles (with summaries), the mix box and loop badges on the stage.</summary>
    void Layout()
    {
        // Dual Chain: lane A on top and lane B below, each in its lane box with a label; the common row between them.
        laneA = StageTop + (routing.Dual ? LaneLabel : 0);
        laneB = laneA + RowHeight + LaneLabel + 12;
        midY = routing.Dual ? (laneA + laneB) / 2 : StageTop;
        double x = Pad;
        jacks.Add(PlaceJack(MacText.T("Entrada"), x, midY, output: false));
        x += JackWidth + Gap;
        x = PlaceRow(routing.In, x, midY);
        if (routing.Dual)
        {
            PlaceGroupEnd(0, x, midY);
            double laneX = x + ForkSpace;
            int laneCount = Math.Max(Math.Max(routing.A.Length, routing.B.Length), 1);
            PlaceLaneBox(MacText.T("Rama A"), laneX, laneA, laneCount);
            PlaceLaneBox(MacText.T("Rama B"), laneX, laneB, laneCount);
            double endA = routing.A.Length == 0 ? PlaceEmptyLane(1, laneX, laneA) : PlaceRow(routing.A, laneX, laneA);
            double endB = routing.B.Length == 0 ? PlaceEmptyLane(2, laneX, laneB) : PlaceRow(routing.B, laneX, laneB);
            PlaceGroupEnd(1, endA, laneA);
            PlaceGroupEnd(2, endB, laneB);
            x = Math.Max(Math.Max(endA, endB), laneX) + ForkSpace - Gap;
            mix = PlaceMix(x, midY);
            x += MixWidth + Gap;
            x = PlaceRow(routing.Out, x, midY);
            PlaceGroupEnd(3, x, midY);
        }
        jacks.Add(PlaceJack(MacText.T("Salida"), x, midY, output: true));
        x += JackWidth + Pad;
        stage.Width = x;
        stage.Height = (routing.Dual ? laneB : midY) + RowHeight + 10;
        if (routing.Loop is { } loop)
        {
            PlaceBadge("SEND", loop.SendGroup, loop.SendPos, -13);
            PlaceBadge("RETURN", loop.ReturnGroup, loop.ReturnPos, 13);
        }
    }

    /// <summary>The artboard's lane box (.lane): faint fill, dashed outline, "Rama A/B" label above the tiles.</summary>
    void PlaceLaneBox(string label, double x, double y, int count)
    {
        const double inset = 8;
        double width = count * Step - Gap + 2 * inset, height = LaneLabel + RowHeight;
        var box = new Grid { Width = width, Height = height, IsHitTestVisible = false };
        box.Children.Add(new Avalonia.Controls.Shapes.Rectangle { RadiusX = 10, RadiusY = 10, Fill = new SolidColorBrush(Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)), Stroke = UiTheme.Line2, StrokeThickness = 1, StrokeDashArray = [3, 3] });
        box.Children.Add(new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.6, Foreground = UiTheme.Text2, Margin = new Thickness(inset, 4, inset, 0), VerticalAlignment = VerticalAlignment.Top });
        Canvas.SetLeft(box, x - inset);
        Canvas.SetTop(box, y - LaneLabel);
        stage.Children.Insert(0, box);
    }

    double PlaceRow(byte[] modules, double x, double y)
    {
        foreach (var module in modules)
        {
            if (!byModule.TryGetValue(module, out var tile)) continue;
            var column = new StackPanel();
            column.Children.Add(tile);
            column.Children.Add(summaries[module]);
            Canvas.SetLeft(column, x);
            Canvas.SetTop(column, y);
            stage.Children.Add(column);
            x += Step;
        }
        return x;
    }

    double PlaceEmptyLane(int group, double x, double y)
    {
        var zone = new Border
        {
            Width = ChainBlock.TileWidth, Height = ChainBlock.TileHeight, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Background = Brushes.Transparent,
            Child = new TextBlock { Text = MacText.T(group == 1 ? "Rama A vacía" : "Rama B vacía"), FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6) },
        };
        Avalonia.Input.DragDrop.SetAllowDrop(zone, true);
        zone.AddHandler(Avalonia.Input.DragDrop.DragOverEvent, (_, e) => { e.DragEffects = Avalonia.Input.DragDropEffects.Move; e.Handled = true; });
        zone.AddHandler(Avalonia.Input.DragDrop.DropEvent, (_, e) => { if (DropOnEmptyLane(group, e.DataTransfer.TryGetText())) e.Handled = true; });
        Canvas.SetLeft(zone, x);
        Canvas.SetTop(zone, y);
        stage.Children.Add(zone);
        emptyLanes.Add(group);
        return x + Step;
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
            actions?.Announce(MacText.T(sameGroup ? "RETURN no puede ir antes que SEND en el mismo grupo." : "Esa combinación de SEND y RETURN no es válida en el pedal."));
            return false;
        }
        actions?.MoveEndpoint(send, group, position);
        return true;
    }

    /// <summary>Alt+←/→ moves a block one step; Alt+↑/↓ moves it to lane A/B (Dual Chain only).</summary>
    internal bool HandleKey(ChainBlock tile, Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers)
    {
        if (modifiers != Avalonia.Input.KeyModifiers.Alt) return false;
        if (key is Avalonia.Input.Key.Up or Avalonia.Input.Key.Down)
        {
            if (!routing.Dual)
            {
                actions?.Announce(MacText.T("Activa la cadena doble para mover bloques entre ramas."));
                return true;
            }
            int lane = key == Avalonia.Input.Key.Up ? 1 : 2;
            actions?.MoveToGroup(tile.Module, lane, Group(lane).Count(m => m != tile.Module));
            actions?.Announce($"{PresetDocument.Modules[tile.Module]} → " + MacText.T(lane == 1 ? "rama A" : "rama B"));
            return true;
        }
        if (key is not (Avalonia.Input.Key.Left or Avalonia.Input.Key.Right)) return false;
        int delta = key == Avalonia.Input.Key.Right ? 1 : -1;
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

    /// <summary>A drop target over the gap that follows the last block of a group, ending at <paramref name="end"/>.</summary>
    void PlaceGroupEnd(int group, double end, double y)
    {
        if (!routing.Dual || Group(group).Length == 0) return;
        double width = Math.Max(Gap, 12);
        var zone = new Border { Name = "GroupEnd", Width = width, Height = ChainBlock.TileHeight, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6) };
        Avalonia.Input.DragDrop.SetAllowDrop(zone, true);
        zone.AddHandler(Avalonia.Input.DragDrop.DragEnterEvent, (_, _) => zone.Background = UiTheme.AccentBg);
        zone.AddHandler(Avalonia.Input.DragDrop.DragLeaveEvent, (_, _) => zone.Background = Brushes.Transparent);
        zone.AddHandler(Avalonia.Input.DragDrop.DragOverEvent, (_, e) => { e.DragEffects = Avalonia.Input.DragDropEffects.Move; e.Handled = true; });
        zone.AddHandler(Avalonia.Input.DragDrop.DropEvent, (_, e) =>
        {
            zone.Background = Brushes.Transparent;
            if (DropAtGroupEnd(group, e.DataTransfer.TryGetText())) e.Handled = true;
        });
        Canvas.SetLeft(zone, end - Step + ChainBlock.TileWidth + (Step - ChainBlock.TileWidth - width) / 2);
        Canvas.SetTop(zone, y);
        stage.Children.Add(zone);
    }

    /// <summary>A jack (.jack): the plug on the port line, its name under it; SALIDA carries the L/R meter above the plug.</summary>
    Control PlaceJack(string label, double x, double y, bool output)
    {
        jackLabels.Add(label);
        var jack = new Canvas { Width = JackWidth, Height = ChainBlock.TileHeight };
        var plug = new Border
        {
            Width = JackSize, Height = JackSize, CornerRadius = new CornerRadius(JackSize / 2), BorderBrush = UiTheme.Cable, BorderThickness = new Thickness(2),
            Background = new RadialGradientBrush { GradientStops = { new GradientStop(Color.Parse("#05080B"), 0), new GradientStop(Color.Parse("#05080B"), 0.4), new GradientStop(Color.Parse("#5B6878"), 0.5), new GradientStop(Color.Parse("#5B6878"), 1) } },
        };
        Canvas.SetLeft(plug, JackWidth / 2 - JackSize / 2);
        Canvas.SetTop(plug, ChainBlock.ThruY - JackSize / 2);
        jack.Children.Add(plug);
        var name = new TextBlock { Text = label, FontSize = 10, LineHeight = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2 };
        name.Measure(Size.Infinity);
        Canvas.SetLeft(name, output ? JackWidth - name.DesiredSize.Width : 0);
        Canvas.SetTop(name, ChainBlock.ThruY + 14);
        jack.Children.Add(name);
        if (output)
        {
            // The GP-200 gives one stereo pair over USB (its USB Rec Mode decides dry or wet): one L/R meter, at SALIDA.
            var meter = new StackPanel { Spacing = 2, Height = ChainBlock.ThruY - 15 };
            Meter.Height = ChainBlock.ThruY - 15 - 11 - 9 - 4;
            Meter.HorizontalAlignment = HorizontalAlignment.Center;
            meter.Children.Add(meterDb);
            meter.Children.Add(Meter);
            meter.Children.Add(new TextBlock { Text = "LR", FontSize = 8.5, LineHeight = 9, FontWeight = FontWeight.Bold, LetterSpacing = 2.5, Margin = new Thickness(2.5, 0, 0, 0), Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center });
            meter.Width = JackWidth;
            Canvas.SetLeft(meter, 0);
            Canvas.SetTop(meter, 0);
            jack.Children.Add(meter);
        }
        Canvas.SetLeft(jack, x);
        Canvas.SetTop(jack, y);
        stage.Children.Add(jack);
        return jack;
    }

    Border PlaceMix(double x, double y)
    {
        var lines = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = MacText.T("MEZCLA A/B"), FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, Foreground = UiTheme.Text2 });
        lines.Children.Add(new TextBlock { Text = $"BLEND {routing.Blend:0}", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text });
        lines.Children.Add(new TextBlock { Text = $"ALIGN {routing.Align}", FontSize = 11, Foreground = UiTheme.Text2 });
        lines.Children.Add(new TextBlock { Text = MacText.T(routing.InvertB ? "Fase B invertida" : "Fase B normal"), FontSize = 11, Foreground = UiTheme.Text2 });
        var box = new Border { Width = MixWidth, Height = ChainBlock.TileHeight, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8), Child = lines };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        stage.Children.Add(box);
        return box;
    }

    /// <summary>A SEND/RETURN badge centred on the cable gap <paramref name="pos"/> of a group; SEND sits above the cable and RETURN below, so both stay readable in the same gap.</summary>
    void PlaceBadge(string label, int group, int pos, double rise)
    {
        var modules = LoopGroup(group);
        double rowY = !routing.Dual ? midY : group switch { 1 => laneA, 2 => laneB, _ => midY };
        double gapX;
        if (modules.Length == 0)
        {
            // Empty group: next to the neighbouring group's edge (or the input jack).
            var before = Enumerable.Range(0, group).Reverse().Select(LoopGroup).FirstOrDefault(g => g.Length > 0);
            gapX = before is null ? Pad + JackWidth + Gap / 2 : Canvas.GetLeft((Control)byModule[before[^1]].Parent!) + ChainBlock.TileWidth + Gap / 2;
        }
        else if (pos <= 0) gapX = Canvas.GetLeft((Control)byModule[modules[0]].Parent!) - Gap / 2;
        else if (pos >= modules.Length) gapX = Canvas.GetLeft((Control)byModule[modules[^1]].Parent!) + ChainBlock.TileWidth + Gap / 2;
        else gapX = Canvas.GetLeft((Control)byModule[modules[pos]].Parent!) - Gap / 2;
        var badge = new Border
        {
            Background = UiTheme.Bg, BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 1),
            Child = new TextBlock { Text = label, FontSize = 9, FontWeight = FontWeight.Bold, Foreground = UiTheme.Accent },
        };
        badge.Measure(Size.Infinity);
        Canvas.SetLeft(badge, gapX - badge.DesiredSize.Width / 2);
        Canvas.SetTop(badge, rowY + ChainBlock.ThruY - badge.DesiredSize.Height / 2 + rise);
        Avalonia.Automation.AutomationProperties.SetName(badge, label);
        ToolTip.SetTip(badge, MacText.T("Arrastra sobre un bloque para mover este punto del loop"));
        badge.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(badge).Properties.IsLeftButtonPressed) return;
            var transfer = new Avalonia.Input.DataTransfer();
            transfer.Add(Avalonia.Input.DataTransferItem.CreateText($"loop:{label}"));
            await Avalonia.Input.DragDrop.DoDragDropAsync(e, transfer, Avalonia.Input.DragDropEffects.Move);
        };
        stage.Children.Add(badge);
        badges[label] = badge;
    }

    /// <summary>Cables in stage coordinates. A cable is dashed when it enters a bypassed block.</summary>
    internal IReadOnlyList<FlowCable> Cables
    {
        get
        {
            var result = new List<FlowCable>();
            var input = Port(jacks[0], left: false);
            var output = Port(jacks[1], left: true);
            Point Link(Point from, byte[] modules)
            {
                foreach (var module in modules)
                {
                    var tile = byModule[module];
                    result.Add(new FlowCable(from, Port(tile, true), !tile.BypassChecked));
                    from = Port(tile, false);
                }
                return from;
            }
            var afterIn = Link(input, routing.In);
            if (routing.Dual && mix is not null)
            {
                var (mixIn, mixOut) = MixPort;
                result.Add(LaneEnd(Link(afterIn, routing.A), mixIn));
                result.Add(LaneEnd(Link(afterIn, routing.B), mixIn));
                var afterOut = Link(mixOut, routing.Out);
                result.Add(new FlowCable(afterOut, output, false));
            }
            else
            {
                result.Add(new FlowCable(afterIn, output, false));
            }
            return result;
        }
    }

    static FlowCable LaneEnd(Point from, Point mixIn) => new(from, mixIn, false);

    /// <summary>Cmd + / Cmd − / Cmd 0 (Ctrl on other systems).</summary>
    internal bool HandleZoomKey(Key key, KeyModifiers modifiers)
    {
        if (modifiers is not (KeyModifiers.Meta or KeyModifiers.Control) && modifiers != (KeyModifiers.Meta | KeyModifiers.Shift)) return false;
        switch (key)
        {
            case Key.OemPlus or Key.Add: ZoomIn(); return true;
            case Key.OemMinus or Key.Subtract: ZoomOut(); return true;
            case Key.D0 or Key.NumPad0: SetZoom(100); return true;
            default: return false;
        }
    }

    internal void ZoomIn() => SetZoom(ZoomPercent + ZoomStep);
    internal void ZoomOut() => SetZoom(ZoomPercent - ZoomStep);

    internal void ZoomToFit()
    {
        double available = viewport.Bounds.Width;
        if (available <= 0 || ContentWidth <= 0) return;
        SetZoom(Math.Clamp((int)Math.Floor(available / ContentWidth * 100), MinZoom, MaxZoom));
    }

    void SetZoom(int percent)
    {
        ZoomPercent = Math.Clamp(percent, MinZoom, MaxZoom);
        zoomHost.LayoutTransform = new ScaleTransform(ZoomPercent / 100.0, ZoomPercent / 100.0);
        zoomLabel.Text = $"{ZoomPercent} %";
        foreach (var summary in summaries.Values) summary.IsVisible = ZoomPercent >= SummaryZoom;
    }

    /// <summary>Marks the blocks the selected scene changes (amber); an empty set clears the marks.</summary>
    internal void MarkSceneChanges(IReadOnlySet<byte> modules)
    {
        foreach (var tile in Tiles) tile.SceneChanged = modules.Contains(tile.Module);
    }

    static Button ZoomButton(string text, string name, Action action)
    {
        bool fit = text.Length > 1;
        var button = new Button
        {
            Content = text, MinWidth = 28, Height = 28, Padding = new Thickness(fit ? 9 : 0, 0), FontSize = fit ? 11.5 : 16, FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = UiTheme.Surface2, Foreground = UiTheme.Text, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
        };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Draws the cables behind the tiles: straight on one row, an S-curve between rows (fork and merge).</summary>
    sealed class CableLayer(SignalFlowView owner) : Control
    {
        // Artboard #wires: a dark 6 px shadow under a 2 px cable; a bypassed block gets a thin dotted line.
        static readonly Pen Shadow = new(new SolidColorBrush(Color.FromArgb(0xB3, 0x05, 0x08, 0x0B)), 6, lineCap: PenLineCap.Round);
        static readonly Pen Solid = new(UiTheme.Cable, 2, lineCap: PenLineCap.Round);
        static readonly Pen Dashed = new(UiTheme.Text3, 1.5, new DashStyle([1.3, 2.7], 0));

        public override void Render(DrawingContext context)
        {
            foreach (var cable in owner.Cables)
            {
                var pen = cable.Dashed ? Dashed : Solid;
                if (Math.Abs(cable.From.Y - cable.To.Y) < 0.5)
                {
                    if (!cable.Dashed) context.DrawLine(Shadow, cable.From, cable.To);
                    context.DrawLine(pen, cable.From, cable.To);
                    continue;
                }
                double k = Math.Max(16, (cable.To.X - cable.From.X) / 2);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(cable.From, false);
                    g.CubicBezierTo(new Point(cable.From.X + k, cable.From.Y), new Point(cable.To.X - k, cable.To.Y), cable.To);
                    g.EndFigure(false);
                }
                if (!cable.Dashed) context.DrawGeometry(null, Shadow, geometry);
                context.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
