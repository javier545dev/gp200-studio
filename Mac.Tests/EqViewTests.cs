using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>EQ view in the inspector (odd/tasks/eq-view.md S1-S5).</summary>
[Collection("UiLanguage")]
public sealed class EqViewTests
{
    const byte EqModule = 6;

    // ---------- the curve (pure) ----------

    [Fact]
    public void The_curve_is_flat_at_zero_when_every_gain_is_zero()
    {
        EqPoint[] bands = [new(125, 0, EqCurve.GraphicQ), new(800, 0, EqCurve.GraphicQ), new(4000, 0, 2)];
        var response = EqCurve.Response(bands, 64);
        Assert.Equal(64, response.Length);
        Assert.All(response, db => Assert.Equal(0, db, 9));
    }

    [Fact]
    public void A_bell_peaks_at_its_frequency_with_its_gain()
    {
        Assert.Equal(6, EqCurve.ResponseDb(1000, [new(1000, 6, 1.4)]), 9);
        Assert.Equal(-12, EqCurve.ResponseDb(250, [new(250, -12, 0.71)]), 9);
        Assert.True(EqCurve.ResponseDb(500, [new(1000, 6, 1.4)]) < 6);
        Assert.True(EqCurve.ResponseDb(2000, [new(1000, 6, 1.4)]) < 6);
        Assert.True(EqCurve.ResponseDb(20, [new(1000, 6, 1.4)]) < .2);
        // A narrower Q falls off faster.
        Assert.True(EqCurve.ResponseDb(1500, [new(1000, 6, 4)]) < EqCurve.ResponseDb(1500, [new(1000, 6, 1)]));
        // Bands add up in dB.
        Assert.Equal(EqCurve.ResponseDb(300, [new(100, 3, 1)]) + EqCurve.ResponseDb(300, [new(5000, -4, 1)]),
            EqCurve.ResponseDb(300, [new(100, 3, 1), new(5000, -4, 1)]), 9);
    }

    [Fact]
    public void The_grid_is_logarithmic_from_20_hz_to_20_khz_and_band_names_give_their_frequency()
    {
        var grid = EqCurve.LogGrid(4);
        Assert.Equal([20, 200, 2000, 20000], grid.Select(f => Math.Round(f, 6)));
        Assert.Equal(125, EqCurve.FrequencyOf("125Hz"));
        Assert.Equal(1600, EqCurve.FrequencyOf("1.6kHz"));
        Assert.Equal(4500, EqCurve.FrequencyOf("4.5kHz"));
        Assert.Null(EqCurve.FrequencyOf("Volume"));
        Assert.Equal(0, EqCurve.X(20, 300), 9);
        Assert.Equal(300, EqCurve.X(20000, 300), 9);
        Assert.Equal(1000, EqCurve.Hz(EqCurve.X(1000, 300), 300), 6);
        Assert.Equal(50, EqCurve.Y(0, 12, 100), 9);
        Assert.Equal(0, EqCurve.Y(12, 12, 100), 9);
        Assert.Equal(-6, EqCurve.Gain(EqCurve.Y(-6, 12, 100), 12, 100), 9);
        Assert.Equal("+3", EqCurve.Signed(3));
        Assert.Equal("-4.5 dB", EqCurve.Signed(-4.5, "dB"));
        Assert.Equal("0", EqCurve.Signed(0));
    }

    [Fact]
    public void Values_are_clamped_to_the_range_and_stepped_from_the_minimum()
    {
        Assert.Equal(3f, EqCurve.Snap(3.4, -50, 50, 1));
        Assert.Equal(50f, EqCurve.Snap(70, -50, 50, 1));
        Assert.Equal(-20f, EqCurve.Snap(-25, -20, 20, 1));
        Assert.Equal(3.3f, EqCurve.Snap(3.33, .1, 10, .1));
        Assert.Equal(.1f, EqCurve.Snap(0, .1, 10, .1));
        Assert.Equal(1234f, EqCurve.Snap(1234.4, 20, 20000, 1));
    }

    // ---------- the graphic EQ view ----------

    static AlgorithmInfo Graphic(string name) => CatalogRuntime.Current.ForModule(EqModule).Single(a => a.Name == name);

