// Port of Goaltoday's Editor/Source/UI/DrumGridWindow.cs (odd/tasks/visual-close.md T3): edit the 100 drum patterns
// through the Custom firmware's Drum Live / Drum Bank services (DrumLive in Core), in the artboard 04 style.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>The active pattern in the pedal RAM (mirror of Core's DrumSnapshot, visible to tests).</summary>
internal sealed record DrumLiveState(int Slot, uint Revision, bool Playing, byte[] Bytes);

/// <summary>What the drum grid needs from the app and the pedal (tests replace it). Patterns travel encoded.</summary>
internal interface IDrumHost
{
    /// <summary>The main window holds a live GP-200 session.</summary>
    bool Connected { get; }
    /// <summary>The main window is sending a live preset edit.</summary>
    bool Busy { get; }
    bool SupportsBank { get; }
    bool HasBank { get; }
    Task<bool> ConfirmAsync(Window owner, string message);
    Task<DrumLiveState> ConnectAsync();
    Task<byte[][]> ReadBankAsync(int[] lengths, Action<string> progress);
    Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot);
    Task<int> ReadTempoAsync();
    Task<int> SetTempoAsync(int bpm);
    Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern);
    Task<bool> PlayAsync(DrumLiveState before, bool on);
    /// <summary>Saves the bank permanently; <paramref name="confirm"/> receives the number of changed patterns.</summary>
    Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, Task<bool>> confirm, Action<string> progress);
    bool Differs(int slot, byte[] pattern);
    void RequireLengthSupport(bool changed);
}

internal sealed class DrumAreaWindow : AreaWindow
{
    internal static readonly string FactoryPath = Path.Combine(AppContext.BaseDirectory, "Data", "factory.gpdrums");
    static readonly Lazy<DrumPattern[]> Factory = new(() => DrumBank.Load(FactoryPath));
    const int Step = 30; // One sixteenth at 120 ticks per quarter.
    const int CellWidth = 24, CellHeight = 21, CellGap = 2;
    static readonly string[] Instruments = ["E-Kick", "Kick", "Rim / Snare", "E-Snare", "Clap", "Snare", "Closed Hi-Hat", "Open Hi-Hat", "Ride"];
    static readonly DrumMeter[] Meters = [.. new[] { 4, 8 }.SelectMany(unit => Enumerable.Range(1, 12).Select(n => new DrumMeter(n, unit)))];

    internal static IReadOnlyList<int> Voices => DrumBank.Voices;
    internal static byte[] FactoryPattern(int slot) => DrumLive.Encode(Factory.Value[slot]);
    internal static IReadOnlyList<(int Tick, int Voice, int Value)> Hits(byte[] pattern) =>
        DrumBank.DecodePattern(pattern).Hits.Select(h => (h.Tick, h.Voice, h.Value)).ToList();

