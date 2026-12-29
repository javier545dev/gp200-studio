// Our own (odd/tasks/eq-view.md S1-S5): the inspector body for EQ blocks, in the artboard 04 language.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Graphic EQ: the response graph over one fader per band; Parametric EQ: the graph with a node per band and a
/// strip with each band's frequency, gain and Q field. The model's other parameters (level, cuts) are compact knobs
/// on the right. Every edit goes through <c>set(slot, value)</c> and <c>reset(slot)</c>, the knob cards' path.
/// </summary>
internal sealed class EqView : Grid
{
    // The inspector is rebuilt after every edit: the next view gives the focus back to the control that made it.
    static (uint Code, string Key)? focusAfterRebuild;
    static (uint Code, int Band)? selectedAfterRebuild;

    readonly AlgorithmInfo algorithm;
    readonly Effect effect;
    readonly Action<int, float> set;
    readonly Action<int> reset;
    readonly IReadOnlySet<string> changed;
    readonly List<EqBand> bands = [];
    readonly List<EqFader> faders = [];
    readonly Dictionary<int, Control> controls = [];
    readonly Dictionary<int, TextBlock> valueTexts = [];
    readonly Dictionary<int, TextBox> qFields = [];
    readonly Grid faderRow = new();

    internal EqView(AlgorithmInfo algorithm, Effect effect, IBrush brush, Action<int, float> set, Action<int> reset, IReadOnlySet<string>? changed = null)
    {
        this.algorithm = algorithm;
        this.effect = effect;
        this.set = set;
        this.reset = reset;
        this.changed = changed ?? new HashSet<string>();
        Parametric = IsParametric(algorithm);
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        ColumnSpacing = 12;

        var bandParameters = new HashSet<int>();
        if (Parametric)
        {
            for (int band = 0; band < 4; band++)
            {
                var frequency = Slot(1 + band * 3);
                var q = Slot(2 + band * 3);
                var gain = Slot(3 + band * 3);
                if (frequency is null || q is null || gain is null) continue;
                bands.Add(new EqBand
                {
                    Label = string.Format(MacText.T("Banda {0}"), band + 1), GainParameter = gain, FrequencyParameter = frequency, QParameter = q,
                    Hz = Value(frequency), Gain = Value(gain), Q = Value(q), GainStep = StepOf(gain), QStep = StepOf(q),
                });
                bandParameters.UnionWith([frequency.Slot, q.Slot, gain.Slot]);
            }
        }
        else
        {
            foreach (var parameter in algorithm.Parameters)
            {
                if (EqCurve.FrequencyOf(parameter.Name) is not double hz) continue;
                bands.Add(new EqBand { Label = parameter.Name, GainParameter = parameter, Hz = hz, Gain = Value(parameter), Q = EqCurve.GraphicQ, GainStep = StepOf(parameter) });
                bandParameters.Add(parameter.Slot);
            }
        }

        double range = bands.Count == 0 ? 12 : bands.Max(b => { var (lo, hi) = b.GainParameter.Bounds(effect); return Math.Max(Math.Abs(lo), Math.Abs(hi)); });
        Graph = new EqGraphView(bands, Parametric, range, Parametric ? "dB" : "", brush) { Name = "EqGraph" };
        Avalonia.Automation.AutomationProperties.SetName(Graph, MacText.T("Curva del ecualizador"));
        Graph.GainRequested += (band, value) => Edit(band, bands[band].GainParameter, value, "graph");
        Graph.HzRequested += (band, value) => Edit(band, bands[band].FrequencyParameter!, value, "graph");
        Graph.QRequested += (band, value) => Edit(band, bands[band].QParameter!, value, "graph");
        Graph.ResetRequested += band => ResetBand(band, "graph");
        if (selectedAfterRebuild is { } selected && selected.Code == algorithm.Code) Graph.Select(selected.Band);
        foreach (var band in bands) controls[band.GainParameter.Slot] = Graph;

        var left = new Grid { RowDefinitions = new RowDefinitions("3*,Auto"), RowSpacing = 8 };
        left.Children.Add(Graph);
        Control strip = Parametric ? BandStrip(brush) : FaderRow(brush);
        Grid.SetRow(strip, 1);
        left.Children.Add(strip);
        Children.Add(left);

        var side = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var parameter in algorithm.Parameters.Where(p => !bandParameters.Contains(p.Slot)))
            if (Compact(parameter, brush) is { } card) side.Children.Add(card);
        Grid.SetColumn(side, 1);
        Children.Add(side);
        if (side.Children.Count == 0) ColumnSpacing = 0;

