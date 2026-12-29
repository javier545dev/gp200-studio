// Our own (odd/tasks/eq-view.md S2-S3): the EQ response graph with one draggable point per band.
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
/// Graphic bands move up and down; parametric nodes also move sideways (frequency) and take the wheel (Q).
/// It only asks for values; <see cref="EqView"/> clamps, steps and applies them.
/// </summary>
internal sealed class EqGraphView : Control
{
    const double HitRadius = 14, Left = 34, Right = 10, Top = 10, Bottom = 20;
    static readonly double[] GridHz = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];
    static readonly double[] LabelHz = [50, 100, 200, 500, 1000, 2000, 5000, 10000];
    readonly IReadOnlyList<EqBand> bands;
    int? dragging;

    internal EqGraphView(IReadOnlyList<EqBand> bands, bool parametric, double range, string unit, IBrush brush)
    {
        this.bands = bands;
        Parametric = parametric;
        Range = range > 0 ? range : 12;
        Unit = unit;
        CurveBrush = brush;
        Focusable = true;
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

    internal event Action<int, double>? GainRequested;
    internal event Action<int, double>? HzRequested;
    internal event Action<int, double>? QRequested;
    internal event Action<int>? ResetRequested;

    /// <summary>The plotting area inside the axis labels, in local coordinates.</summary>
    internal Rect Plot => new(Left, Top, Math.Max(1, Bounds.Width - Left - Right), Math.Max(1, Bounds.Height - Top - Bottom));

    double ResponseAt(double hz) => EqCurve.ResponseDb(hz, bands.Select(b => b.Point));

    /// <summary>Where band <paramref name="band"/> is drawn: on the curve for a graphic band, at its gain for a parametric node.</summary>
    internal Point PointOf(int band)
    {
        var plot = Plot;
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

    internal bool BeginDrag(Point point)
    {
        if (Hit(point) is not int band) return false;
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

    internal void EndDrag() => dragging = null;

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
        foreach (var (hz, text) in Parametric ? LabelHz.Select(hz => (hz, Short(hz))) : bands.Select(b => (b.Hz, b.Label)))
        {
            var label = Text(text, UiTheme.Text3);
            double x = plot.X + EqCurve.X(hz, plot.Width) - label.Width / 2;
            context.DrawText(label, new Point(Math.Clamp(x, plot.X, Bounds.Width - label.Width - 2), plot.Bottom + 4));
        }

        // The curve on a log grid, one point every ~2 px, filled from the 0 line in the block colour.
        int count = Math.Clamp((int)(plot.Width / 2), 32, 600);
        var hzs = EqCurve.LogGrid(count);
        var response = EqCurve.Response(bands.Select(b => b.Point).ToList(), count);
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

        // Band points: block colour with a dark rim; the selected one is larger, amber-ringed while the graph has focus.
        for (int i = 0; i < bands.Count; i++)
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