    readonly IDrumHost host;
    readonly ComboBox patterns = new() { Name = "DrumPatterns", Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox voices = new() { Name = "DrumVoice", Width = 140 };
    readonly ComboBox meter = new() { Name = "DrumMeter", Width = 84 };
    readonly ComboBox bars = new() { Name = "DrumBars", Width = 72 };
    readonly TextBox tempo = new() { Name = "DrumTempo", Width = 56, MaxLength = 3, TextAlignment = TextAlignment.Center };
    readonly TextBox tick = new() { Name = "DrumTick", Width = 70 };
    readonly TextBox value = new() { Name = "DrumValue", Width = 56 };
    readonly TextBlock lengthPreview = new() { Name = "DrumLengthPreview", Foreground = UiTheme.Accent, FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) };
    readonly TextBlock info = new() { Name = "DrumInfo", Foreground = UiTheme.Text3, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock status = new() { Name = "DrumStatus", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly TextBlock empty = new()
    {
        Name = "DrumEmpty", Text = MacText.T("Sin ritmo cargado. Conecta la GP-200 desde la ventana principal y elige un ritmo arriba."),
        TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 420, FontSize = 12.5, Foreground = UiTheme.Text3,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    readonly Button play, stop, save;
    readonly StackPanel rows = new(), labels = new(), timing = new() { Spacing = 10 };
    readonly DockPanel bar = new(), edit = new();
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    readonly ScrollViewer names = new() { Width = 110, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, IsHitTestVisible = false, Margin = new Thickness(0, 0, 6, 0) };
    readonly List<Task> inflight = [];
    DrumPattern[] bank;
    readonly int[] lengths;
    readonly HashSet<int> edited = [];
    DrumLiveState? active;
    int currentBpm, selected = -1;
    bool busy, pending, initialized, syncing, liveConsent, closeConfirmed;

    DrumPattern Pattern => bank[patterns.SelectedIndex];

    /// <summary>Encoded pattern shown for the active slot, or null while nothing is loaded.</summary>
    internal byte[]? ActiveBytes => active is null ? null : DrumLive.Encode(Pattern);
    internal int ActiveDuration => active is null ? 0 : Pattern.Duration;

    /// <summary>Completes when every operation started by the window has finished (tests await it).</summary>
    internal async Task Idle()
    {
        while (inflight.Count > 0)
        {
            var batch = inflight.ToArray();
            inflight.Clear();
            await Task.WhenAll(batch);
        }
    }

    internal DrumAreaWindow(IDrumHost host)
        : base(MacText.T("Editor de ritmos"), MacText.T("Edita los 100 ritmos de la batería; «Guardar banco» los graba en la pedalera."), 1000, 680)
    {
        this.host = host;
        bank = [.. Factory.Value.Select(Copy)];
        lengths = [.. bank.Select(p => p.Duration)];
        MinWidth = 600;
        MinHeight = 480;

        // Rhythm: what you choose, then play it and save the bank (the main action, right-aligned).
        patterns.ItemsSource = DeviceSettings.DrumPatterns.Select((name, i) => $"{i + 1:00} · {name}").ToArray();
        syncing = true;
        patterns.SelectedIndex = 0;
        syncing = false;
        play = MakeButton("DrumPlay", MacText.T("Reproducir"), () => Spawn(() => Run(() => Playback(true))));
        stop = MakeButton("DrumStop", MacText.T("Parar"), () => Spawn(() => Run(() => Playback(false))));
        save = AreaKit.Primary(MakeButton("DrumSave", MacText.T("Guardar banco"), () => Spawn(() => Run(WriteBank))));
        var transport = AreaKit.Actions(right: true, play, stop, save);
        transport.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(transport, Dock.Right);
        bar.Children.Add(transport);
        bar.Children.Add(AreaKit.Field(MacText.T("Ritmo"), patterns));

        // Length and tempo of the active rhythm.
        meter.ItemsSource = Meters;
        bars.ItemsSource = Enumerable.Range(1, DrumMeter.MaxBars).ToArray();
        var length = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        length.Children.Add(AreaKit.Field(MacText.T("Compás"), meter));
        length.Children.Add(AreaKit.Field(MacText.T("Compases"), bars));
        var setLength = MakeButton("DrumSetLength", MacText.T("Aplicar duración"), SetLength);
        setLength.VerticalAlignment = VerticalAlignment.Bottom;
        length.Children.Add(setLength);
        length.Children.Add(lengthPreview);
        timing.Children.Add(length);
        var bpm = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        bpm.Children.Add(MakeButton("DrumTempoDown", "−", () => ChangeTempo(-1)));
        ToolTip.SetTip(tempo, MacText.T("40–250 BPM · Intro para aplicar"));
        bpm.Children.Add(tempo);
        bpm.Children.Add(MakeButton("DrumTempoUp", "+", () => ChangeTempo(1)));
        timing.Children.Add(AreaKit.Field("Tempo (BPM)", bpm));
        tempo.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Up or Key.Down or Key.Escape)) return;
            e.Handled = true;
            if (e.Key == Key.Escape) tempo.Text = currentBpm.ToString();
            else ChangeTempo(e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0);
        }, RoutingStrategies.Tunnel);
        tempo.LostFocus += (_, _) => ChangeTempo(0);
        meter.SelectionChanged += (_, _) => PreviewLength();
        bars.SelectionChanged += (_, _) => PreviewLength();

