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
        Assert.Contains("ticks", Find<TextBlock>(window, "DrumInfo").Text);
        Assert.False(Find<Button>(window, "DrumSave").IsEnabled);
        Assert.Equal(["connect", "readbank", "connect", "readtempo"], host.Calls);
        Assert.Equal("GP-200 · Al día", Status(window));
    }

    [AvaloniaFact]
    public async Task Refuses_without_a_connection_and_leaves_the_pedal_untouched()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.Connected = false);
        Assert.Equal("La GP-200 no está conectada. Conéctala desde la ventana principal para editar ritmos.", Status(window));
        Find<ComboBox>(window, "DrumPatterns").SelectedIndex = 7;
        Click(Find<Button>(window, "DrumSave"));
        await window.Idle();
        Assert.Empty(host.Calls);
        Assert.Empty(host.Confirmations);
        Assert.Equal("La GP-200 no está conectada. Conéctala desde la ventana principal para editar ritmos.", Status(window));
    }

    [AvaloniaFact]
    public async Task Refuses_to_write_while_a_live_edit_is_running()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open();
        var hits = ActiveHits(window).Count;
        host.Busy = true;
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        await window.Idle();
        Assert.False(Wrote(host));
        Assert.Equal(hits, ActiveHits(window).Count);
        Assert.Equal("Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo.", Status(window));
    }

    [AvaloniaFact]
    public async Task Declined_live_confirmation_sends_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        var (window, host) = await Open(h => h.ConfirmAnswer = false);
        var hits = ActiveHits(window).Count;
        Click(Find<Button>(window, $"DrumCell_0_{EmptyCell(window).Column}"));
        await window.Idle();
        Assert.Single(host.Confirmations);
        Assert.False(Wrote(host));
        Assert.Equal(hits, ActiveHits(window).Count);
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
        Assert.Contains($"write {Slot}", host.Calls);
        Assert.Equal(before.Append((tick, DrumAreaWindow.Voices[0], 100)).OrderBy(h => h).ToList(), DrumAreaWindow.Hits(host.Written!).OrderBy(h => h).ToList());
        var expected = window.ActiveBytes!;
        Assert.Equal(expected, host.Written);
        Assert.Equal("GP-200 · Patrones sin guardar: 1", Status(window));
        Assert.EndsWith(" *", window.Title);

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
        Assert.IsAssignableFrom<AreaWindow>(window);
        var bar = window.GetLogicalDescendants().OfType<Grid>().Single(g => g.Name == "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "DrumStatus");
        Assert.Contains("primary", Find<Button>(window, "DrumSave").Classes);
        Assert.Contains("danger", Find<Button>(window, "DrumDeleteHit").Classes);
        Assert.False(Find<TextBlock>(window, "DrumEmpty").IsVisible);
        // Offline, the empty grid says what to do instead of showing a blank box.
        var (offline, _) = await Open(h => h.Connected = false);
        var empty = Find<TextBlock>(offline, "DrumEmpty");
        Assert.True(empty.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(empty.Text));
    }

    [AvaloniaFact]
    public async Task Text_follows_the_language()
    {
        MacText.SetLanguage("en", persist: false);
        try
        {
            var (window, _) = await Open();
            Assert.Equal("Drum grid · GP-200", window.Title);
            Assert.Equal("Play", Find<Button>(window, "DrumPlay").Content);
            Assert.Equal("Save bank", Find<Button>(window, "DrumSave").Content);
            Assert.Equal("GP-200 · Up to date", Status(window));
        }
        finally { MacText.SetLanguage("es", persist: false); }
        var (spanish, _) = await Open();
        Assert.Equal("Editor de ritmos · GP-200", spanish.Title);
        Assert.Equal("Reproducir", Find<Button>(spanish, "DrumPlay").Content);
        Assert.Equal("Guardar banco", Find<Button>(spanish, "DrumSave").Content);
    }
}
