// Our own (odd/tasks/studio-global-eq-graph.md S1-S3): the global EQ of Ajustes with the inspector's EQ graph.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>
/// The pedal's global EQ: the parametric graph (<see cref="EqGraphView"/>) with its four bands as draggable nodes
/// (frequency and gain; wheel: Q), a Hz / dB / Q field per band, and the Low Cut and High Cut fields drawn on the curve as
/// slopes (19 and 20001 are the "off" edges). Nothing is sent from here: edits are staged and handed to
/// <c>commit</c> as one list, on pointer release (drags), straight away (fields, reset) or after a short pause
/// (wheel and arrow keys), so the host confirms and verifies them through its write path. ON/OFF and the master volume
/// are rows of the page, not of this view.
/// </summary>
internal sealed class GlobalEqView : StackPanel
{
    internal const int LowCutSelector = 1, HighCutSelector = 28, BandCount = 4;
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(700);

    readonly Action<IReadOnlyList<(int Selector, float Value)>> commit;
    readonly Action<string> reject;
    readonly List<EqBand> bands = [];
    readonly Dictionary<int, EqSettingDefinition> definitions = [];
    readonly Dictionary<int, float> values = [];
    readonly Dictionary<int, float> baseline = [];
    readonly SortedDictionary<int, float> staged = [];
    readonly Dictionary<int, TextBox> boxes = [];
    readonly Dictionary<int, TextBlock> cutStates = [];
    DispatcherTimer? timer;

    internal GlobalEqView(DeviceSettings state, IBrush brush, Action<IReadOnlyList<(int Selector, float Value)>> commit, Action<string> reject)
    {
        this.commit = commit;
        this.reject = reject;
        Name = "GlobalEq";
        Spacing = 10;
        foreach (var definition in DeviceSettings.Equalizer.Where(d => d.Selector != 30))
        {
            definitions[definition.Selector] = definition;
            float raw = state.Eq(definition.Selector);
            float value = float.IsFinite(raw) ? Math.Clamp(raw, definition.Minimum, definition.Maximum) : definition.Default ?? definition.Minimum;
            values[definition.Selector] = baseline[definition.Selector] = value;
        }
        for (int band = 0; band < BandCount; band++)
            bands.Add(new EqBand
            {
                Label = string.Format(MacText.T("Banda {0}"), band + 1),
                GainParameter = Parameter(GainSelector(band), "dB"), FrequencyParameter = Parameter(HzSelector(band), "Hz"), QParameter = Parameter(QSelector(band), ""),
                GainStep = .1, QStep = .1,
            });
        Graph = new EqGraphView(bands, true, 20, "dB", brush) { Name = "GlobalEqGraph", Height = 230 };
        Avalonia.Automation.AutomationProperties.SetName(Graph, MacText.T("Curva del ecualizador"));
        Graph.GainRequested += (band, value) => FromGraph(GainSelector(band), value, .1);
        Graph.HzRequested += (band, value) => FromGraph(HzSelector(band), value, 1);
        Graph.QRequested += (band, value) => FromGraph(QSelector(band), value, .01);
        Graph.ResetRequested += Reset;
        Graph.DragEnded += _ => Flush();
        Children.Add(Graph);
        Children.Add(BandStrip(brush));
        Children.Add(CutRow());
        Children.Add(AreaKit.Hint(MacText.T("Nodos: arrastra para frecuencia y ganancia · rueda o campo: Q · flechas, ⇧ para más · doble clic o Inicio: valor inicial")));
        Children.Add(AreaKit.Hint(MacText.T("Low Cut 19 y High Cut 20001 son los extremos que apagan el corte. Cada cambio se confirma y se envía al soltar el nodo o al confirmar el campo.")));
        Sync();
        DetachedFromVisualTree += (_, _) => { timer?.Stop(); staged.Clear(); };
    }

    internal EqGraphView Graph { get; }
    internal IReadOnlyList<EqBand> Bands => bands;
    /// <summary>The number box of a global EQ setting (named <c>Eq&lt;selector&gt;</c>).</summary>
    internal TextBox Box(int selector) => boxes[selector];
    /// <summary>Settings changed on screen and not handed to the host yet.</summary>
    internal IReadOnlyDictionary<int, float> Staged => staged;

    static int HzSelector(int band) => 8 + band * 4;
    static int QSelector(int band) => 9 + band * 4;
    static int GainSelector(int band) => 10 + band * 4;

    // The graph's bands only need names and slots; the selector is the slot so Parameters keep the device order.
    static ParameterInfo Parameter(int selector, string unit) =>
        new(selector, DeviceSettings.Equalizer.Single(d => d.Selector == selector).Name, "Slider", unit, "", "0");

