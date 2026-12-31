// Our own (odd/tasks/eq-view.md S2-S3, L2): the EQ response graph with one draggable point per band.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>One band of the EQ view: its parameters (gain always, frequency and Q on the parametric model) and current values.</summary>
internal sealed class EqBand
{
    internal required string Label { get; init; }
    internal required ParameterInfo GainParameter { get; init; }
    internal ParameterInfo? FrequencyParameter { get; init; }
    internal ParameterInfo? QParameter { get; init; }
    internal double Hz { get; set; }
    internal double Gain { get; set; }
    internal double Q { get; set; }
    internal double GainStep { get; init; } = 1;
    internal double QStep { get; init; } = .1;
    internal EqPoint Point => new(Hz, Gain, Q);
    internal IEnumerable<ParameterInfo> Parameters =>
        new[] { FrequencyParameter, QParameter, GainParameter }.OfType<ParameterInfo>().OrderBy(p => p.Slot);
}

/// <summary>
/// Log-frequency / gain graph: grid, 0 line, the summed bell curve filled in the block colour and a point per band.
/// Graphic bands are focusable <see cref="EqBandPoint"/> children with a "125Hz · +3" label each, laid out
/// without overlaps; parametric nodes are drawn here, move sideways (frequency) and take the wheel (Q).
/// It only asks for values; <see cref="EqView"/> clamps, steps and applies them.
/// </summary>
internal sealed class EqGraphView : Control
{
    const double LabelGap = 8;
    readonly List<EqBandPoint> handles = [];
    const double HitRadius = 14, Left = 34, Right = 10;
    /// <summary>Space above and below the plot (axis labels), so side controls can line up with it.</summary>
    internal const double Top = 10, Bottom = 20;
    static readonly double[] GridHz = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];
    static readonly double[] LabelHz = [50, 100, 200, 500, 1000, 2000, 5000, 10000];
    readonly IReadOnlyList<EqBand> bands;
    int? dragging;

    internal EqGraphView(IReadOnlyList<EqBand> bands, bool parametric, double range, string unit, IBrush brush, IReadOnlySet<int>? sceneChangedBands = null)
    {
        this.bands = bands;
        Parametric = parametric;
        Range = range > 0 ? range : 12;
        Unit = unit;
        CurveBrush = brush;
        // Parametric: the graph takes the focus and steps its selected node; graphic: each band point is a tab stop.
        Focusable = parametric;
        if (!parametric)
        {
            for (int i = 0; i < bands.Count; i++)
                handles.Add(new EqBandPoint(this, i, sceneChangedBands?.Contains(i) == true));
            // Points first (Tab order left to right), then their labels; all drawn over the curve.
            foreach (Control child in handles.Concat<Control>(handles.Select(h => h.LabelBlock)))
            {
                VisualChildren.Add(child);
                LogicalChildren.Add(child);
            }
        }
        MinHeight = 60;
        ClipToBounds = true;
        DoubleTapped += (_, e) =>
        {
            if (Hit(e.GetPosition(this)) is int band) { ResetRequested?.Invoke(band); e.Handled = true; }
        };
    }

    internal bool Parametric { get; }
    internal double Range { get; }
    internal string Unit { get; }
    internal IBrush CurveBrush { get; }
    internal int Selected { get; private set; }
    /// <summary>Global EQ cuts drawn as slopes on the curve and as dashed markers (null = off or not shown); the inspector has none.</summary>
    internal double? LowCut { get => lowCut; set { lowCut = value; InvalidateVisual(); } }
    internal double? HighCut { get => highCut; set { highCut = value; InvalidateVisual(); } }
    double? lowCut, highCut;
    /// <summary>The graphic band points, left to right (empty on the parametric model).</summary>
    internal IReadOnlyList<EqBandPoint> Handles => handles;
    internal int? Dragging => dragging;
    internal EqBand Band(int band) => bands[band];
    internal void RequestReset(int band) => ResetRequested?.Invoke(band);

    /// <summary>After a value changed: new labels, new point positions (every band moves the summed curve).</summary>
    internal void Refresh()
    {
        foreach (var handle in handles) handle.Refresh();
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    internal event Action<int, double>? GainRequested;
    internal event Action<int, double>? HzRequested;
    internal event Action<int, double>? QRequested;
    internal event Action<int>? ResetRequested;
    /// <summary>The pointer was released (or lost) after dragging this band: hosts that write on release commit here.</summary>
    internal event Action<int>? DragEnded;

    /// <summary>The plotting area inside the axis labels, in local coordinates.</summary>
    internal Rect Plot => PlotIn(Bounds.Size);

    static Rect PlotIn(Size size) => new(Left, Top, Math.Max(1, size.Width - Left - Right), Math.Max(1, size.Height - Top - Bottom));

    double ResponseAt(double hz) => EqCurve.ResponseDb(hz, bands.Select(b => b.Point));

    /// <summary>Where band <paramref name="band"/> is drawn: on the curve for a graphic band, at its gain for a parametric node.</summary>
    internal Point PointOf(int band) => PointOf(band, Plot);

    Point PointOf(int band, Rect plot)
    {
        var b = bands[band];
        double gain = Parametric ? b.Gain : ResponseAt(b.Hz);
        return new Point(plot.X + EqCurve.X(b.Hz, plot.Width), plot.Y + Math.Clamp(EqCurve.Y(gain, Range, plot.Height), 0, plot.Height));
    }

    int? Hit(Point point)
    {
        int? best = null;
        double bestDistance = HitRadius;
        for (int i = 0; i < bands.Count; i++)
        {
            var at = PointOf(i);
            double distance = Math.Sqrt(Math.Pow(at.X - point.X, 2) + Math.Pow(at.Y - point.Y, 2));
            if (distance <= bestDistance) { best = i; bestDistance = distance; }
        }
        return best;
    }

    internal void Select(int band)
    {
        Selected = Math.Clamp(band, 0, Math.Max(0, bands.Count - 1));
        InvalidateVisual();
    }

    internal bool BeginDrag(Point point) => Hit(point) is int band && BeginBand(band);

    internal bool BeginBand(int band)
    {
        if (band < 0 || band >= bands.Count) return false;
        Select(band);
        dragging = band;
        return true;
    }

    internal void DragTo(Point point)
    {
        if (dragging is not int band) return;
        var plot = Plot;
        GainRequested?.Invoke(band, EqCurve.Gain(point.Y - plot.Y, Range, plot.Height));
        if (Parametric) HzRequested?.Invoke(band, EqCurve.Hz(point.X - plot.X, plot.Width));
    }

    internal void EndDrag()
    {
        if (dragging is not int band) return;
        dragging = null;
        DragEnded?.Invoke(band);
    }

    /// <summary>Mouse wheel over a node (or the selected one) changes its Q by one step per notch.</summary>
    internal bool Wheel(Point point, double delta)
    {
        if (!Parametric || delta == 0 || bands.Count == 0) return false;
        int band = Hit(point) ?? Selected;
        Select(band);
        QRequested?.Invoke(band, bands[band].Q + Math.Sign(delta) * bands[band].QStep);
        return true;
    }

    /// <summary>
    /// Up/Down: gain of the selected band (Shift: five steps). Left/Right: frequency of a parametric node
    /// (1/24 octave, Shift: 1/3 octave) or the previous/next graphic band. Home: the band's defaults.
    /// </summary>
    internal bool KeyStep(Key key, KeyModifiers modifiers)
    {
        if (bands.Count == 0) return false;
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        var band = bands[Selected];
        switch (key)
        {
            case Key.Up or Key.Down:
                GainRequested?.Invoke(Selected, band.Gain + (key == Key.Up ? 1 : -1) * band.GainStep * (shift ? 5 : 1));
                return true;
            case Key.Left or Key.Right when Parametric:
                HzRequested?.Invoke(Selected, band.Hz * Math.Pow(2, (key == Key.Right ? 1 : -1) * (shift ? 1d / 3 : 1d / 24)));
                return true;
            case Key.Left or Key.Right:
                Select(Selected + (key == Key.Right ? 1 : -1));
                if (Selected < handles.Count && IsKeyboardFocusWithin) handles[Selected].Focus(NavigationMethod.Directional);
                return true;
            case Key.Home:
                ResetRequested?.Invoke(Selected);
                return true;
            default:
                return false;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount > 1) return;
        Focus();
        if (!BeginDrag(e.GetPosition(this))) return;
        if (dragging is int band && band < handles.Count) handles[band].Focus(NavigationMethod.Pointer);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (dragging is not null) DragTo(e.GetPosition(this));
        else Cursor = Hit(e.GetPosition(this)) is null ? Cursor.Default : new Cursor(Parametric ? StandardCursorType.SizeAll : StandardCursorType.SizeNorthSouth);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (dragging is null) return;
        EndDrag();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        EndDrag();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Wheel(e.GetPosition(this), e.Delta.Y)) { e.Handled = true; return; }
        base.OnPointerWheelChanged(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyStep(e.Key, e.KeyModifiers)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var handle in handles) { handle.Measure(Size.Infinity); handle.LabelBlock.Measure(Size.Infinity); }
        return new Size(0, MinHeight);
    }

    /// <summary>
    /// Points on the curve; each label above its point, else below, else one or two label heights further out,
    /// the first place that covers no label already placed and no other point (the least covered one otherwise).
    /// </summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var plot = PlotIn(finalSize);
        var dots = Enumerable.Range(0, handles.Count).Select(i => PointOf(i, plot)).ToList();
        var placed = new List<Rect>();
        for (int i = 0; i < handles.Count; i++)
        {
            var at = dots[i];
            handles[i].Arrange(new Rect(at.X - EqBandPoint.Extent / 2, at.Y - EqBandPoint.Extent / 2, EqBandPoint.Extent, EqBandPoint.Extent));
            var size = handles[i].LabelBlock.DesiredSize;
            double x = Math.Max(0, Math.Min(at.X - size.Width / 2, finalSize.Width - size.Width - 2));
            // Covering another label weighs far more than covering a point.
            var obstacles = placed.Select(r => (Rect: r, Weight: 100.0))
                .Concat(dots.Where((_, j) => j != i).Select(d => (Rect: new Rect(d.X - 6, d.Y - 6, 12, 12), Weight: 1.0))).ToList();
            Rect best = default;
            double bestCover = double.MaxValue;
            for (int tier = 0; tier < 4 && bestCover > 0; tier++)
                foreach (double y in new[] { at.Y - LabelGap - size.Height - tier * (size.Height + 2), at.Y + LabelGap + tier * (size.Height + 2) })
                {
                    var rect = new Rect(x, Math.Clamp(y, 0, Math.Max(0, finalSize.Height - size.Height)), size.Width, size.Height);
                    double cover = obstacles.Sum(o => o.Rect.Intersect(rect) is var r && r.Width > 0 && r.Height > 0 ? r.Width * r.Height * o.Weight : 0);
                    if (cover < bestCover) { best = rect; bestCover = cover; }
                    if (cover == 0) break;
                }
            placed.Add(best);
            handles[i].LabelBlock.Arrange(best);
        }
        return finalSize;
    }

    static FormattedText Text(string text, IBrush brush, double size = 10) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    static string Short(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : hz.ToString("0", CultureInfo.InvariantCulture);

    static Color ColorOf(IBrush brush) => brush is ISolidColorBrush solid ? solid.Color : Colors.White;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var plot = Plot;
        // Panel (artboard .panel: --s1, 1 px --line, 8 px corners).
        context.DrawRectangle(UiTheme.Surface1, new Pen(UiTheme.Line, 1), new Rect(Bounds.Size).Deflate(.5), 8, 8);
        var grid = new Pen(UiTheme.Line, 1);
        foreach (var hz in GridHz)
        {
            double x = plot.X + EqCurve.X(hz, plot.Width);
            context.DrawLine(grid, new Point(x, plot.Y), new Point(x, plot.Bottom));
        }
        foreach (var fraction in new[] { -1, -.5, .5, 1 })
        {
            double y = plot.Y + EqCurve.Y(Range * fraction, Range, plot.Height);
            context.DrawLine(grid, new Point(plot.X, y), new Point(plot.Right, y));
        }
        double zero = plot.Y + EqCurve.Y(0, Range, plot.Height);
        context.DrawLine(new Pen(UiTheme.Line2, 1.2), new Point(plot.X, zero), new Point(plot.Right, zero));

        // Axis labels: gain on the left, frequencies under the plot (band frequencies on a graphic EQ).
        foreach (var fraction in new[] { 1, .5, 0, -.5, -1 })
        {
            double gain = Range * fraction;
            var label = Text(fraction == 0 ? "0" : EqCurve.Signed(Math.Round(gain, 1)), UiTheme.Text3);
            double y = plot.Y + EqCurve.Y(gain, Range, plot.Height) - label.Height / 2;
            context.DrawText(label, new Point(Left - 6 - label.Width, Math.Clamp(y, 0, Bounds.Height - label.Height)));
        }
        if (Unit.Length > 0) context.DrawText(Text(Unit, UiTheme.Text3, 9), new Point(4, Bounds.Height - 14));
        foreach (var (hz, text) in LabelHz.Select(hz => (hz, Short(hz))))
        {
            var label = Text(text, UiTheme.Text3);
            double x = plot.X + EqCurve.X(hz, plot.Width) - label.Width / 2;
            context.DrawText(label, new Point(Math.Clamp(x, plot.X, Bounds.Width - label.Width - 2), plot.Bottom + 4));
        }

        // The curve on a log grid, one point every ~2 px, filled from the 0 line in the block colour.
        int count = Math.Clamp((int)(plot.Width / 2), 32, 600);
        var hzs = EqCurve.LogGrid(count);
        var response = EqCurve.Response(bands.Select(b => b.Point).ToList(), count);
        if (lowCut is not null || highCut is not null)
            for (int i = 0; i < count; i++)
                response[i] += (lowCut is { } low ? EqCurve.CutDb(hzs[i], low, false) : 0) + (highCut is { } high ? EqCurve.CutDb(hzs[i], high, true) : 0);
        var points = hzs.Select((hz, i) => new Point(plot.X + EqCurve.X(hz, plot.Width), plot.Y + Math.Clamp(EqCurve.Y(response[i], Range, plot.Height), 0, plot.Height))).ToList();
        var color = ColorOf(CurveBrush);
        var fill = new StreamGeometry();
        using (var path = fill.Open())
        {
            path.BeginFigure(new Point(points[0].X, zero), true);
            foreach (var point in points) path.LineTo(point);
            path.LineTo(new Point(points[^1].X, zero));
            path.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)), null, fill);
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(points[0], false);
            foreach (var point in points.Skip(1)) path.LineTo(point);
            path.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(CurveBrush, 2, lineJoin: PenLineJoin.Round), line);
        foreach (var (cut, label) in new[] { (lowCut, "LC"), (highCut, "HC") })
        {
            if (cut is not { } hz) continue;
            double x = plot.X + EqCurve.X(hz, plot.Width);
            context.DrawLine(new Pen(UiTheme.Accent, 1, new DashStyle([3, 3], 0)), new Point(x, plot.Y), new Point(x, plot.Bottom));
            var tag = Text($"{label} {Short(hz)}", UiTheme.Accent, 9);
            context.DrawText(tag, new Point(Math.Clamp(x + 3, plot.X, Math.Max(plot.X, plot.Right - tag.Width)), plot.Y + 2));
        }

        // Parametric nodes: block colour with a dark rim; the selected one is larger, amber-ringed while the graph has focus.
        // Graphic band points are the EqBandPoint children, drawn over this.
        for (int i = 0; i < (Parametric ? bands.Count : 0); i++)
        {
            var at = PointOf(i);
            bool selected = i == Selected;
            double radius = Parametric ? 7 : 5;
            if (selected) radius += 1;
            context.DrawEllipse(CurveBrush, new Pen(UiTheme.Bg, 2), at, radius, radius);
            if (selected && IsFocused) context.DrawEllipse(null, new Pen(UiTheme.Accent, 1.5), at, radius + 3, radius + 3);
            if (Parametric)
            {
                var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), UiTheme.Bg, 9);
                context.DrawText(number, new Point(at.X - number.Width / 2, at.Y - number.Height / 2));
            }
        }
    }
}
