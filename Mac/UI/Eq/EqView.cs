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
/// Graphic EQ: the response graph alone, one focusable labelled point per band (L2: no band faders); Parametric EQ:
/// the graph with a node per band and a strip with each band's frequency, gain and Q field. The model's other
/// parameters (Volume, level, cuts) are vertical faders as tall as the plot on the right (L3). Every edit goes through <c>set(slot, value)</c> and <c>reset(slot)</c>, the knob cards' path.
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
    readonly Dictionary<int, Control> controls = [];
    readonly Dictionary<int, TextBlock> valueTexts = [];
    readonly Dictionary<int, TextBox> qFields = [];
    readonly List<EqLevelFader> levelFaders = [];
    Control? strip;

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
        var sceneChangedBands = new HashSet<int>();
        for (int i = 0; i < bands.Count; i++)
            if (!Parametric && this.changed.Contains(bands[i].GainParameter.Name)) sceneChangedBands.Add(i);
        Graph = new EqGraphView(bands, Parametric, range, Parametric ? "dB" : "", brush, sceneChangedBands) { Name = "EqGraph" };
        Avalonia.Automation.AutomationProperties.SetName(Graph, MacText.T("Curva del ecualizador"));
        Graph.GainRequested += (band, value) => Edit(band, bands[band].GainParameter, value, FocusKey(band));
        Graph.HzRequested += (band, value) => Edit(band, bands[band].FrequencyParameter!, value, FocusKey(band));
        Graph.QRequested += (band, value) => Edit(band, bands[band].QParameter!, value, FocusKey(band));
        Graph.ResetRequested += band => ResetBand(band, FocusKey(band));
        if (selectedAfterRebuild is { } selected && selected.Code == algorithm.Code) Graph.Select(selected.Band);
        for (int i = 0; i < bands.Count; i++)
            controls[bands[i].GainParameter.Slot] = Parametric ? Graph : Graph.Handles[i];

        // Row 0: the graph (the band points carry the values, so it takes the whole height) and the model's other
        // parameters as vertical faders lined up with its plot; row 1 (parametric): the band boxes.
        RowDefinitions = new RowDefinitions("*,Auto");
        Children.Add(Graph);
        if (Parametric)
        {
            strip = BandStrip(brush);
            Grid.SetRow(strip, 1);
            Grid.SetColumnSpan(strip, 2);
            Children.Add(strip);
            RowSpacing = 8;
        }

        var levels = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var parameter in algorithm.Parameters.Where(p => !bandParameters.Contains(p.Slot)).OrderBy(p => p.Slot))
            if (Level(parameter, brush) is { } group) levels.Children.Add(group);
        var side = new Grid { RowDefinitions = new RowDefinitions($"{EqGraphView.Top},*,{EqGraphView.Bottom}") };
        Grid.SetRow(levels, 1);
        side.Children.Add(levels);
        Grid.SetColumn(side, 1);
        Children.Add(side);
        if (levels.Children.Count == 0) ColumnSpacing = 0;

        SizeChanged += (_, e) => Fit(e.NewSize.Height);
        if (Parametric) Restore(Graph, "graph");
        else
            for (int i = 0; i < Graph.Handles.Count; i++) Restore(Graph.Handles[i], FocusKey(i));
    }

    string FocusKey(int band) => Parametric ? "graph" : $"point-{band}";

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
    /// <summary>The graphic band points on the curve, left to right (empty on the parametric model).</summary>
    internal IReadOnlyList<EqBandPoint> Points => Graph.Handles;
    /// <summary>The model's other parameters (Volume, level, cuts), as vertical faders beside the graph.</summary>
    internal IReadOnlyList<EqLevelFader> LevelFaders => levelFaders;
    /// <summary>The control that edits each parameter slot (band point, knob, Q field or the graph for parametric bands).</summary>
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
        RememberFocus(focusKey);
    }

    void RememberFocus(string focusKey)
    {
        bool focused = focusKey == "graph" ? Graph.IsFocused
            : Graph.Handles.Any(h => h.IsFocused) || qFields.Values.Any(q => q.IsFocused) || levelFaders.Any(f => f.IsFocused);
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

    /// <summary>Repaints the graph (points and their labels) and the band's value line and Q field.</summary>
    void Show(int index)
    {
        var band = bands[index];
        Graph.Refresh();
        if (valueTexts.TryGetValue(index, out var text)) text.Text = Parametric ? BandLine(band) : EqCurve.Signed(band.Gain);
        if (qFields.TryGetValue(index, out var q) && !q.IsFocused) q.Text = QText(band.Q);
    }

    static string Hz(double hz) => hz >= 1000 ? (hz / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " kHz" : hz.ToString("0", CultureInfo.InvariantCulture) + " Hz";
    static string BandLine(EqBand band) => $"{Hz(band.Hz)} · {EqCurve.Signed(band.Gain, "dB")}";
    static string QText(double q) => q.ToString("0.##", CultureInfo.InvariantCulture);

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

    // The model's other parameters: a vertical fader as tall as the plot, its name and value beside it.
    Control? Level(ParameterInfo parameter, IBrush brush)
    {
        int slot = parameter.Slot;
        float raw = effect.Parameters[slot];
        var (minimum, maximum) = parameter.Bounds(effect);
        if (!float.IsFinite(raw) || !float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum) return null;
        bool sceneChanged = changed.Contains(parameter.Name);
        var fader = new EqLevelFader(parameter, minimum, maximum, StepOf(parameter), sceneChanged ? UiTheme.Accent : brush)
        {
            Value = Math.Clamp(raw, minimum, maximum), Tag = $"parameter-{slot}",
        };
        var value = new TextBlock { Text = fader.ValueText, FontSize = 14, FontWeight = FontWeight.Bold, FontFeatures = InspectorKit.Tabular, Foreground = sceneChanged ? UiTheme.Accent : UiTheme.Text };
        string focusKey = $"level-{slot}";
        fader.Requested += requested =>
        {
            float next = EqCurve.Snap(requested, minimum, maximum, StepOf(parameter));
            if (next == (float)fader.Value) return;
            fader.Value = next;
            value.Text = fader.ValueText;
            RememberFocus(focusKey);
            set(slot, next);
        };
        fader.ResetRequested += () =>
        {
            fader.Value = Math.Clamp(Catalog.DefaultValue(parameter.Default), minimum, maximum);
            value.Text = fader.ValueText;
            RememberFocus(focusKey);
            reset(slot);
        };
        Restore(fader, focusKey);
        levelFaders.Add(fader);
        controls[slot] = fader;
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = parameter.Name, FontSize = 11, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 90 }, value },
        };
        var group = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = 6 };
        group.Classes.Add("eq-side");
        group.Children.Add(fader);
        Grid.SetColumn(text, 1);
        group.Children.Add(text);
        return group;
    }

    /// <summary>Short inspectors keep only the parametric graph (its nodes still edit the bands); taller ones add the band boxes.</summary>
    void Fit(double height)
    {
        if (strip is null) return;
        strip.IsVisible = height <= 0 || height >= 150;
        RowSpacing = strip.IsVisible ? 8 : 0;
    }
}