    static AlgorithmInfo Parametric() =>
        (AlgorithmInfo)typeof(Catalog).GetField("peq", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    static Effect Defaults(AlgorithmInfo algorithm)
    {
        var values = new float[15];
        foreach (var p in algorithm.Parameters) values[p.Slot] = Catalog.DefaultValue(p.Default);
        return new Effect(EqModule, true, algorithm.Code, values);
    }

    sealed class Host
    {
        internal readonly List<(int Slot, float Value)> Sets = [];
        internal readonly List<int> Resets = [];
        internal EqView View = null!;
        internal Window Window = null!;

        internal static Host Show(AlgorithmInfo algorithm, Effect effect)
        {
            MacText.SetLanguage("es", persist: false);
            var host = new Host();
            host.View = new EqView(algorithm, effect, UiTheme.Category[EqModule], (slot, value) => host.Sets.Add((slot, value)), slot => host.Resets.Add(slot));
            host.Window = new Window { Content = host.View, Width = 900, Height = 320 };
            host.Window.Show();
            host.Window.UpdateLayout();
            return host;
        }
    }

    [AvaloniaFact]
    public void A_graphic_eq_has_one_fader_per_band_with_frequency_and_value_and_the_rest_as_compact_controls()
    {
        var algorithm = Graphic("Guitar EQ 1");
        var host = Host.Show(algorithm, Defaults(algorithm));
        Assert.Equal(["125Hz", "400Hz", "800Hz", "1.6kHz", "4kHz"], host.View.Faders.Select(f => f.Label));
        Assert.Equal([125, 400, 800, 1600, 4000], host.View.Bands.Select(b => b.Hz));
        var texts = host.View.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("125Hz", texts);
        Assert.Contains("0", texts);
        // Volume stays a knob next to the graph.
        var volume = Assert.IsType<RotaryKnob>(host.View.Controls[5]);
        Assert.Equal("parameter-5", volume.Tag);
        Assert.All(host.View.Faders, f => Assert.True(f.Bounds.Height > 40, $"{f.Bounds}"));
        Assert.True(host.View.Graph.Bounds.Width > 200);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void A_focused_fader_moves_with_the_arrows_shift_moves_more_and_home_resets()
    {
        var algorithm = Graphic("Guitar EQ 1");
        var effect = Defaults(algorithm);
        effect.Parameters[2] = 48;
        var host = Host.Show(algorithm, effect);
        var fader = host.View.Faders[0];

        Assert.True(fader.KeyStep(Key.Up, KeyModifiers.None));
        Assert.True(fader.KeyStep(Key.Up, KeyModifiers.Shift));
        Assert.True(fader.KeyStep(Key.Down, KeyModifiers.None));
        Assert.Equal([(0, 1f), (0, 6f), (0, 5f)], host.Sets);
        Assert.Equal("+5", fader.ValueText);

        // Clamped at the top of the range: 48 + 5 stays at 50.
        host.Sets.Clear();
        Assert.True(host.View.Faders[2].KeyStep(Key.Up, KeyModifiers.Shift));
        Assert.Equal([(2, 50f)], host.Sets);
        host.Sets.Clear();
        host.View.Faders[2].KeyStep(Key.Up, KeyModifiers.None);
        Assert.Empty(host.Sets);

        Assert.True(fader.KeyStep(Key.Home, KeyModifiers.None));
        Assert.Equal([0], host.Resets);
        Assert.Equal(0, host.View.Bands[0].Gain);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Dragging_a_fader_sets_the_stepped_value_with_a_centre_detent_and_double_click_resets()
    {
        var algorithm = Graphic("Guitar EQ 1");
        var host = Host.Show(algorithm, Defaults(algorithm));
        var fader = host.View.Faders[3];
        var (top, bottom) = fader.Track;

        fader.DragTo(top);
        fader.DragTo(bottom + 30);
        fader.DragTo(top + (bottom - top) * .25 + .1);
        fader.DragTo((top + bottom) / 2 + (bottom - top) * .005);
        Assert.Equal([(3, 50f), (3, -50f), (3, 25f), (3, 0f)], host.Sets);

        fader.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, null!));
        Assert.Equal([3], host.Resets);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Dragging_a_point_on_the_curve_changes_that_band_gain()
    {
        var algorithm = Graphic("Hyper EQ");
        var host = Host.Show(algorithm, Defaults(algorithm));
        var graph = host.View.Graph;
        var point = graph.PointOf(5);
        Assert.Equal(EqCurve.X(1000, graph.Plot.Width) + graph.Plot.X, point.X, 6);

        Assert.True(graph.BeginDrag(point));
        graph.DragTo(new Point(point.X + 40, graph.Plot.Y + graph.Plot.Height * .25));
        graph.EndDrag();
        Assert.Equal([(5, 6f)], host.Sets);
        Assert.Equal(6, host.View.Bands[5].Gain);
        Assert.Equal(1000, host.View.Bands[5].Hz); // a graphic band keeps its frequency

        // Far from every point nothing is grabbed.
        Assert.False(graph.BeginDrag(new Point(graph.Plot.X + 1, graph.Plot.Bottom - 1)));

        graph.Select(5);
        Assert.True(graph.KeyStep(Key.Down, KeyModifiers.Shift));
        Assert.Equal((5, 1f), host.Sets[^1]);
        Assert.True(graph.KeyStep(Key.Home, KeyModifiers.None));
        Assert.Equal([5], host.Resets);
        host.Window.Close();
    }

    // ---------- the parametric EQ view ----------

    [AvaloniaFact]
    public void A_parametric_node_moves_frequency_sideways_gain_up_and_down_and_q_with_the_wheel_or_field()
    {
        var algorithm = Parametric();
        var host = Host.Show(algorithm, Defaults(algorithm));
        var view = host.View;
        Assert.Equal(4, view.Bands.Count);
        Assert.Equal([100, 500, 1000, 5000], view.Bands.Select(b => b.Hz));
        Assert.Empty(view.Faders);
        var graph = view.Graph;
        var plot = graph.Plot;

        var node = graph.PointOf(1);
        Assert.True(graph.BeginDrag(node));
        graph.DragTo(new Point(plot.X + EqCurve.X(2000, plot.Width), plot.Y + EqCurve.Y(-10, 20, plot.Height)));
        graph.EndDrag();
        Assert.Contains((4, 2000f), host.Sets); // Freq 2
        Assert.Contains((6, -10f), host.Sets);  // Gain 2

        // Out of the plot: clamped to the model's ranges.
        host.Sets.Clear();
        Assert.True(graph.BeginDrag(graph.PointOf(1)));
        graph.DragTo(new Point(plot.Right + 400, plot.Y - 400));
        graph.EndDrag();
        Assert.Contains((4, 20000f), host.Sets);
        Assert.Contains((6, 20f), host.Sets);

        host.Sets.Clear();
        graph.Wheel(graph.PointOf(0), 1);
        Assert.Equal([(2, .8f)], host.Sets.Select(s => (s.Slot, MathF.Round(s.Value, 4))));
        host.Sets.Clear();
        var q = view.QField(3)!;
        q.Text = "3.33";
        q.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal([(11, 3.3f)], host.Sets.Select(s => (s.Slot, MathF.Round(s.Value, 4))));
        host.Sets.Clear();
        q.Text = "40";
        q.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal([(11, 10f)], host.Sets);
        Assert.Equal("10", q.Text);

        // Keyboard: arrows on the focused node (frequency left/right, gain up/down), Home resets the band.
        host.Sets.Clear();
        graph.Select(2);
        Assert.True(graph.KeyStep(Key.Up, KeyModifiers.None));
        Assert.True(graph.KeyStep(Key.Right, KeyModifiers.Shift));
        Assert.Equal((9, 1f), host.Sets[0]);
        Assert.Equal(7, host.Sets[1].Slot);
        Assert.Equal(1260f, host.Sets[1].Value); // a third of an octave above 1 kHz, stepped to 1 Hz
        Assert.True(graph.KeyStep(Key.Home, KeyModifiers.None));
        Assert.Equal([7, 8, 9], host.Resets.Order());
        Assert.Equal(1000, view.Bands[2].Hz);
        host.Window.Close();
    }

    // ---------- in the inspector ----------

    static EditorWindow Open()
    {
        MacText.SetLanguage("es", persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    [AvaloniaFact]
    public void An_eq_block_shows_the_eq_view_and_other_blocks_keep_the_knob_cards()
    {
        var window = Open();
        window.SelectModuleForTest(EqModule);
        Workspace(window).ModelSelector!.SelectedItem = Graphic("Guitar EQ 1");
        window.UpdateLayout();
        var workspace = Workspace(window);
        Assert.Equal(EqModule, workspace.SelectedModule);
        var view = workspace.GetVisualDescendants().OfType<EqView>().Single();
        Assert.Equal(UiTheme.Category[EqModule], view.Graph.CurveBrush);
        Assert.DoesNotContain(workspace.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("param-card"));
        Assert.IsType<EqFader>(workspace.ParameterControlForTest(0));
        Assert.Contains("Bandas: arrastra el punto o el fader · flechas, ⇧ para más · doble clic o Inicio: valor inicial",
            workspace.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));

        window.SelectModuleForTest(3);
        window.UpdateLayout();
        workspace = Workspace(window);
        Assert.Empty(workspace.GetVisualDescendants().OfType<EqView>());
        Assert.Equal(3, workspace.SelectedModule);
        Assert.Contains(workspace.GetVisualDescendants().OfType<Control>(), c => c.Classes.Contains("param-card"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_fader_edit_goes_through_the_parameter_path_with_undo_and_the_unsaved_chip()
    {
        var window = Open();
        window.SelectModuleForTest(EqModule);
        Workspace(window).ModelSelector!.SelectedItem = Graphic("Guitar EQ 1");
        window.UpdateLayout();
        float before = window.CurrentDocument!.GetEffect(EqModule).Parameters[1];

        var fader = Assert.IsType<EqFader>(Workspace(window).ParameterControlForTest(1));
        fader.KeyStep(Key.Up, KeyModifiers.None);
        window.UpdateLayout();

        Assert.Equal(before + 1, window.CurrentDocument!.GetEffect(EqModule).Parameters[1]);
        Assert.Equal("Sin guardar", window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SaveChip").Text);
        Assert.Equal(EqCurve.Signed(before + 1), Assert.IsType<EqFader>(Workspace(window).ParameterControlForTest(1)).ValueText);
        Assert.True(window.UndoLastChange());
        Assert.Equal(before, window.CurrentDocument!.GetEffect(EqModule).Parameters[1]);
        window.Close();
    }
}