        SizeChanged += (_, e) => Fit(e.NewSize.Height);
        Restore(Graph, "graph");
    }

    /// <summary>EQ blocks with an EQ view: the Parametric EQ, or a graphic model whose bands are named by frequency.</summary>
    internal static bool Handles(AlgorithmInfo? algorithm, int module)
    {
        if (algorithm is null || algorithm.IsNone || !algorithm.ParametersKnown) return false;
        if (IsParametric(algorithm)) return true;
        bool eq = algorithm.Module == "EQ" || module >= 0 && module < PresetDocument.Modules.Length && PresetDocument.Modules[module] == "EQ";
        return eq && algorithm.Parameters.Count(p => p.Kind == "Slider" && EqCurve.FrequencyOf(p.Name) is not null) >= 2
            && algorithm.Parameters.All(p => p.Kind == "Slider");
    }

    /// <summary>The Parametric EQ: its own model flag, or its native code with the PEQ parameter words.</summary>
    static bool IsParametric(AlgorithmInfo algorithm) =>
        algorithm.IsPeq || Catalog.IsPeqCode(algorithm.Code) && algorithm.Parameters.Count(p => p.IsPeq) >= 13;

    internal bool Parametric { get; }
    internal EqGraphView Graph { get; }
    internal IReadOnlyList<EqBand> Bands => bands;
    internal IReadOnlyList<EqFader> Faders => faders;
    /// <summary>The control that edits each parameter slot (fader, knob or the graph for parametric bands).</summary>
    internal IReadOnlyDictionary<int, Control> Controls => controls;
    internal TextBox? QField(int band) => qFields.GetValueOrDefault(band);

    ParameterInfo? Slot(int slot) => algorithm.Parameters.FirstOrDefault(p => p.Slot == slot);
    double Value(ParameterInfo parameter)
    {
        var (minimum, maximum) = parameter.Bounds(effect);
        float raw = effect.Parameters[parameter.Slot];
        return float.IsFinite(raw) ? Math.Clamp(raw, minimum, maximum) : Catalog.DefaultValue(parameter.Default);
    }
    static double StepOf(ParameterInfo parameter) => Math.Max(parameter.Number("step", 1), .0001f);

    double Current(EqBand band, ParameterInfo parameter) =>
        parameter == band.FrequencyParameter ? band.Hz : parameter == band.QParameter ? band.Q : band.Gain;

    void Store(EqBand band, ParameterInfo parameter, double value)
    {
        if (parameter == band.FrequencyParameter) band.Hz = value;
        else if (parameter == band.QParameter) band.Q = value;
        else band.Gain = value;
    }

    /// <summary>Clamps and steps a requested value, keeps it, repaints and sends it through the parameter path.</summary>
    void Edit(int index, ParameterInfo parameter, double requested, string focusKey)
    {
        var band = bands[index];
        var (minimum, maximum) = parameter.Bounds(effect);
        float value = EqCurve.Snap(requested, minimum, maximum, StepOf(parameter));
        if (value == (float)Current(band, parameter)) return;
        Store(band, parameter, value);
        Show(index);
        Remember(index, focusKey);
        set(parameter.Slot, value);
    }

    void ResetBand(int index, string focusKey)
    {
        var band = bands[index];
        foreach (var parameter in band.Parameters) Store(band, parameter, Catalog.DefaultValue(parameter.Default));
        Show(index);
        Remember(index, focusKey);
        foreach (var parameter in band.Parameters) reset(parameter.Slot);
    }

    void Remember(int band, string focusKey)
    {
        selectedAfterRebuild = (algorithm.Code, band);
        bool focused = focusKey == "graph" ? Graph.IsFocused : controls.Values.OfType<EqFader>().Any(f => f.IsFocused) || qFields.Values.Any(q => q.IsFocused);
        focusAfterRebuild = focused ? (algorithm.Code, focusKey) : null;
    }

    void Restore(Control control, string key)
    {
        if (focusAfterRebuild is not { } wanted || wanted.Code != algorithm.Code || wanted.Key != key) return;
        control.AttachedToVisualTree += (_, _) =>
        {
            if (focusAfterRebuild != wanted) return;
            focusAfterRebuild = null;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => control.Focus(NavigationMethod.Tab));
        };
    }

    /// <summary>Repaints the graph and the band's fader, value line and Q field.</summary>
    void Show(int index)
    {
        var band = bands[index];
        Graph.InvalidateVisual();
        if (index < faders.Count) faders[index].Value = band.Gain;
        if (valueTexts.TryGetValue(index, out var text)) text.Text = Parametric ? BandLine(band) : EqCurve.Signed(band.Gain);
        if (qFields.TryGetValue(index, out var q) && !q.IsFocused) q.Text = QText(band.Q);
    }

    static string Hz(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " kHz" : hz.ToString("0", CultureInfo.InvariantCulture) + " Hz";
    static string BandLine(EqBand band) => $"{Hz(band.Hz)} · {EqCurve.Signed(band.Gain, "dB")}";
    static string QText(double q) => q.ToString("0.##", CultureInfo.InvariantCulture);

    // Graphic: one column per band (value, fader, frequency), evenly spaced under the graph.
    Control FaderRow(IBrush brush)
    {
        faderRow.RowDefinitions = new RowDefinitions("Auto,*,Auto");
        faderRow.MinHeight = 0;
        for (int i = 0; i < bands.Count; i++)
        {
            int index = i;
            var band = bands[i];
            var (minimum, maximum) = band.GainParameter.Bounds(effect);
            bool sceneChanged = changed.Contains(band.GainParameter.Name);
            var fader = new EqFader(band.Label, minimum, maximum, band.GainStep, "", sceneChanged ? UiTheme.Accent : brush)
            {
                Value = band.Gain, Tag = $"parameter-{band.GainParameter.Slot}", HorizontalAlignment = HorizontalAlignment.Center,
            };
            Avalonia.Automation.AutomationProperties.SetName(fader, band.Label);
            fader.Requested += value => Edit(index, band.GainParameter, value, $"fader-{index}");
            fader.ResetRequested += () => ResetBand(index, $"fader-{index}");
            fader.GotFocus += (_, _) => Graph.Select(index);
            Restore(fader, $"fader-{index}");
            faders.Add(fader);
            controls[band.GainParameter.Slot] = fader;
            var value = new TextBlock
            {
                Text = EqCurve.Signed(band.Gain), FontSize = 11.5, FontWeight = FontWeight.Bold, FontFeatures = InspectorKit.Tabular,
                Foreground = sceneChanged ? UiTheme.Accent : UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center,
            };
            valueTexts[index] = value;
            var label = new TextBlock { Text = band.Label, FontSize = 10.5, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center };
            faderRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            foreach (var (control, row) in new (Control, int)[] { (value, 0), (fader, 1), (label, 2) })
            {
                Grid.SetColumn(control, i);
                Grid.SetRow(control, row);
                faderRow.Children.Add(control);
            }
        }
        return faderRow;
    }

    // Parametric: one box per band under the graph: caption, "freq · gain", and the Q field.
    Control BandStrip(IBrush brush)
    {
        var strip = new UniformGrid { Rows = 1, Columns = Math.Max(1, bands.Count) };
        for (int i = 0; i < bands.Count; i++)
        {
            int index = i;
            var band = bands[i];
            bool sceneChanged = band.Parameters.Any(p => changed.Contains(p.Name));
            var caption = InspectorKit.Caption(band.Label.ToUpperInvariant());
            caption.Foreground = sceneChanged ? UiTheme.Accent : brush;
            var line = new TextBlock { Text = BandLine(band), FontSize = 11.5, FontWeight = FontWeight.SemiBold, FontFeatures = InspectorKit.Tabular, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
            valueTexts[index] = line;
            var q = new TextBox
            {
                Text = QText(band.Q), Width = 52, MinWidth = 0, Height = 24, MinHeight = 24, Padding = new Thickness(6, 2), FontSize = 11.5,
                Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2, CornerRadius = UiTheme.RadiusSmall, VerticalContentAlignment = VerticalAlignment.Center,
                Tag = $"parameter-{band.QParameter!.Slot}",
            };
            Avalonia.Automation.AutomationProperties.SetName(q, $"{band.Label} Q");
            void Commit()
            {
                string text = (q.Text ?? "").Trim().Replace(',', '.');
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double requested))
                    Edit(index, band.QParameter, requested, $"q-{index}");
                q.Text = QText(band.Q);
            }
            q.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Commit();
                e.Handled = true;
            }, RoutingStrategies.Bubble, handledEventsToo: true);
            q.LostFocus += (_, _) => Commit();
            q.GotFocus += (_, _) => Graph.Select(index);
            Restore(q, $"q-{index}");
            qFields[index] = q;
            controls[band.QParameter.Slot] = q;
            var qRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Q", FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center }, q } };
            var box = new Border
            {
                Padding = new Thickness(10, 6), Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0), CornerRadius = UiTheme.RadiusSmall, BorderThickness = new Thickness(1),
                BorderBrush = sceneChanged ? UiTheme.Accent : UiTheme.Line, Background = UiTheme.Surface1,
                Child = new StackPanel { Spacing = 3, Children = { caption, line, qRow } },
            };
            box.PointerPressed += (_, _) => Graph.Select(index);
            strip.Children.Add(box);
        }
        return strip;
    }

    // The model's other parameters: a small knob card each (the knob cards' control and behaviour, at 44 px).
    Control? Compact(ParameterInfo parameter, IBrush brush)
    {
        int slot = parameter.Slot;
        float raw = effect.Parameters[slot];
        var (minimum, maximum) = parameter.Bounds(effect);
        if (!float.IsFinite(raw) || !float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum) return null;
        bool sceneChanged = changed.Contains(parameter.Name);
        var knob = new RotaryKnob
        {
            Tag = $"parameter-{slot}", Minimum = minimum, Maximum = maximum, Value = Math.Clamp(raw, minimum, maximum), Width = 44, Height = 44,
            TickFrequency = StepOf(parameter), PeqWord = parameter.IsPeq ? slot : null, ArcBrush = sceneChanged ? UiTheme.Accent : brush, VerticalAlignment = VerticalAlignment.Center,
        };
        Avalonia.Automation.AutomationProperties.SetName(knob, parameter.Name);
        var value = new TextBlock { Text = parameter.EditText((float)knob.Value), FontSize = 14, FontWeight = FontWeight.Bold, FontFeatures = InspectorKit.Tabular, Foreground = sceneChanged ? UiTheme.Accent : UiTheme.Text };
        knob.ValueChanged += (_, e) =>
        {
            value.Text = parameter.EditText((float)e.NewValue);
            set(slot, (float)e.NewValue);
        };
        knob.DoubleTapped += (_, _) => reset(slot);
        controls[slot] = knob;
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = parameter.Name, FontSize = 11, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 90 }, value },
        };
        var card = new Border
        {
            Padding = new Thickness(8, 6, 12, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), MinWidth = 150,
            BorderBrush = sceneChanged ? UiTheme.Accent : UiTheme.Line, Background = sceneChanged ? InspectorKit.ChangedCard : UiTheme.Surface1,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { knob, text } },
        };
        card.Classes.Add("eq-side");
        return card;
    }

    /// <summary>Short inspectors keep only the graph (its points still edit the bands); taller ones add the faders or band boxes.</summary>
    void Fit(double height)
    {
        if (Children[0] is not Grid left || left.Children.Count < 2) return;
        left.Children[1].IsVisible = height <= 0 || height >= 150;
        if (left.Children[1] is Grid row && row == faderRow)
            left.RowDefinitions[1].Height = height <= 0 ? GridLength.Auto : new GridLength(Math.Clamp(height * .42, 70, 150));
    }
}
