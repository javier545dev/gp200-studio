using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-global-eq-graph.md T1 (S1-S3): Ajustes → EQ global uses the EQ graph, over a fake settings host (never MIDI).</summary>
[Collection("UiLanguage")]
public sealed class GlobalEqTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    const int GlobalEqRow = 3;
    // Q as the pedal reports it: the float just under 0.7.
    static readonly float AlmostSevenTenths = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(0.7f) - 1);

    /// <summary>Fake pedal state: EQ on, master volume 70, Low Cut off (19), High Cut off (20001) and four known bands.</summary>
    static DeviceSettings State(float lowCut = 19, float highCut = 20001)
    {
        var eq = new byte[124];
        void Put(int selector, float value) => BinaryPrimitives.WriteSingleLittleEndian(eq.AsSpan(selector * 4), value);
        Put(1, lowCut);
        (float Hz, float Q, float Gain)[] bands = [(100, .7f, 0), (500, 1.5f, 3), (1000, AlmostSevenTenths, -4), (5000, 2, 0)];
        for (int i = 0; i < 4; i++)
        {
            Put(8 + i * 4, bands[i].Hz);
            Put(9 + i * 4, bands[i].Q);
            Put(10 + i * 4, bands[i].Gain);
        }
        Put(28, highCut);
        Put(30, 70);
        var baseState = SettingsAreaTests.Settings();
        var records = baseState.Records.Select(r =>
        {
            if (r.Type == 0x1004) return new WireRecord(0x1004, eq);
            if (r.Type != 0x1007) return r;
            var globals = (byte[])r.Value.Clone();
            BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(DeviceSettings.Globals.Single(g => g.Selector == 30).Offset), 1);
            return new WireRecord(0x1007, globals);
        }).ToList();
        return new DeviceSettings(records);
    }

    sealed class Host(DeviceSettings state) : ISettingsHost
    {
        public bool Connected => true;
        public bool Busy => false;
        public bool ConfirmAnswer { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public List<DeviceSettingChange> Applied { get; } = [];
        public Task<DeviceSettings> ReadAsync() => Task.FromResult(state);
        // Like the pedal: the write is kept and the next read gives it back.
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change)
        {
            Applied.Add(change);
            var eq = (byte[])state.Get(0x1004).Clone();
            change.Record.Value.AsSpan(4, 4).CopyTo(eq.AsSpan(change.Record.Value[0] * 4));
            state = new DeviceSettings(state.Records.Select(r => r.Type == 0x1004 ? new WireRecord(0x1004, eq) : r).ToList());
            return Task.FromResult(state);
        }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public void SetLanguage(string language) => MacText.SetLanguage(language, persist: false);
    }

    static async Task<(SettingsAreaWindow Area, Window Window, Host Host)> Open(DeviceSettings? state = null, string language = "es", bool confirm = true)
    {
        MacText.SetLanguage(language, persist: false);
        var host = new Host(state ?? State()) { ConfirmAnswer = confirm };
        var area = new SettingsAreaWindow(host, null, null);
        var window = area.Show();
        await area.Idle();
        SettingsAreaTests.Named<ListBox>(area, "SettingsNav").SelectedIndex = GlobalEqRow;
        window.UpdateLayout();
        return (area, window, host);
    }

    static EqGraphView Graph(Control area) => SettingsAreaTests.Named<EqGraphView>(area, "GlobalEqGraph");
    static TextBox Field(Control area, int selector) => SettingsAreaTests.Named<TextBox>(area, $"Eq{selector}");
    static string Status(Control area) => SettingsAreaTests.Named<TextBlock>(area, "SettingsStatus").Text ?? "";
    static void Same(DeviceSettingChange expected, DeviceSettingChange actual)
    {
        Assert.Equal(expected.Record.Type, actual.Record.Type);
        Assert.Equal(expected.Record.Value, actual.Record.Value);
    }

    // ---------- S1: the graph and its bands ----------

    [AvaloniaFact]
    public async Task The_page_shows_the_eq_graph_with_the_four_bands_of_the_pedal()
    {
        var (area, window, _) = await Open();
        var graph = Graph(area);
        Assert.True(graph.Parametric);
        Assert.Equal(20, graph.Range);
        (double Hz, double Gain, double Q)[] expected = [(100, 0, (double).7f), (500, 3, 1.5), (1000, -4, AlmostSevenTenths), (5000, 0, 2)];
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(expected[i].Hz, graph.Band(i).Hz);
            Assert.Equal(expected[i].Gain, graph.Band(i).Gain);
            Assert.Equal(expected[i].Q, graph.Band(i).Q);
            // Each band is a node inside the plot.
            Assert.True(graph.Plot.Contains(graph.PointOf(i)), $"band {i + 1} point {graph.PointOf(i)} outside {graph.Plot}");
        }
        Assert.True(graph.Bounds.Width > 300 && graph.Bounds.Height >= 150);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Band(4));
        window.Close();
    }

    [AvaloniaFact]
    public async Task On_off_and_master_volume_rows_stay_on_the_page()
    {
        var (area, window, host) = await Open();
        var onOff = SettingsAreaTests.Named<ComboBox>(area, "Global30");
        Assert.Equal(1, onOff.SelectedIndex);
        Assert.Equal("70", Field(area, 30).Text);
        Assert.Contains(SettingsAreaTests.Controls(area).OfType<TextBlock>(), t => t.Text == "Volumen maestro");
        SettingsAreaTests.Commit(Field(area, 30), "55");
        await area.Idle();
        Assert.Single(host.Applied);
        Same(DeviceSettings.SetEq(30, 55), host.Applied[0]);
        window.Close();
    }

    // ---------- S2: fields, drags, Q ----------

    [AvaloniaFact]
    public async Task Editing_a_band_field_writes_exactly_that_setting_once_after_confirmation()
    {
        var (area, window, host) = await Open();
        Assert.Equal("500", Field(area, 12).Text);
        Assert.Equal("3", Field(area, 14).Text);
        SettingsAreaTests.Commit(Field(area, 14), "5.5");
        await area.Idle();
        Assert.Single(host.Confirmations);
        Assert.Single(host.Applied);
        Same(DeviceSettings.SetEq(14, 5.5f), host.Applied[0]);

        // The same text again, or text that equals what is shown, never writes.
        host.Applied.Clear();
        SettingsAreaTests.Commit(Field(area, 12), "500");
        await area.Idle();
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_field_outside_its_range_is_rejected_and_nothing_is_sent()
    {
        var (area, window, host) = await Open();
        SettingsAreaTests.Commit(Field(area, 14), "25");
        await area.Idle();
        Assert.Equal("Introduce un valor entre -20 y 20.", Status(area));
        SettingsAreaTests.Commit(Field(area, 9), "0.05");
        await area.Idle();
        Assert.Equal("Introduce un valor entre 0.1 y 10.", Status(area));
        SettingsAreaTests.Commit(Field(area, 8), "abc");
        await area.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dragging_a_node_writes_nothing_until_release_and_then_only_what_changed()
    {
        var (area, window, host) = await Open();
        var graph = Graph(area);
        var plot = graph.Plot;
        Assert.True(graph.BeginDrag(graph.PointOf(1)));
        foreach (double gain in new[] { 5, 8, 10 })
        {
            graph.DragTo(new Point(graph.PointOf(1).X, plot.Y + EqCurve.Y(gain, graph.Range, plot.Height)));
            await Task.Yield();
            await area.Idle();
        }
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal(10, graph.Band(1).Gain, 1);

        graph.EndDrag();
        await area.Idle();
        // Vertical drag: only band 2's gain; frequency is unchanged and is not written.
        Assert.Single(host.Confirmations);
        Assert.Single(host.Applied);
        Same(DeviceSettings.SetEq(14, 10f), host.Applied[0]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dragging_sideways_and_up_writes_frequency_and_gain_once_each_with_one_confirmation()
    {
        var (area, window, host) = await Open();
        var graph = Graph(area);
        var plot = graph.Plot;
        Assert.True(graph.BeginDrag(graph.PointOf(3)));
        graph.DragTo(new Point(plot.X + EqCurve.X(2000, plot.Width), plot.Y + EqCurve.Y(6, graph.Range, plot.Height)));
        graph.DragTo(new Point(plot.X + EqCurve.X(2400, plot.Width), plot.Y + EqCurve.Y(-7.5, graph.Range, plot.Height)));
        Assert.Empty(host.Applied);
        graph.EndDrag();
        await area.Idle();
        Assert.Single(host.Confirmations);
        Assert.Equal(2, host.Applied.Count);
        Assert.Equal([20, 22], host.Applied.Select(c => (int)c.Record.Value[0]).OrderBy(x => x));
        Assert.Equal(2400f, BinaryPrimitives.ReadSingleLittleEndian(host.Applied.Single(c => c.Record.Value[0] == 20).Record.Value.AsSpan(4)), 1);
        Assert.Equal(-7.5f, BinaryPrimitives.ReadSingleLittleEndian(host.Applied.Single(c => c.Record.Value[0] == 22).Record.Value.AsSpan(4)), 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Q_is_shown_rounded_and_the_wheel_steps_it()
    {
        var (area, window, host) = await Open();
        Assert.Equal("0.70", Field(area, 9).Text); // 0.7f
        Assert.Equal("0.70", Field(area, 17).Text); // 0.69999998f is not shown as 0.69999998
        Assert.Equal("1.50", Field(area, 13).Text);
        Assert.Equal("2.00", Field(area, 21).Text);

        SettingsAreaTests.Commit(Field(area, 21), "2.5");
        await area.Idle();
        Assert.Single(host.Applied);
        Same(DeviceSettings.SetEq(21, 2.5f), host.Applied[0]);
        window.Close();
    }

    // ---------- Low Cut / High Cut ----------

    [AvaloniaFact]
    public async Task The_cut_fields_keep_the_off_edges_and_drive_the_slopes()
    {
        var (area, window, host) = await Open();
        Assert.Equal("19", Field(area, 1).Text);
        Assert.Equal("20001", Field(area, 28).Text);
        Assert.Null(Graph(area).LowCut);
        Assert.Null(Graph(area).HighCut);

        SettingsAreaTests.Commit(Field(area, 1), "80");
        await area.Idle();
        SettingsAreaTests.Commit(Field(area, 28), "8000");
        await area.Idle();
        Assert.Equal(2, host.Applied.Count);
        Same(DeviceSettings.SetEq(1, 80), host.Applied[0]);
        Same(DeviceSettings.SetEq(28, 8000), host.Applied[1]);

        // Below the edge / above the other edge: rejected, nothing sent.
        host.Applied.Clear();
        SettingsAreaTests.Commit(Field(area, 1), "18");
        await area.Idle();
        Assert.Equal("Introduce un valor entre 19 y 20000.", Status(area));
        SettingsAreaTests.Commit(Field(area, 28), "20002");
        await area.Idle();
        Assert.Equal("Introduce un valor entre 20 y 20001.", Status(area));
        Assert.Empty(host.Applied);

        // The edges themselves are valid values: Low Cut 19 and High Cut 20001 switch the cuts off.
        SettingsAreaTests.Commit(Field(area, 1), "19");
        await area.Idle();
        Same(DeviceSettings.SetEq(1, 19), host.Applied[^1]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_pedal_with_both_cuts_on_draws_them_and_labels_them_active()
    {
        var (area, window, _) = await Open(State(lowCut: 80, highCut: 8000));
        Assert.Equal("80", Field(area, 1).Text);
        Assert.Equal("8000", Field(area, 28).Text);
        Assert.Equal(80, Graph(area).LowCut);
        Assert.Equal(8000, Graph(area).HighCut);
        window.Close();
    }

    // ---------- S2: keys, wheel, reset, cancel; the cut slopes ----------

    static GlobalEqView View(Control area) => SettingsAreaTests.Named<GlobalEqView>(area, "GlobalEq");

    [AvaloniaFact]
    public async Task Arrow_keys_and_the_wheel_stage_their_change_and_write_it_once_when_flushed()
    {
        var (area, window, host) = await Open();
        var graph = Graph(area);
        graph.Select(1);
        Assert.True(graph.KeyStep(Key.Up, KeyModifiers.None));
        Assert.True(graph.KeyStep(Key.Up, KeyModifiers.None));
        Assert.True(graph.Wheel(graph.PointOf(0), 1));
        await area.Idle();
        Assert.Empty(host.Applied);
        Assert.Equal([9, 14], View(area).Staged.Keys);

        View(area).Flush();
        await area.Idle();
        Assert.Single(host.Confirmations);
        Assert.Equal(2, host.Applied.Count);
        Same(DeviceSettings.SetEq(9, .8f), host.Applied[0]);
        Same(DeviceSettings.SetEq(14, 3.2f), host.Applied[1]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Home_or_double_click_puts_the_band_back_to_its_defaults_in_one_confirmation()
    {
        var (area, window, host) = await Open();
        var graph = Graph(area);
        graph.Select(1);
        Assert.True(graph.KeyStep(Key.Home, KeyModifiers.None));
        await area.Idle();
        Assert.Single(host.Confirmations);
        // Band 2 is 500 Hz, +3 dB, Q 1.5: only gain and Q leave their defaults (500 Hz, 0 dB, Q 0.7).
        Assert.Equal(2, host.Applied.Count);
        Same(DeviceSettings.SetEq(13, .7f), host.Applied[0]);
        Same(DeviceSettings.SetEq(14, 0f), host.Applied[1]);

        // A band already at its defaults has nothing to write.
        host.Applied.Clear();
        host.Confirmations.Clear();
        graph.RequestReset(0);
        await area.Idle();
        Assert.Empty(host.Applied);
        Assert.Empty(host.Confirmations);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_drag_that_ends_where_it_started_writes_nothing()
    {
        var (area, window, host) = await Open();
        var graph = Graph(area);
        var start = graph.PointOf(1);
        Assert.True(graph.BeginDrag(start));
        graph.DragTo(new Point(start.X + 60, start.Y - 40));
        Assert.NotEqual(500, graph.Band(1).Hz);
        graph.DragTo(start);
        graph.EndDrag();
        await area.Idle();
        Assert.Equal(500, graph.Band(1).Hz);
        Assert.Equal(3, graph.Band(1).Gain, 1);
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declining_the_confirmation_sends_nothing_and_the_page_shows_the_pedal_values_again()
    {
        var (area, window, host) = await Open(confirm: false);
        SettingsAreaTests.Commit(Field(area, 14), "9");
        await area.Idle();
        Assert.Single(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Cambio cancelado; no se envió nada.", Status(area));
        Assert.Equal("3", Field(area, 14).Text);
        Assert.Equal(3, Graph(area).Band(1).Gain);
        window.Close();
    }

    [Fact]
    public void The_cuts_are_slopes_that_leave_the_pass_band_alone_and_the_edges_mean_off()
    {
        Assert.False(EqCurve.LowCutOn(19));
        Assert.True(EqCurve.LowCutOn(20));
        Assert.True(EqCurve.HighCutOn(20000));
        Assert.False(EqCurve.HighCutOn(20001));
        // -3 dB at the cut, about -12 dB an octave beyond it, flat far inside the pass band.
        Assert.Equal(-3.01, EqCurve.CutDb(100, 100, false), 2);
        Assert.Equal(-12.3, EqCurve.CutDb(50, 100, false), 1);
        Assert.Equal(-12.3, EqCurve.CutDb(16000, 8000, true), 1);
        Assert.True(EqCurve.CutDb(2000, 100, false) > -.01);
        Assert.True(EqCurve.CutDb(200, 8000, true) > -.01);
        // The low cut falls towards the low end and the high cut towards the high end, never the other way round.
        Assert.True(EqCurve.CutDb(25, 100, false) < EqCurve.CutDb(50, 100, false));
        Assert.True(EqCurve.CutDb(16000, 8000, true) < EqCurve.CutDb(10000, 8000, true));
    }

    // ---------- S3: language ----------

    [AvaloniaFact]
    public async Task The_page_strings_follow_the_language()
    {
        var (area, window, _) = await Open(language: "en");
        var texts = SettingsAreaTests.Controls(area).OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Master volume", texts);
        Assert.Contains("BAND 1", texts);
        Assert.DoesNotContain("Volumen maestro", texts);
        Assert.Equal("EQ curve", Avalonia.Automation.AutomationProperties.GetName(Graph(area)));
        window.Close();

        var (spanish, spanishWindow, _) = await Open();
        var es = SettingsAreaTests.Controls(spanish).OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("BANDA 1", es);
        Assert.Contains("Volumen maestro", es);
        Assert.Equal("Curva del ecualizador", Avalonia.Automation.AutomationProperties.GetName(Graph(spanish)));
        spanishWindow.Close();
    }
}
