using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T3 (S1-S4): the drum grid area through a fake device host.</summary>
[Collection("UiLanguage")]
public sealed class DrumAreaTests
{
    const int Slot = 3;

    sealed class Host : IDrumHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public bool ConfirmAnswer { get; set; } = true;
        public bool BankConfirmAnswer { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public List<string> Calls { get; } = [];
        public Exception? FailWrite { get; set; }
        public byte[]? Written { get; private set; }
        public byte[][]? Saved { get; private set; }
        public bool SupportsBank => true;
        public bool HasBank { get; private set; }
        uint revision = 1;

        DrumLiveState Snapshot(int slot) => new(slot, revision, false, DrumAreaWindow.FactoryPattern(slot));
        public Task<bool> ConfirmAsync(Window owner, string message)
        {
            Confirmations.Add(message);
            return Task.FromResult(message.StartsWith("¿Guardar el banco", StringComparison.Ordinal) || message.StartsWith("Save the bank", StringComparison.Ordinal) ? BankConfirmAnswer : ConfirmAnswer);
        }
        public Task<DrumLiveState> ConnectAsync() { Calls.Add("connect"); return Task.FromResult(Snapshot(Slot)); }
        public Task<byte[][]> ReadBankAsync(int[] lengths, Action<string> progress)
        {
            Calls.Add("readbank");
            HasBank = true;
            return Task.FromResult(Enumerable.Range(0, 100).Select(DrumAreaWindow.FactoryPattern).ToArray());
        }
        public Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot) { Calls.Add($"select {slot}"); return Task.FromResult((Snapshot(slot), 120)); }
        public Task<int> ReadTempoAsync() { Calls.Add("readtempo"); return Task.FromResult(120); }
        public Task<int> SetTempoAsync(int bpm) { Calls.Add($"tempo {bpm}"); return Task.FromResult(bpm); }
        public Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern)
        {
            if (FailWrite is not null) throw FailWrite;
            Calls.Add($"write {before.Slot}");
            Written = pattern;
            return Task.FromResult(before with { Revision = ++revision, Bytes = pattern });
        }
        public Task<bool> PlayAsync(DrumLiveState before, bool on) { Calls.Add($"play {on}"); return Task.FromResult(on); }
        public async Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, Task<bool>> confirm, Action<string> progress)
        {
            Calls.Add("bank?");
            if (!await confirm(1)) return false;
            Calls.Add("commit");
            Saved = patterns;
            return true;
        }
        public bool Differs(int slot, byte[] pattern) => !pattern.SequenceEqual(DrumAreaWindow.FactoryPattern(slot));
        public void RequireLengthSupport(bool changed) { }
    }

    static T Find<T>(DrumAreaWindow window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static string? Label(Button button) => button.Content as string ?? (button.Content as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text;

    static IEnumerable<string?> StatusTexts(Control window) =>
        window.GetLogicalDescendants().OfType<Grid>().Single(g => g.Name == "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text);

    static string Status(DrumAreaWindow window) => Find<TextBlock>(window, "DrumStatus").Text ?? "";

    static readonly string[] WriteCalls = ["write", "select", "tempo ", "play", "commit"];
    static bool Wrote(Host host) => host.Calls.Any(c => WriteCalls.Any(c.StartsWith));

    static async Task<(DrumAreaWindow Window, Host Host)> Open(Action<Host>? setup = null)
    {
        var host = new Host();
        setup?.Invoke(host);
        var window = new DrumAreaWindow(host);
        await window.Idle();
        return (window, host);
    }

    static IReadOnlyList<(int Tick, int Voice, int Value)> ActiveHits(DrumAreaWindow window) => DrumAreaWindow.Hits(window.ActiveBytes!);

    /// <summary>First empty cell of the first voice row in the active pattern.</summary>
    static (int Column, int Tick) EmptyCell(DrumAreaWindow window)
    {
        var hits = ActiveHits(window);
        for (int col = 0; ; col++)
            if (!hits.Any(h => h.Voice == DrumAreaWindow.Voices[0] && h.Tick / 30 == col))
                return (col, col * 30);
    }

    [AvaloniaFact]
    public async Task Opens_with_the_grid_controls_and_reads_the_active_pattern()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open();
        var patterns = Find<ComboBox>(window, "DrumPatterns");
        Assert.Equal(100, patterns.ItemCount);
        Assert.Equal(Slot, patterns.SelectedIndex);
        foreach (var name in new[] { "DrumPlay", "DrumStop", "DrumSave", "DrumSetLength", "DrumTempoDown", "DrumTempoUp", "DrumApply", "DrumDeleteHit" })
            Assert.NotNull(Find<Button>(window, name));
        Assert.Equal("120", Find<TextBox>(window, "DrumTempo").Text);
        Assert.Equal(9, Enumerable.Range(0, 9).Count(row => window.GetLogicalDescendants().OfType<Button>().Any(b => b.Name == $"DrumCell_{row}_0")));
        Assert.Contains(StatusTexts(window), t => t?.Contains("ticks") == true);
        Assert.False(Find<Button>(window, "DrumSave").IsEnabled);
        Assert.Equal(["connect", "readbank", "connect", "readtempo"], host.Calls);
        Assert.Equal("GP-200 · Al día", Status(window));
    }

    [AvaloniaFact]
    public async Task Refuses_without_a_connection_and_leaves_the_pedal_untouched()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.Connected = false);
        Assert.Equal("GP-200 desconectada. Conéctala en la ventana principal para editar ritmos.", Status(window));
        Find<ComboBox>(window, "DrumPatterns").SelectedIndex = 7;
        Click(Find<Button>(window, "DrumSave"));
        await window.Idle();
        Assert.Empty(host.Calls);
        Assert.Empty(host.Confirmations);
        Assert.Equal("GP-200 desconectada. Conéctala en la ventana principal para editar ritmos.", Status(window));
    }

    [AvaloniaFact]
    public async Task Refuses_to_send_while_a_live_edit_is_running()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open();
        var hits = ActiveHits(window).Count;
        host.Busy = true;
        // The grid edits the local draft; only Escuchar needs the pedal.
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.False(Wrote(host));
        Assert.Equal(hits + 1, ActiveHits(window).Count);
        Assert.Equal("Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo.", Status(window));
    }

    [AvaloniaFact]
    public async Task Declined_live_confirmation_sends_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.ConfirmAnswer = false);
        var hits = ActiveHits(window).Count;
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        Assert.Empty(host.Confirmations); // editing the draft asks nothing
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.Single(host.Confirmations);
        Assert.False(Wrote(host));
        Assert.Equal(hits + 1, ActiveHits(window).Count);
        Assert.Equal("Cancelado: no se envió nada a la GP-200.", Status(window));
    }

    [AvaloniaFact]
    public async Task Declined_bank_confirmation_does_not_commit()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.BankConfirmAnswer = false);
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        await window.Idle();
        Assert.True(Find<Button>(window, "DrumSave").IsEnabled);
        Click(Find<Button>(window, "DrumSave"));
        await window.Idle();
        Assert.Contains("bank?", host.Calls);
        Assert.DoesNotContain("commit", host.Calls);
        Assert.Equal("¿Guardar el banco de forma permanente en la GP-200? Patrones modificados: 1. No apagues la GP-200.", host.Confirmations[^1]);
        Assert.Equal("GP-200 · Patrones sin guardar: 1", Status(window));
    }

    [AvaloniaFact]
    public async Task Confirmed_edits_send_the_exact_pattern_tempo_and_bank()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open();
        var before = ActiveHits(window);
        var (column, tick) = EmptyCell(window);

        Click(Find<Button>(window, $"DrumCell_0_{column}"));
        await window.Idle();
        Assert.False(Wrote(host)); // the grid alone sends nothing
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.Contains($"write {Slot}", host.Calls);
        Assert.Equal(before.Append((tick, DrumAreaWindow.Voices[0], 100)).OrderBy(h => h).ToList(), DrumAreaWindow.Hits(host.Written!).OrderBy(h => h).ToList());
        var expected = window.ActiveBytes!;
        Assert.Equal(expected, host.Written);
        Assert.EndsWith(" *", window.Title);
        Click(Find<Button>(window, "DrumStop")); // the bank cannot be saved while the drums play
        await window.Idle();
        Assert.Equal("GP-200 · Patrones sin guardar: 1", Status(window));

        Click(Find<Button>(window, "DrumTempoUp"));
        await window.Idle();
        Assert.Contains("tempo 121", host.Calls);
        Assert.Equal("121", Find<TextBox>(window, "DrumTempo").Text);

        Click(Find<Button>(window, "DrumSave"));
        await window.Idle();
        Assert.Contains("commit", host.Calls);
        Assert.Equal(expected, host.Saved![Slot]);
        Assert.Equal("GP-200 · Banco guardado y verificado", Status(window));
        Assert.Single(host.Confirmations, c => c.StartsWith("Las ediciones del editor de ritmos", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_failed_write_is_shown_in_the_window()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.FailWrite = new IOException("Edición rechazada. Vuelve a leer la GP-200."));
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.Equal("Edición rechazada. Vuelve a leer la GP-200. Elige un patrón para reconectar.", Status(window));
        Assert.Null(window.ActiveBytes);
    }

    [AvaloniaFact]
    public async Task Invalid_tempo_and_hit_values_are_rejected_without_writing()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open();
        var tempo = Find<TextBox>(window, "DrumTempo");
        tempo.Text = "300";
        Click(Find<Button>(window, "DrumTempoUp"));
        await window.Idle();
        Assert.Equal("Introduce un tempo de 40 a 250 BPM.", Status(window));
        Assert.Equal("120", tempo.Text);

        int duration = window.ActiveDuration;
        window.EditHit(0);
        Find<TextBox>(window, "DrumTick").Text = duration.ToString();
        Click(Find<Button>(window, "DrumApply"));
        await window.Idle();
        Assert.Equal($"Tick: 0–{duration - 1}   ·   Valor: 0–127", Status(window));

        Find<TextBox>(window, "DrumTick").Text = "0";
        Find<TextBox>(window, "DrumValue").Text = "128";
        Click(Find<Button>(window, "DrumApply"));
        await window.Idle();
        Assert.Equal($"Tick: 0–{duration - 1}   ·   Valor: 0–127", Status(window));
        Assert.False(Wrote(host));
        Assert.Empty(host.Confirmations);
    }

    [AvaloniaFact]
    public async Task Uses_the_area_window_look_with_status_bar_primary_save_and_danger_delete()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaView>(window);
        var bar = window.GetLogicalDescendants().OfType<Grid>().Single(g => g.Name == "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "DrumStatus");
        // Save bank is plain until there are unsaved edits (then amber); Delete hit is plain small editing (D8).
        Assert.DoesNotContain("primary", Find<Button>(window, "DrumSave").Classes);
        Assert.Contains("small", Find<Button>(window, "DrumDeleteHit").Classes);
        Assert.DoesNotContain("danger", Find<Button>(window, "DrumDeleteHit").Classes);
        Assert.False(Find<StackPanel>(window, "DrumEmpty").IsVisible);
        // Offline, the empty grid is the kit's empty state (D9).
        var (offline, _) = await Open(h => h.Connected = false);
        var empty = Find<StackPanel>(offline, "DrumEmpty");
        Assert.True(empty.IsVisible);
        Assert.Equal(["Sin ritmo cargado", "Conecta la GP-200 y elige un ritmo."], empty.Children.OfType<TextBlock>().Select(t => t.Text));
    }

    [AvaloniaFact]
    public async Task Drums_is_a_tool_strip_a_full_grid_and_a_hit_strip()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, _) = await Open();
        window.Show();
        // Header (D3, D4): short title, icon, subtitle; Play/Stop with icons and Save bank as header buttons.
        Assert.Equal("Batería", Find<TextBlock>(window, "AreaTitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Equal("100 ritmos · «Guardar» los graba en la pedalera", Find<TextBlock>(window, "AreaSubtitle").Text);
        var header = Find<Grid>(window, "AreaHeader");
        foreach (var name in new[] { "DrumListen", "DrumRevert", "DrumPlay", "DrumStop", "DrumSave" })
            Assert.Contains(header.GetLogicalDescendants().OfType<Button>(), b => b.Name == name);
        foreach (var name in new[] { "DrumPlay", "DrumStop" })
            Assert.Equal(14, Assert.Single(Find<Button>(window, name).GetLogicalDescendants().OfType<Viewbox>()).Width);
        Assert.Equal((1000, 680), (window.DesignWidth, window.DesignHeight));
        // D2: tool strip (46, padding 16,0, bottom line) with caps, selects, separators, small Set length and stepper.
        var tools = Find<Border>(window, "DrumToolStrip");
        Assert.Equal((46.0, new Thickness(16, 0), new Thickness(0, 0, 0, 1)), (tools.Height, tools.Padding, tools.BorderThickness));
        var caps = tools.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.FontSize == 10.5).Select(t => t.Text);
        Assert.Equal(["RITMO", "DURACIÓN", "TEMPO"], caps);
        Assert.Equal((240.0, 84.0, 72.0), (Find<ComboBox>(window, "DrumPatterns").Width, Find<ComboBox>(window, "DrumMeter").Width, Find<ComboBox>(window, "DrumBars").Width));
        Assert.Equal(2, tools.GetLogicalDescendants().OfType<Border>().Count(b => b.Width == 1 && b.Height == 22 && b.Background == UiTheme.Line));
        Assert.Contains("small", Find<Button>(window, "DrumSetLength").Classes);
        var preview = Find<TextBlock>(window, "DrumLengthPreview");
        Assert.Equal((11.5, UiTheme.Text2), (preview.FontSize, preview.Foreground));
        // D7: the kit stepper.
        Assert.Equal(56, Find<TextBox>(window, "DrumTempo").Width);
        Assert.Equal((30.0, 30.0), (Find<Button>(window, "DrumTempoDown").Width, Find<Button>(window, "DrumTempoUp").Height));
        Assert.Contains("BPM", tools.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        // Grid on bg, padding 16, no frame and no GRID label (D11: the info goes to the status bar).
        var grid = Find<Border>(window, "DrumGrid");
        Assert.Equal((UiTheme.Bg, new Thickness(16), new Thickness(0)), (grid.Background, grid.Padding, grid.BorderThickness));
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "REJILLA");
        // Hit strip (46, top line): only the cap and the hint until a hit is selected.
        var hits = Find<Border>(window, "DrumHitStrip");
        Assert.Equal((46.0, new Thickness(16, 0), new Thickness(0, 1, 0, 0)), (hits.Height, hits.Padding, hits.BorderThickness));
        Assert.Contains("GOLPE SELECCIONADO", hits.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        var hint = hits.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == "Clic para añadir o quitar un golpe. Clic derecho para editar uno.");
        Assert.True(hint.IsEffectivelyVisible);
        Assert.False(Find<ComboBox>(window, "DrumVoice").IsEffectivelyVisible);
        window.EditHit(0);
        Assert.True(Find<ComboBox>(window, "DrumVoice").IsEffectivelyVisible);
        Assert.False(hint.IsEffectivelyVisible);
        Assert.Equal((140.0, 70.0, 56.0), (Find<ComboBox>(window, "DrumVoice").Width, Find<TextBox>(window, "DrumTick").Width, Find<TextBox>(window, "DrumValue").Width));
        Assert.Contains("small", Find<Button>(window, "DrumApply").Classes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Save_bank_turns_amber_only_with_unsaved_edits()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, _) = await Open();
        Assert.DoesNotContain("primary", Find<Button>(window, "DrumSave").Classes);
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        await window.Idle();
        Assert.Contains("primary", Find<Button>(window, "DrumSave").Classes);
    }

    [AvaloniaFact]
    public async Task Offline_the_rhythm_select_is_disabled_and_the_status_is_not_an_error()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, _) = await Open(h => h.Connected = false);
        var patterns = Find<ComboBox>(window, "DrumPatterns");
        Assert.False(patterns.IsEnabled);
        Assert.Equal(-1, patterns.SelectedIndex);
        Assert.Equal("Conecta la GP-200", patterns.PlaceholderText);
        Assert.Equal(UiTheme.Text2, Find<TextBlock>(window, "DrumStatus").Foreground);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        MacText.SetLanguage("en", persist: false);
        try { Assert.Equal("GP-200 disconnected. Connect it in the main window to edit rhythms.", MacText.T("GP-200 desconectada. Conéctala en la ventana principal para editar ritmos.")); }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [AvaloniaFact]
    public async Task Grid_cells_follow_the_review_measures_and_colours()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, _) = await Open();
        var cells = window.GetLogicalDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("DrumCell_", StringComparison.Ordinal) == true).ToList();
        Assert.All(cells, c => Assert.Equal((22.0, 22.0, 4.0, new Thickness(1)), (c.Width, c.Height, c.CornerRadius.TopLeft, c.Margin)));
        var empty = Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}");
        Assert.Equal((UiTheme.Surface1, UiTheme.Line), (empty.Background, empty.BorderBrush));
        var hit = cells.First(c => c.Content is "●");
        Assert.Equal((UiTheme.Surface3, UiTheme.Text2, UiTheme.Text), (hit.Background, hit.BorderBrush, hit.Foreground));
        Assert.DoesNotContain(cells, c => c.Background == UiTheme.AccentBg || c.Foreground == UiTheme.Accent);
        window.EditHit(0);
        var chosen = window.GetLogicalDescendants().OfType<Button>().Single(c => c.Name?.StartsWith("DrumCell_", StringComparison.Ordinal) == true && c.Background == UiTheme.Accent);
        Assert.Equal(UiTheme.AccentInk, chosen.Foreground);
        // Row labels 11.5 tx2; column headers 10.5, bar numbers tx2 and the rest tx3; bar starts get a 1 px line2 rule.
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "E-Kick" && t.FontSize == 11.5 && t.Foreground == UiTheme.Text2);
        var head = window.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Text is "1.1" or "1.2").ToList();
        Assert.All(head, t => Assert.Equal(10.5, t.FontSize));
        Assert.Equal(UiTheme.Text2, head.Single(t => t.Text == "1.1").Foreground);
        Assert.Equal(UiTheme.Text3, head.Single(t => t.Text == "1.2").Foreground);
        Assert.Contains(window.GetLogicalDescendants().OfType<Border>(), b => b.Width == 1 && b.Background == UiTheme.Line2);
    }

    [AvaloniaFact]
    public async Task Text_follows_the_language()
    {
        MacText.SetLanguage("en", persist: false);
        try
        {
            var (window, _) = await Open();
            Assert.Equal("Drum grid · GP-200", window.Title);
            Assert.Equal("Play", Label(Find<Button>(window, "DrumPlay")));
            Assert.Equal("Save", Find<Button>(window, "DrumSave").Content);
            Assert.Equal("Listen", Label(Find<Button>(window, "DrumListen")));
            Assert.Equal("Revert", Label(Find<Button>(window, "DrumRevert")));
            Assert.Equal("GP-200 · Up to date", Status(window));
        }
        finally { MacText.SetLanguage("es", persist: false); }
        var (spanish, _) = await Open();
        Assert.Equal("Editor de ritmos · GP-200", spanish.Title);
        Assert.Equal("Reproducir", Label(Find<Button>(spanish, "DrumPlay")));
        Assert.Equal("Guardar", Find<Button>(spanish, "DrumSave").Content);
        Assert.Equal("Escuchar", Label(Find<Button>(spanish, "DrumListen")));
        Assert.Equal("Revertir", Label(Find<Button>(spanish, "DrumRevert")));
    }

    // S3: the drum view asks before leaving with an edited bank, with the text the window used when closing.
    [AvaloniaFact]
    public async Task Leaving_the_drum_view_with_unsaved_patterns_asks_first()
    {
        MacText.SetLanguage("es", persist: false);
        const string Question = "¿Cerrar sin guardar el banco en la GP-200? El patrón activo seguirá en RAM hasta cambiar de ritmo.";
        var (drum, host) = await Open();
        var editor = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        editor.AreaFactoryForTest = _ => drum;
        editor.Show();
        Assert.True(await editor.NavigateAsync("DrumGridWindow"));
        Assert.True(await editor.NavigateAsync(null)); // nothing edited: no question
        Assert.DoesNotContain(Question, host.Confirmations);

        Assert.True(await editor.NavigateAsync("DrumGridWindow"));
        var (column, _) = EmptyCell(drum);
        Click(Find<Button>(drum, $"DrumCell_0_{column}"));
        await drum.Idle();
        Assert.EndsWith(" *", drum.Title);

        host.ConfirmAnswer = false;
        Assert.False(await editor.NavigateAsync(null));
        Assert.Same(drum, editor.ActiveArea);
        Assert.Equal(1, host.Confirmations.Count(c => c == Question));

        host.ConfirmAnswer = true;
        Assert.True(await editor.NavigateAsync(null));
        Assert.Null(editor.ActiveArea);
        Assert.Equal(2, host.Confirmations.Count(c => c == Question));
        editor.Close();
    }
}
