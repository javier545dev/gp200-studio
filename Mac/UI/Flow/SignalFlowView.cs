// Our own (redesign T2/T3, design/editor-signal-flow/04-signal-flow-pro.html): the signal flow ENTRADA -> blocks -> SALIDA,
// including Dual Chain lanes (IN / A / B / OUT, merged in the mix box) and the FX loop SEND / RETURN.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
            return new FlowRouting(doc.Chain.ToArray(), [], [], [], false, 50, 0, false, loop);
        var groups = ChainRouting.Groups(doc);
        var (align, inverted) = ChainRouting.Alignment(doc);
        return new FlowRouting(groups[0], groups[1], groups[2], groups[3], true, ChainRouting.Blend(doc), align, inverted, loop);
    }
}

internal sealed class SignalFlowView : Grid
{
    const int MinZoom = 60, MaxZoom = 150, ZoomStep = 10;
    const double Gap = 14, Step = ChainBlock.TileWidth + Gap, JackWidth = 46, JackSize = 26, ForkSpace = 34, MixWidth = 118, Pad = 12;
    /// <summary>Summaries are hidden below this zoom so a whole chain fits.</summary>
    internal const int SummaryZoom = 70;
    const double RowHeight = ChainBlock.TileHeight + 62;

    readonly Canvas stage = new();
    readonly CableLayer cables;
    readonly Grid content = new();
    readonly LayoutTransformControl zoomHost = new();
    readonly ScrollViewer viewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock zoomLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center, Foreground = UiTheme.Text };
    readonly Dictionary<byte, TextBlock> summaries = [];
    readonly Dictionary<byte, ChainBlock> byModule = [];
    readonly List<Control> jacks = [];
    readonly Dictionary<string, Control> badges = [];
    readonly FlowRouting routing;
    Border? mix;
    bool fittedOnce;

    internal SignalFlowView(IEnumerable<(ChainBlock Tile, string Summary)> blocks, FlowRouting routing)
    {
        this.routing = routing;
        RowDefinitions = new RowDefinitions("Auto,*");
        cables = new CableLayer(this);
        int count = 0;
        foreach (var (tile, summary) in blocks)
        {
            Tiles.Add(tile);
            byModule[tile.Module] = tile;
            summaries[tile.Module] = new TextBlock { Text = summary, FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, MaxWidth = ChainBlock.TileWidth, LineHeight = 15 };
            count++;
        }
        RoutingText = (routing.Dual ? MacText.T("Cadena doble") : MacText.T("Cadena en serie")) + $" · {count} " + MacText.T("bloques");

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 4) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = MacText.T("RUTA DE LA SEÑAL"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3 });
        heading.Children.Add(new TextBlock { Text = RoutingText, FontSize = 12, Foreground = UiTheme.Text2 });
        if (routing.Loop is { } loop)
            heading.Children.Add(new TextBlock { Text = LoopText, FontSize = 12, Foreground = UiTheme.Accent });
        bar.Children.Add(heading);
        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        zoom.Children.Add(ZoomButton("−", MacText.T("Alejar"), ZoomOut));
        zoom.Children.Add(zoomLabel);
        zoom.Children.Add(ZoomButton("+", MacText.T("Acercar"), ZoomIn));
        zoom.Children.Add(ZoomButton(MacText.T("Ajustar"), MacText.T("Ajustar la cadena al ancho"), ZoomToFit));
        Grid.SetColumn(zoom, 2);
        bar.Children.Add(zoom);
        Children.Add(bar);

        Layout();
        content.Children.Add(cables);
        content.Children.Add(stage);
        zoomHost.Child = content;
        viewport.Content = zoomHost;
        Grid.SetRow(viewport, 1);
        Children.Add(viewport);
        SetZoom(100);
        LayoutUpdated += (_, _) => cables.InvalidateVisual();
        viewport.SizeChanged += (_, e) =>
        {
            if (fittedOnce || e.NewSize.Width <= 0) return;
            fittedOnce = true;
            if (ZoomPercent == 100 && ContentWidth > e.NewSize.Width) ZoomToFit();
        };
    }

    internal List<ChainBlock> Tiles { get; } = [];
    internal string RoutingText { get; }
    internal string MixText => mix is null ? "" : string.Join(" ", ((StackPanel)mix.Child!).Children.OfType<TextBlock>().Select(t => t.Text));
    internal string LoopText => routing.Loop is { } loop ? MacText.T("Loop de efectos") + " · " + MacText.T(loop.Parallel ? "paralelo" : "serie") : "";
    internal IReadOnlyList<string> JackLabels => jacks.Select(j => ((TextBlock)((StackPanel)j).Children[1]).Text ?? "").ToList();
    internal int ZoomPercent { get; private set; }
    internal double ContentWidth => stage.Width;
    internal double ViewportWidth => viewport.Bounds.Width;
    internal string SummaryFor(byte module) => summaries.GetValueOrDefault(module)?.Text ?? "";
    internal double TileTop(byte module) => Canvas.GetTop((Control)byModule[module].Parent!);
    internal Point LeftPort(byte module) => Port(byModule[module], left: true);
    internal Point RightPort(byte module) => Port(byModule[module], left: false);
    internal (Point In, Point Out) MixPort => mix is null ? default : (Port(mix, true), Port(mix, false));
    internal Point? LoopBadge(string label) => badges.TryGetValue(label, out var badge) ? Centre(badge) : null;
    internal void KeepZoom() => fittedOnce = true;

    Point Port(Control c, bool left) => c.TranslatePoint(new Point(left ? 0 : c.Bounds.Width, ChainBlock.TileHeight / 2), stage) ?? default;
    Point Centre(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), stage) ?? default;

    /// <summary>Places jacks, tiles (with summaries), the mix box and loop badges on the stage.</summary>
    void Layout()
    {
        double midY = routing.Dual ? RowHeight * 0.55 : 0, laneA = 0, laneB = RowHeight * 1.1;
        double x = Pad;
        jacks.Add(PlaceJack(MacText.T("Entrada"), x, midY));
        x += JackWidth + Gap;
        x = PlaceRow(routing.In, x, midY);
        if (routing.Dual)
        {
            double laneX = x + ForkSpace;
            double endA = PlaceRow(routing.A, laneX, laneA);
            double endB = PlaceRow(routing.B, laneX, laneB);
            x = Math.Max(Math.Max(endA, endB), laneX) + ForkSpace - Gap;
            mix = PlaceMix(x, midY);
            x += MixWidth + Gap;
            x = PlaceRow(routing.Out, x, midY);
        }
        jacks.Add(PlaceJack(MacText.T("Salida"), x, midY));
        x += JackWidth + Pad;
        stage.Width = x;
        stage.Height = (routing.Dual ? laneB : midY) + RowHeight;
        if (routing.Loop is { } loop)
        {
            PlaceBadge("SEND", loop.SendGroup, loop.SendPos, -13);
            PlaceBadge("RETURN", loop.ReturnGroup, loop.ReturnPos, 13);
        }
    }

    double PlaceRow(byte[] modules, double x, double y)
    {
        foreach (var module in modules)
        {
            if (!byModule.TryGetValue(module, out var tile)) continue;
            var column = new StackPanel { Spacing = 6 };
            column.Children.Add(tile);
            column.Children.Add(summaries[module]);
            Canvas.SetLeft(column, x);
            Canvas.SetTop(column, y);
            stage.Children.Add(column);
            x += Step;
        }
        return x;
    }

    Control PlaceJack(string label, double x, double y)
    {
        var jack = new StackPanel { Spacing = 4, Width = JackWidth };
        // The socket is centred on the tiles' port line so the first and last cables are straight.
        jack.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = JackSize, Height = JackSize, Stroke = UiTheme.Line2, StrokeThickness = 2, Fill = UiTheme.Bg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, ChainBlock.TileHeight / 2 - JackSize / 2, 0, 0) });
        jack.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center });
        Canvas.SetLeft(jack, x);
        Canvas.SetTop(jack, y);
        stage.Children.Add(jack);
        return jack;
    }

    Border PlaceMix(double x, double y)
    {
        var lines = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = MacText.T("MEZCLA A/B"), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3 });
        lines.Children.Add(new TextBlock { Text = $"BLEND {routing.Blend:0}", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text });
        lines.Children.Add(new TextBlock { Text = $"ALIGN {routing.Align}", FontSize = 11, Foreground = UiTheme.Text2 });
        lines.Children.Add(new TextBlock { Text = MacText.T(routing.InvertB ? "Fase B invertida" : "Fase B normal"), FontSize = 11, Foreground = UiTheme.Text2 });
        var box = new Border { Width = MixWidth, Height = ChainBlock.TileHeight, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6), Child = lines };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        stage.Children.Add(box);
        return box;
    }

    /// <summary>A SEND/RETURN badge centred on the cable gap <paramref name="pos"/> of a group; SEND sits above the cable and RETURN below, so both stay readable in the same gap.</summary>
    void PlaceBadge(string label, int group, int pos, double rise)
    {
        var modules = group switch { 0 => routing.In, 1 => routing.A, 2 => routing.B, _ => routing.Out };
        double rowY = group switch { 1 => 0, 2 => RowHeight * 1.1, _ => routing.Dual ? RowHeight * 0.55 : 0 };
        double gapX;
        if (modules.Length == 0) gapX = Pad + JackWidth;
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
        Canvas.SetTop(badge, rowY + ChainBlock.TileHeight / 2 - badge.DesiredSize.Height / 2 + rise);
        Avalonia.Automation.AutomationProperties.SetName(badge, label);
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
        var button = new Button { Content = text, Padding = new Thickness(9, 3), Background = UiTheme.Surface2, Foreground = UiTheme.Text, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Draws the cables behind the tiles: straight on one row, an S-curve between rows (fork and merge).</summary>
    sealed class CableLayer(SignalFlowView owner) : Control
    {
        static readonly Pen Solid = new(UiTheme.Cable, 2.5, lineCap: PenLineCap.Round);
        static readonly Pen Dashed = new(UiTheme.Text3, 2, new DashStyle([3, 3], 0), PenLineCap.Round);

        public override void Render(DrawingContext context)
        {
            foreach (var cable in owner.Cables)
            {
                var pen = cable.Dashed ? Dashed : Solid;
                if (Math.Abs(cable.From.Y - cable.To.Y) < 0.5)
                {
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
                context.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
