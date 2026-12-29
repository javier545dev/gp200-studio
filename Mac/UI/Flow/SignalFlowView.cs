// Our own (redesign T2, design/editor-signal-flow/04-signal-flow-pro.html): the signal flow ENTRADA -> blocks -> SALIDA.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>One cable between two flow elements, in flow-content coordinates.</summary>
internal readonly record struct FlowCable(Point From, Point To, bool Dashed);

internal sealed class SignalFlowView : Grid
{
    const int MinZoom = 60, MaxZoom = 150, ZoomStep = 10;
    const double TileGap = 14;
    /// <summary>Summaries are hidden below this zoom so a whole chain fits.</summary>
    internal const int SummaryZoom = 70;

    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = TileGap, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 14, 12, 8) };
    readonly CableLayer cables;
    readonly Grid content = new();
    readonly LayoutTransformControl zoomHost = new();
    readonly ScrollViewer viewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBlock zoomLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center, Foreground = UiTheme.Text };
    readonly Dictionary<byte, TextBlock> summaries = [];
    readonly List<Control> jacks = [];

    internal SignalFlowView(IEnumerable<(ChainBlock Tile, string Summary)> blocks, string routingText)
    {
        RowDefinitions = new RowDefinitions("Auto,*");
        cables = new CableLayer(this);

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 4) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = MacText.T("RUTA DE LA SEÑAL"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3 });
        heading.Children.Add(new TextBlock { Text = routingText, FontSize = 12, Foreground = UiTheme.Text2 });
        bar.Children.Add(heading);
        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        zoom.Children.Add(ZoomButton("−", MacText.T("Alejar"), ZoomOut));
        zoom.Children.Add(zoomLabel);
        zoom.Children.Add(ZoomButton("+", MacText.T("Acercar"), ZoomIn));
        zoom.Children.Add(ZoomButton(MacText.T("Ajustar"), MacText.T("Ajustar la cadena al ancho"), ZoomToFit));
        Grid.SetColumn(zoom, 2);
        bar.Children.Add(zoom);
        Children.Add(bar);

        row.Children.Add(Jack(MacText.T("Entrada")));
        foreach (var (tile, summary) in blocks)
        {
            var column = new StackPanel { Spacing = 6 };
            column.Children.Add(tile);
            var text = new TextBlock { Text = summary, FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, MaxWidth = ChainBlock.TileWidth, LineHeight = 15 };
            summaries[tile.Module] = text;
            column.Children.Add(text);
            Tiles.Add(tile);
            row.Children.Add(column);
        }
        row.Children.Add(Jack(MacText.T("Salida")));

        content.Children.Add(cables);
        content.Children.Add(row);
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

    bool fittedOnce;
    /// <summary>Set when the owner restores a zoom chosen by the user, so the first layout does not refit.</summary>
    internal void KeepZoom() => fittedOnce = true;
    internal List<ChainBlock> Tiles { get; } = [];
    internal IReadOnlyList<string> JackLabels => jacks.Select(j => ((TextBlock)((StackPanel)j).Children[1]).Text ?? "").ToList();
    internal int ZoomPercent { get; private set; }
    internal double ContentWidth => row.DesiredSize.Width + row.Margin.Left + row.Margin.Right;
    internal double ViewportWidth => viewport.Bounds.Width;
    internal string SummaryFor(byte module) => summaries.GetValueOrDefault(module)?.Text ?? "";

    /// <summary>Cables in content coordinates: ENTRADA -> first tile ... last tile -> SALIDA. Cable i enters element i+1.</summary>
    internal IReadOnlyList<FlowCable> Cables
    {
        get
        {
            var points = new List<(Control Element, bool On)> { (jacks[0], true) };
            points.AddRange(Tiles.Select(t => ((Control)t, t.BypassChecked)));
            points.Add((jacks[1], true));
            var result = new List<FlowCable>();
            for (int i = 0; i + 1 < points.Count; i++)
            {
                var a = points[i].Element;
                var b = points[i + 1].Element;
                var from = a.TranslatePoint(new Point(a.Bounds.Width, PortY(a)), content) ?? default;
                var to = b.TranslatePoint(new Point(0, PortY(b)), content) ?? default;
                result.Add(new FlowCable(from, to, !points[i + 1].On));
            }
            return result;
        }
    }

    const double JackSize = 26;
    static double PortY(Control c) => ChainBlock.TileHeight / 2;

    internal void ZoomIn() => SetZoom(ZoomPercent + ZoomStep);
    internal void ZoomOut() => SetZoom(ZoomPercent - ZoomStep);

    internal void ZoomToFit()
    {
        double available = viewport.Bounds.Width;
        if (available <= 0 || ContentWidth <= 0) return;
        int fit = (int)Math.Floor(available / ContentWidth * 100);
        SetZoom(Math.Clamp(fit, MinZoom, MaxZoom));
    }

    void SetZoom(int percent)
    {
        ZoomPercent = Math.Clamp(percent, MinZoom, MaxZoom);
        zoomHost.LayoutTransform = new ScaleTransform(ZoomPercent / 100.0, ZoomPercent / 100.0);
        zoomLabel.Text = $"{ZoomPercent} %";
        // Low zoom simplifies the tiles: the parameter summaries are hidden so a whole chain fits.
        foreach (var summary in summaries.Values) summary.IsVisible = ZoomPercent >= SummaryZoom;
    }

    /// <summary>Marks the blocks the selected scene changes (amber); an empty set clears the marks.</summary>
    internal void MarkSceneChanges(IReadOnlySet<byte> modules)
    {
        foreach (var tile in Tiles) tile.SceneChanged = modules.Contains(tile.Module);
    }

    Control Jack(string label)
    {
        var jack = new StackPanel { Spacing = 4, Width = 46, HorizontalAlignment = HorizontalAlignment.Center };
        // The socket is centred on the tiles' port line so the first and last cables are straight.
        jack.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = JackSize, Height = JackSize, Stroke = UiTheme.Line2, StrokeThickness = 2, Fill = UiTheme.Bg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, ChainBlock.TileHeight / 2 - JackSize / 2, 0, 0) });
        jack.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center });
        jacks.Add(jack);
        return jack;
    }

    static Button ZoomButton(string text, string name, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(9, 3), Background = UiTheme.Surface2, Foreground = UiTheme.Text, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Draws the cables behind the tiles.</summary>
    sealed class CableLayer(SignalFlowView owner) : Control
    {
        static readonly Pen Solid = new(UiTheme.Cable, 2.5, lineCap: PenLineCap.Round);
        static readonly Pen Dashed = new(UiTheme.Text3, 2, new DashStyle([3, 3], 0), PenLineCap.Round);

        public override void Render(DrawingContext context)
        {
            foreach (var cable in owner.Cables)
                context.DrawLine(cable.Dashed ? Dashed : Solid, cable.From, cable.To);
        }
    }
}