        // The selected hit: its fields, then Apply and the destructive Delete hit on the right.
        voices.ItemsSource = Instruments;
        var hitActions = AreaKit.Actions(right: true,
            MakeButton("DrumApply", MacText.T("Aplicar"), Apply),
            AreaKit.Danger(MakeButton("DrumDeleteHit", MacText.T("Quitar golpe"), DeleteHit)));
        hitActions.VerticalAlignment = VerticalAlignment.Bottom;
        hitActions.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(hitActions, Dock.Right);
        edit.Children.Add(hitActions);
        var hitFields = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        hitFields.Children.Add(AreaKit.Field(MacText.T("Instrumento"), voices));
        hitFields.Children.Add(AreaKit.Field("Tick", tick));
        hitFields.Children.Add(AreaKit.Field(MacText.T("Valor"), value));
        edit.Children.Add(hitFields);
        var hitCard = new StackPanel { Spacing = 10 };
        hitCard.Children.Add(edit);
        hitCard.Children.Add(AreaKit.Hint(MacText.T("Clic izquierdo para añadir o quitar un golpe. Clic derecho para editar.")));

        var top = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 0, 14) };
        top.Children.Add(AreaKit.Section(MacText.T("Ritmo"), bar));
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,14,*") };
        cards.Children.Add(AreaKit.Section(MacText.T("Duración y tempo"), timing));
        var hitSection = AreaKit.Section(MacText.T("Golpe seleccionado"), hitCard);
        Grid.SetColumn(hitSection, 2);
        cards.Children.Add(hitSection);
        top.Children.Add(cards);

        // The grid itself, drawn like the prototype's panels (bg, line border, radius 10).
        var gridBody = new DockPanel();
        names.Content = labels;
        DockPanel.SetDock(names, Dock.Left);
        gridBody.Children.Add(names);
        scroll.ScrollChanged += (_, _) => names.Offset = new Vector(0, scroll.Offset.Y);
        scroll.Content = rows;
        gridBody.Children.Add(scroll);
        var gridLayers = new Panel();
        gridLayers.Children.Add(gridBody);
        gridLayers.Children.Add(empty);
        var gridPanel = new Border
        {
            Name = "DrumGrid", Background = UiTheme.Bg, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8), Child = gridLayers,
        };
        var gridHead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(info, Dock.Right);
        gridHead.Children.Add(info);
        gridHead.Children.Add(AreaKit.SectionLabel(MacText.T("Rejilla")));

        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        DockPanel.SetDock(gridHead, Dock.Top);
        page.Children.Add(gridHead);
        page.Children.Add(gridPanel);
        Body = page;
        UseStatus(status);

        patterns.SelectionChanged += (_, _) =>
        {
            if (!busy && !syncing && patterns.SelectedIndex >= 0)
            {
                int target = patterns.SelectedIndex;
                if (Refusal(writing: false) is { } why) { Warn(why); Show(active?.Slot ?? -1); return; }
                Spawn(() => Run(() => LoadPattern(target)));
            }
        };
        Closing += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            if (edited.Count == 0 || closeConfirmed) return;
            e.Cancel = true;
            Spawn(async () =>
            {
                if (!await host.ConfirmAsync(this, MacText.T("¿Cerrar sin guardar el banco en la GP-200? El patrón activo seguirá en RAM hasta cambiar de ritmo."))) return;
                closeConfirmed = true;
                Close();
            });
        };
        UpdateTitle();
        Refresh();
        if (Refusal(writing: false) is { } why)
            Warn(why);
        else
            Spawn(() => Run(() => LoadPattern(null)));
    }

    static DrumPattern Copy(DrumPattern pattern) => pattern with { Hits = [.. pattern.Hits] };

    /// <summary>A button with the area kit's look (no local sizes or colours).</summary>
    static Button MakeButton(string name, string text, Action action)
    {
        var button = new Button { Name = name, Content = text };
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Every async operation goes through here: it is awaited by <see cref="Idle"/> and its failure is shown.</summary>
    void Spawn(Func<Task> action)
    {
        async Task Guarded()
        {
            try { await action(); }
            catch (Exception ex) { Warn(ex.Message); }
        }
        inflight.Add(Guarded());
    }

    void Info(string text) { status.Foreground = UiTheme.Text2; status.Text = text; }
    void Warn(string text) { status.Foreground = UiTheme.Danger; status.Text = text; }

    /// <summary>Why the pedal cannot be used now, or null.</summary>
    string? Refusal(bool writing) =>
        !host.Connected ? MacText.T("La GP-200 no está conectada. Conéctala desde la ventana principal para editar ritmos.")
        : writing && host.Busy ? MacText.T("Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo.")
        : null;

    /// <summary>Checks connection and live edits, and asks once per window before the first live write to the pedal.</summary>
    async Task<bool> MayWrite()
    {
        if (Refusal(writing: true) is { } why) { Warn(why); return false; }
        if (!liveConsent)
        {
            liveConsent = await host.ConfirmAsync(this, MacText.T("Las ediciones del editor de ritmos se envían al momento a la GP-200 (patrón activo, tempo, reproducción y RAM del patrón). Son temporales: solo «Guardar banco» las graba de forma permanente. ¿Continuar?"));
            if (!liveConsent) { Warn(MacText.T("Cancelado: no se envió nada a la GP-200.")); return false; }
            if (Refusal(writing: true) is { } after) { Warn(after); return false; }
        }
        return true;
    }

    void ChangeTempo(int delta)
    {
        if (busy || active is null) return;
        if (!int.TryParse(tempo.Text, out int typed) || typed is < 40 or > 250)
        {
            tempo.Text = currentBpm.ToString();
            Warn(MacText.T("Introduce un tempo de 40 a 250 BPM."));
            return;
        }
        int next = Math.Clamp(typed + delta, 40, 250);
        if (next == currentBpm) { tempo.Text = currentBpm.ToString(); return; }
        Spawn(() => Run(async () =>
        {
            if (!await MayWrite()) { tempo.Text = currentBpm.ToString(); return; }
            currentBpm = await host.SetTempoAsync(next);
            tempo.Text = currentBpm.ToString();
            ShowState();
        }));
    }

    void PreviewLength()
    {
        if (active is null || patterns.SelectedIndex < 0 || meter.SelectedItem is not DrumMeter m || bars.SelectedItem is not int count) return;
        int ticks = m.BarTicks * count;
        lengthPreview.Text = (ticks == Pattern.Duration ? "" : $"{Pattern.Duration} → ") + $"{ticks} ticks";
    }

    void SetLength()
    {
        if (busy || active is null || meter.SelectedItem is not DrumMeter m || bars.SelectedItem is not int count) return;
        int slot = patterns.SelectedIndex;
        DrumPattern next;
        try
        {
            next = Pattern.Resize(m, count, slot, lengths[slot]);
            if (next.Duration == Pattern.Duration && next.Meter == Pattern.Meter) return;
            host.RequireLengthSupport(next.Meter.HasValue);
            DrumLive.Encode(next);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { Warn(ex.Message); return; }
        int removed = Pattern.Hits.Count - next.Hits.Count;
        Spawn(async () =>
        {
            if (removed > 0 && !await host.ConfirmAsync(this, string.Format(MacText.T("Al acortar el patrón se eliminarán {0} golpes fuera del nuevo final. ¿Continuar?"), removed)))
            { ShowLength(); return; }
            if (!await MayWrite()) { ShowLength(); return; }
            bank[slot] = next;
            selected = -1;
            scroll.Offset = default;
            Changed();
        });
    }

    void ShowLength()
    {
        var m = Pattern.Meter ?? DrumMeter.Factory(patterns.SelectedIndex);
        meter.SelectedIndex = Array.IndexOf(Meters, m);
        bars.SelectedItem = Math.Max(1, (Pattern.Duration + m.BarTicks / 2) / m.BarTicks);
        PreviewLength();
    }

    void UpdateTitle() => Title = MacText.T("Editor de ritmos") + " · GP-200" + (edited.Count == 0 ? "" : " *");

    void Track(int slot, byte[] bytes)
    {
        if (host.Differs(slot, bytes)) edited.Add(slot); else edited.Remove(slot);
        UpdateTitle();
    }

    void ShowState(string? message = null)
    {
        status.Foreground = UiTheme.Accent;
        status.Text = message ?? (!host.HasBank
            ? MacText.T("GP-200 · Edición temporal. Guardar requiere el firmware Drum Bank.")
            : edited.Count == 0 ? MacText.T("GP-200 · Al día")
            : string.Format(MacText.T("GP-200 · Patrones sin guardar: {0}"), edited.Count) +
              (active?.Playing == true ? MacText.T(" · Para la batería antes de guardar.") : ""));
    }

    /// <summary>Applies an edit to the active pattern after the write checks, then sends it to the pedal RAM.</summary>
    void Edit(Action mutate) => Spawn(async () =>
    {
        if (active is null || !await MayWrite()) return;
        mutate();
        Changed();
    });

    void Changed()
    {
        if (active is null) return;
        try { Track(active.Slot, DrumLive.Encode(Pattern)); }
        catch (InvalidDataException ex)
        {
            bank[active.Slot] = Decode(active);
            Track(active.Slot, active.Bytes);
            selected = -1;
            pending = false;
            Draw();
            Warn(ex.Message);
            return;
        }
        Draw();
        pending = true;
        if (!busy) Spawn(() => Run(SendChanges, allowEdits: true));
    }

    void Refresh()
    {
        SetChip(host.Connected ? MacText.T("Conectada") : MacText.T("No conectada"), host.Connected);
        empty.IsVisible = rows.Children.Count == 0;
        bar.IsEnabled = true;
        timing.IsEnabled = scroll.IsEnabled = active is not null;
        edit.IsEnabled = active is not null && selected >= 0;
        play.IsEnabled = active?.Playing == false;
        stop.IsEnabled = active?.Playing == true;
        save.IsEnabled = host.HasBank && edited.Count > 0 && active?.Playing == false;
    }

    async Task Run(Func<Task> action, bool allowEdits = false)
    {
        if (busy) return;
        busy = true;
        bar.IsEnabled = timing.IsEnabled = false;
        if (!allowEdits) scroll.IsEnabled = edit.IsEnabled = false;
        try { await action(); }
        catch (Exception ex)
        {
            pending = false;
            active = null;
            selected = -1;
            patterns.SelectedIndex = -1;
            rows.Children.Clear();
            labels.Children.Clear();
            info.Text = lengthPreview.Text = "";
            Warn(ex.Message + MacText.T(" Elige un patrón para reconectar."));
        }
        finally
        {
            busy = false;
            Refresh();
        }
    }

    DrumPattern Decode(DrumLiveState snapshot)
    {
        var pattern = DrumBank.DecodePattern(snapshot.Bytes);
        if (!pattern.ValidLength(lengths[snapshot.Slot]))
            throw new InvalidDataException(MacText.T("Duración de bucle inesperada."));
        return pattern;
    }

    void Show(int slot)
    {
        syncing = true;
        patterns.SelectedIndex = slot;
        syncing = false;
    }

    async Task LoadPattern(int? requested)
    {
        if (Refusal(writing: false) is { } why) throw new IOException(why);
        Info(MacText.T("Cargando desde la GP-200…"));
        var current = active ?? await host.ConnectAsync();
        if (!initialized)
        {
            if (host.SupportsBank)
            {
                bank = [.. (await host.ReadBankAsync(lengths, Info)).Select(bytes => DrumBank.DecodePattern(bytes))];
                current = await host.ConnectAsync();
            }
            initialized = true;
        }
        bool selectedOnPedal = false;
        if (requested is int target && current.Slot != target)
        {
            if (await MayWrite())
            {
                (current, currentBpm) = await host.SelectAsync(target);
                selectedOnPedal = true;
            }
            else if (active is not null)
            {
                Show(active.Slot);
                return;
            }
        }
        if (!selectedOnPedal) currentBpm = await host.ReadTempoAsync();
        tempo.Text = currentBpm.ToString();
        int slot = current.Slot;
        var incoming = Decode(current);
        if (edited.Contains(slot))
        {
            // The pedal only keeps the active pattern in RAM. Reapply this slot's unsaved edits when the user
            // explicitly returns to it.
            if (!await MayWrite()) throw new IOException(status.Text);
            current = await host.WriteAsync(current, DrumLive.Encode(bank[slot]));
        }
        else
        {
            bank[slot] = incoming;
            if (host.HasBank) Track(slot, current.Bytes);
        }
        active = current;
        Show(slot);
        selected = -1;
        scroll.Offset = default;
        Draw();
        ShowState();
    }

    async Task WriteBank()
    {
        if (Refusal(writing: true) is { } why) { Warn(why); return; }
        Task<bool> Confirm(int changed) => host.ConfirmAsync(this, string.Format(
            MacText.T("¿Guardar el banco de forma permanente en la GP-200? Patrones modificados: {0}. No apagues la GP-200."), changed));
        if (!await host.WriteBankAsync([.. bank.Select(DrumBank.EncodePattern)], lengths, Confirm, Info)) { ShowState(); return; }
        edited.Clear();
        UpdateTitle();
        active = null; // A bank commit advances the active RAM revision.
        await LoadPattern(null);
        if (edited.Count == 0) ShowState(MacText.T("GP-200 · Banco guardado y verificado"));
    }

    async Task Playback(bool on)
    {
        if (active is null || !await MayWrite()) return;
        var before = active;
        bool playing = await host.PlayAsync(before, on);
        active = before with { Playing = playing };
        ShowState();
    }

    async Task SendChanges()
    {
        while (pending)
        {
            pending = false;
            active = await host.WriteAsync(active!, DrumLive.Encode(Pattern));
        }
        ShowState();
    }

    void Apply()
    {
        if (active is null || selected < 0) return;
        if (!int.TryParse(tick.Text, out int t) || t < 0 || t >= Pattern.Duration ||
            !int.TryParse(value.Text, out int v) || v is < 0 or > 127 || voices.SelectedIndex < 0)
        {
            Warn($"Tick: 0–{Pattern.Duration - 1}   ·   {MacText.T("Valor")}: 0–127");
            return;
        }
        var hit = new DrumHit(t, DrumBank.Voices[voices.SelectedIndex], v);
        int index = selected;
        if (Pattern.Hits[index] != hit) Edit(() => Pattern.Hits[index] = hit);
    }

    void DeleteHit()
    {
        int index = selected;
        if (active is null || index < 0) return;
        Edit(() => { Pattern.Hits.RemoveAt(index); selected = -1; });
    }

    /// <summary>Selects a hit for editing (right click on a cell).</summary>
    internal void EditHit(int index)
    {
        if (active is null || index < 0 || index >= Pattern.Hits.Count) return;
        selected = index;
        Draw();
    }

    void Draw()
    {
        var p = Pattern;
        ShowLength();
        info.Text = $"{p.Duration} ticks   ·   {MacText.T("Golpes")}: {p.Hits.Count}   ·   1/16 = {Step} ticks";
        edit.IsEnabled = selected >= 0;
        var hit = selected >= 0 ? p.Hits[selected] : null;
        voices.SelectedIndex = hit is null ? -1 : Array.IndexOf(DrumBank.Voices, hit.Voice);
        tick.Text = hit?.Tick.ToString() ?? "";
        value.Text = hit?.Value.ToString() ?? "";
        var groups = p.Hits.Select((h, i) => (h, i)).ToLookup(x => (x.h.Voice, x.h.Tick / Step), x => x.i);
        rows.Children.Clear();
        labels.Children.Clear();
        var header = Row(MacText.T("Compás.Tiempo"));
        int columns = (p.Duration + Step - 1) / Step;
        var signature = p.Meter ?? DrumMeter.Factory(patterns.SelectedIndex);
        for (int col = 0; col < columns; col++)
        {
            int t = col * Step, phase = t % signature.BarTicks;
            string label = t + Step > p.Duration && phase == 0 ? $"+{p.Duration - t}"
                : phase % signature.BeatTicks == 0 ? $"{t / signature.BarTicks + 1}.{phase / signature.BeatTicks + 1}" : "·";
            header.Children.Add(new TextBlock
            {
                Width = CellWidth + CellGap, Text = label, FontSize = label.Length > 4 ? 9 : 10, TextAlignment = TextAlignment.Center,
                Foreground = phase == 0 ? UiTheme.Accent : UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        for (int voiceRow = 0; voiceRow < DrumBank.Voices.Length; voiceRow++)
        {
            int voice = DrumBank.Voices[voiceRow];
            var row = Row(Instruments[voiceRow]);
            for (int col = 0; col < columns; col++)
                row.Children.Add(Cell(p, voice, voiceRow, col, groups[(voice, col)].ToArray()));
        }
    }

    Button Cell(DrumPattern p, int voice, int voiceRow, int col, int[] indices)
    {
        int start = col * Step;
        bool chosen = indices.Contains(selected);
        var cell = new Button
        {
            Name = $"DrumCell_{voiceRow}_{col}", Width = CellWidth, Height = CellHeight, MinHeight = 0, Margin = new Thickness(CellGap / 2.0),
            Padding = new Thickness(0), FontSize = 10, CornerRadius = new CornerRadius(3),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = indices.Length switch { 0 => "", 1 => "●", _ => indices.Length.ToString() },
            Background = indices.Length == 0 ? UiTheme.Surface1 : chosen ? UiTheme.Accent : UiTheme.AccentBg,
            Foreground = chosen ? UiTheme.AccentInk : UiTheme.Accent,
            BorderBrush = indices.Length == 0 ? UiTheme.Line : UiTheme.Accent, BorderThickness = new Thickness(1),
        };
        ToolTip.SetTip(cell, indices.Length == 0 ? $"Tick {start}" : string.Join(", ", indices.Select(i => $"{p.Hits[i].Tick} ({p.Hits[i].Value})")));
        void Choose(int index, bool remove)
        {
            if (remove) Edit(() => { p.Hits.RemoveAt(index); selected = -1; });
            else EditHit(index);
        }
        void Pick(bool remove)
        {
            if (indices.Length == 1) { Choose(indices[0], remove); return; }
            var menu = new MenuFlyout();
            foreach (int index in indices)
            {
                var verb = remove ? MacText.T("Quitar") : MacText.T("Editar");
                var item = new MenuItem { Header = $"{verb} · Tick {p.Hits[index].Tick} · {p.Hits[index].Value}" };
                item.Click += (_, _) => Choose(index, remove);
                menu.Items.Add(item);
            }
            menu.ShowAt(cell);
        }
        cell.Click += (_, _) =>
        {
            if (indices.Length == 0)
            {
                Edit(() => { p.Hits.Add(new DrumHit(start, voice, 100)); selected = p.Hits.Count - 1; });
                return;
            }
            Pick(true);
        };
        if (indices.Length > 0)
            cell.ContextRequested += (_, e) => { e.Handled = true; Pick(false); };
        return cell;
    }

    StackPanel Row(string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = rows.Children.Count == 0 ? 19 : CellHeight + CellGap };
        labels.Children.Add(new Border
        {
            Height = row.Height,
            Child = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = UiTheme.Text2 },
        });
        rows.Children.Add(row);
        return row;
    }
}