    /// <summary>How a value is written in its field: Q with two decimals ("0.70", never 0.69999998), the rest as short numbers.</summary>
    internal static string Format(int selector, double value) =>
        value.ToString(selector is 9 or 13 or 17 or 21 ? "0.00" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>Records a requested value (clamped, stepped) and repaints; false when it changes nothing.</summary>
    bool Stage(int selector, double requested, double step)
    {
        var definition = definitions[selector];
        float value = EqCurve.Snap(requested, definition.Minimum, definition.Maximum, step);
        if (value == values[selector]) return false;
        values[selector] = value;
        staged[selector] = value;
        Sync();
        return true;
    }

    // Graph gestures: while a node is dragged nothing is sent (the release commits); wheel and arrows wait for a pause.
    void FromGraph(int selector, double requested, double step)
    {
        if (!Stage(selector, requested, step) || Graph.Dragging is not null) return;
        timer ??= MakeTimer();
        timer.Stop();
        timer.Start();
    }

    DispatcherTimer MakeTimer()
    {
        var made = new DispatcherTimer { Interval = Pause };
        made.Tick += (_, _) => Flush();
        return made;
    }

    void Reset(int band)
    {
        foreach (int selector in new[] { HzSelector(band), GainSelector(band), QSelector(band) })
            Stage(selector, definitions[selector].Default ?? definitions[selector].Minimum, 0);
        Flush();
    }

    /// <summary>Hands what changed since it was read to the host (one call, ordered by setting); nothing when it all came back to its start.</summary>
    internal void Flush()
    {
        timer?.Stop();
        var changes = staged.Where(s => s.Value != baseline[s.Key]).Select(s => (s.Key, s.Value)).ToList();
        staged.Clear();
        if (changes.Count > 0) commit(changes);
    }

    /// <summary>After any change: band values, graph, cut slopes, fields.</summary>
    void Sync()
    {
        for (int band = 0; band < bands.Count; band++)
        {
            bands[band].Hz = values[HzSelector(band)];
            bands[band].Q = values[QSelector(band)];
            bands[band].Gain = values[GainSelector(band)];
        }
        Graph.LowCut = EqCurve.LowCutOn(values[LowCutSelector]) ? values[LowCutSelector] : null;
        Graph.HighCut = EqCurve.HighCutOn(values[HighCutSelector]) ? values[HighCutSelector] : null;
        Graph.Refresh();
        foreach (var (selector, box) in boxes)
            if (!box.IsFocused) box.Text = Format(selector, values[selector]);
        foreach (var (selector, state) in cutStates)
            state.Text = (selector == LowCutSelector ? EqCurve.LowCutOn(values[selector]) : EqCurve.HighCutOn(values[selector])) ? "ON" : "OFF";
    }

    TextBox Field(int selector, string name)
    {
        var definition = definitions[selector];
        var box = new TextBox
        {
            Name = $"Eq{selector}", Text = Format(selector, values[selector]), Width = 72, MinWidth = 0, Height = 24, MinHeight = 24,
            Padding = new Thickness(6, 2), FontSize = 11.5, Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2,
            CornerRadius = UiTheme.RadiusSmall, VerticalContentAlignment = VerticalAlignment.Center,
        };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        ToolTip.SetTip(box, string.Format(CultureInfo.CurrentCulture, "{0} … {1}", definition.Minimum, definition.Maximum));
        void Commit()
        {
            string text = (box.Text ?? "").Trim();
            if (text == Format(selector, values[selector])) return; // what is shown never writes
            if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double requested)
                || !double.IsFinite(requested) || requested < definition.Minimum || requested > definition.Maximum)
            {
                reject(string.Format(CultureInfo.CurrentCulture, MacText.T("Introduce un valor entre {0} y {1}."), definition.Minimum, definition.Maximum));
                box.Text = Format(selector, values[selector]);
                return;
            }
            bool changed = Stage(selector, requested, 0);
            box.Text = Format(selector, values[selector]);
            if (changed) Flush();
        }
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Commit();
            e.Handled = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        box.LostFocus += (_, _) => Commit();
        boxes[selector] = box;
        return box;
    }

    static TextBlock Unit(string text) =>
        new() { Text = text, FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Width = 24 };

    // One box per band under the graph: caption and the three fields.
    Control BandStrip(IBrush brush)
    {
        var strip = new UniformGrid { Rows = 1, Columns = BandCount };
        for (int band = 0; band < BandCount; band++)
        {
            int index = band;
            var caption = InspectorKit.Caption(bands[band].Label.ToUpperInvariant());
            caption.Foreground = brush;
            var stack = new StackPanel { Spacing = 4, Children = { caption } };
            foreach (var (selector, unit) in new[] { (HzSelector(band), "Hz"), (GainSelector(band), "dB"), (QSelector(band), "Q") })
            {
                var field = Field(selector, $"{bands[band].Label} {unit}");
                field.GotFocus += (_, _) => Graph.Select(index);
                stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Unit(unit), field } });
            }
            var box = new Border
            {
                Padding = new Thickness(10, 6), Margin = new Thickness(band == 0 ? 0 : 4, 0, 0, 0), CornerRadius = UiTheme.RadiusSmall,
                BorderThickness = new Thickness(1), BorderBrush = UiTheme.Line, Background = UiTheme.Surface1, Child = stack,
            };
            box.PointerPressed += (_, _) => Graph.Select(index);
            strip.Children.Add(box);
        }
        return strip;
    }

    // Low Cut and High Cut: a field each and whether the cut is on (19 / 20001 are the off edges).
    Control CutRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        foreach (var (selector, name) in new[] { (LowCutSelector, "Low Cut"), (HighCutSelector, "High Cut") })
        {
            var state = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Width = 28 };
            cutStates[selector] = state;
            row.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { new TextBlock { Text = name, FontSize = 12.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Width = 64 }, Field(selector, name), state },
            });
        }
        return row;
    }
}
