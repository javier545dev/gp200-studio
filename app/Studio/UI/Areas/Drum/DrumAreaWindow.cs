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

internal sealed class DrumAreaWindow : AreaView
{
    internal override bool IsBusy => busy;

    /// <summary>Leaving with an edited bank asks first, with the text the drum window used when closing.</summary>
    internal override async Task<bool> CanLeaveAsync() =>
        !busy && (edited.Count == 0 || await host.ConfirmAsync(OwnerWindow, MacText.T("¿Cerrar sin guardar el banco en la GP-200? El patrón activo seguirá en RAM hasta cambiar de ritmo.")));

    internal static readonly string FactoryPath = Path.Combine(AppContext.BaseDirectory, "Data", "factory.gpdrums");
    static readonly Lazy<DrumPattern[]> Factory = new(() => DrumBank.Load(FactoryPath));
    const int Step = 30; // One sixteenth at 120 ticks per quarter.
    const int CellWidth = 22, CellHeight = 22, CellGap = 2;
    // Step editor: a click adds a normal hit; "A" on a focused cell toggles it between normal and accent (Value is the MIDI velocity 0-127).
    internal const int NormalValue = 100, AccentValue = 127, AccentFrom = 120;
    static readonly string[] Instruments = ["E-Kick", "Kick", "Rim / Snare", "E-Snare", "Clap", "Snare", "Closed Hi-Hat", "Open Hi-Hat", "Ride"];
    static readonly DrumMeter[] Meters = [.. new[] { 4, 8 }.SelectMany(unit => Enumerable.Range(1, 12).Select(n => new DrumMeter(n, unit)))];

    internal static IReadOnlyList<int> Voices => DrumBank.Voices;
    internal static byte[] FactoryPattern(int slot) => DrumLive.Encode(Factory.Value[slot]);
    internal static IReadOnlyList<(int Tick, int Voice, int Value)> Hits(byte[] pattern) =>
        DrumBank.DecodePattern(pattern).Hits.Select(h => (h.Tick, h.Voice, h.Value)).ToList();

    readonly IDrumHost host;
    // Layout: odd/tasks/fable-review-areas.md 2.6 (header transport, tool strip, full grid, hit strip).
    readonly ComboBox patterns = new() { Name = "DrumPatterns", Width = 240, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox voices = new() { Name = "DrumVoice", Width = 140, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox meter = new() { Name = "DrumMeter", Width = 84, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox bars = new() { Name = "DrumBars", Width = 72, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox tempo = new() { Name = "DrumTempo", MaxLength = 3 };
    readonly TextBox tick = new() { Name = "DrumTick", Width = 70, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox value = new() { Name = "DrumValue", Width = 56, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock lengthPreview = new() { Name = "DrumLengthPreview", Foreground = UiTheme.Text2, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock status = new() { Name = "DrumStatus" };
    readonly TextBlock hitHint = new()
    {
        Text = MacText.T("Clic para añadir o quitar un golpe. Clic derecho para editar uno."), FontSize = 11.5, Foreground = UiTheme.Text2,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    readonly Control empty = AreaKit.Empty(Icons.Drums, MacText.T("Sin ritmo cargado"), MacText.T("Conecta la GP-200 y elige un ritmo."));
    readonly Button play, stop, save, listen, revert;
    readonly TextBlock dirty = new() { Name = "DrumDirty", FontSize = 11.5, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    Button?[,] cells = new Button?[0, 0];
    readonly StackPanel rows = new(), labels = new(), timing = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel edit = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    readonly ScrollViewer names = new() { Width = 110, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, IsHitTestVisible = false, Margin = new Thickness(0, 0, 6, 0) };
    readonly List<Task> inflight = [];
    DrumPattern[] bank;
    // Last state known to be on the pedal (bank read, loaded or saved): what Revert returns to.
    DrumPattern[] saved;
    readonly int[] lengths;
    readonly HashSet<int> edited = [];
    DrumLiveState? active;
    int currentBpm, selected = -1;
    // ramDirty: the pedal RAM holds an audition (Escuchar) that is not the saved pattern.
    bool busy, initialized, syncing, liveConsent, ramDirty;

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

    /// <summary>A strip caption (.cap) with the artboard's 3 px extra space before its control.</summary>
    static TextBlock Cap(string text)
    {
        var cap = AreaKit.SectionLabel(text);
        cap.VerticalAlignment = VerticalAlignment.Center;
        cap.Margin = new Thickness(0, 0, 3, 0);
        return cap;
    }

    /// <summary>The artboard's vertical separator (.sep): 1×22, line.</summary>
    static Border Separator() => new() { Width = 1, Height = 22, Background = UiTheme.Line, VerticalAlignment = VerticalAlignment.Center };

    static TextBlock Caption(string text) => new() { Text = text, FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A 46 high strip (.scenes): padding 16,0, items centred 10 apart, a line on one edge.</summary>
    static Border Strip(string name, Thickness line, params Control[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return new Border { Name = name, Height = 46, Padding = new Thickness(16, 0), BorderBrush = UiTheme.Line, BorderThickness = line, Child = row, ClipToBounds = true };
    }

    internal DrumAreaWindow(IDrumHost host)
        : base(MacText.T("Batería"), MacText.T("100 ritmos · «Guardar» los graba en la pedalera"), 1000, 680)
    {
        this.host = host;
        bank = [.. Factory.Value.Select(Copy)];
        saved = [.. bank.Select(Copy)];
        lengths = [.. bank.Select(p => p.Duration)];
        MinWidth = 600;
        MinHeight = 480;

        // Header: Play and Stop with icons, then Save bank (amber only while there are unsaved edits).
        patterns.ItemsSource = DeviceSettings.DrumPatterns.Select((name, i) => $"{i + 1:00} · {name}").ToArray();
        patterns.PlaceholderText = MacText.T("Conecta la GP-200");
        syncing = true;
        patterns.SelectedIndex = host.Connected ? 0 : -1;
        syncing = false;
        play = AreaKit.IconButton(AreaKit.PlayIcon, MacText.T("Reproducir"), "DrumPlay");
        play.Click += (_, _) => Spawn(() => Run(() => Playback(true)));
        stop = AreaKit.IconButton(AreaKit.StopIcon, MacText.T("Parar"), "DrumStop");
        stop.Click += (_, _) => Spawn(() => Run(() => Playback(false)));
        save = MakeButton("DrumSave", MacText.T("Guardar"), () => Spawn(() => Run(WriteBank)));
        listen = AreaKit.IconButton(AreaKit.PlayIcon, MacText.T("Escuchar"), "DrumListen");
        listen.Click += (_, _) => Spawn(() => Run(Audition));
        ToolTip.SetTip(listen, MacText.T("Envía el patrón editado a la GP-200 y lo reproduce, sin guardarlo"));
        revert = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Revertir"), "DrumRevert");
        revert.Click += (_, _) => Spawn(() => Run(Revert));
        ToolTip.SetTip(revert, MacText.T("Descarta los cambios sin guardar de este patrón"));
        AddHeaderAction(dirty);
        AddHeaderAction(revert);
        AddHeaderAction(listen);
        AddHeaderAction(play);
        AddHeaderAction(stop);
        AddHeaderAction(save);

        // Tool strip: RHYTHM · select | LENGTH · meter, bars, Set length, preview | TEMPO · stepper BPM.
        meter.ItemsSource = Meters;
        bars.ItemsSource = Enumerable.Range(1, DrumMeter.MaxBars).ToArray();
        var setLength = AreaKit.Small(MakeButton("DrumSetLength", MacText.T("Aplicar duración"), SetLength));
        setLength.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(tempo, MacText.T("40–250 BPM · Intro para aplicar"));
        var stepper = AreaKit.Stepper(tempo, ChangeTempo);
        stepper.VerticalAlignment = VerticalAlignment.Center;
        stepper.Children[0].Name = "DrumTempoDown";
        stepper.Children[2].Name = "DrumTempoUp";
        foreach (var control in new Control[] { Cap(MacText.T("Duración")), meter, bars, setLength, lengthPreview, Separator(), Cap("Tempo"), stepper, Caption("BPM") })
            timing.Children.Add(control);
        var tools = Strip("DrumToolStrip", new Thickness(0, 0, 0, 1), Cap(MacText.T("Ritmo")), patterns, Separator(), timing);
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

        // Hit strip: SELECTED HIT · instrument, Tick, Value, Apply, Delete hit; only the hint while no hit is selected.
        voices.ItemsSource = Instruments;
        var apply = AreaKit.Small(MakeButton("DrumApply", MacText.T("Aplicar"), Apply));
        var delete = AreaKit.Small(MakeButton("DrumDeleteHit", MacText.T("Quitar golpe"), DeleteHit));
        apply.VerticalAlignment = delete.VerticalAlignment = VerticalAlignment.Center;
        foreach (var control in new Control[] { voices, Caption("Tick"), tick, Caption(MacText.T("Valor")), value, apply, delete })
            edit.Children.Add(control);
        var hitStrip = Strip("DrumHitStrip", new Thickness(0, 1, 0, 0), Cap(MacText.T("Golpe seleccionado")), edit, hitHint);

        // The grid itself on bg with the page padding; the kit's empty state while no rhythm is loaded.
        var gridBody = new DockPanel();
        names.Content = labels;
        DockPanel.SetDock(names, Dock.Left);
        gridBody.Children.Add(names);
        scroll.ScrollChanged += (_, _) => names.Offset = new Vector(0, scroll.Offset.Y);
        scroll.Content = rows;
        rows.AddHandler(KeyDownEvent, GridKey);
        gridBody.Children.Add(scroll);
        empty.Name = "DrumEmpty";
        var gridLayers = new Panel();
        gridLayers.Children.Add(gridBody);
        gridLayers.Children.Add(empty);
        var gridPanel = new Border { Name = "DrumGrid", Background = UiTheme.Bg, Padding = new Thickness(16), BorderThickness = new Thickness(0), Child = gridLayers };

        var page = new Grid { RowDefinitions = new RowDefinitions("46,*,46") };
        page.Children.Add(tools);
        Grid.SetRow(gridPanel, 1);
        page.Children.Add(gridPanel);
        Grid.SetRow(hitStrip, 2);
        page.Children.Add(hitStrip);
        FullBleed();
        Body = page;
        UseStatus(status);

        patterns.SelectionChanged += (_, _) =>
        {
            if (!busy && !syncing && patterns.SelectedIndex >= 0)
            {
                int target = patterns.SelectedIndex;
                if (Refusal(writing: false) is { } why) { Info(why); Show(active?.Slot ?? -1); return; }
                Spawn(() => Run(() => LoadPattern(target)));
            }
        };
        UpdateTitle();
        Refresh();
        if (Refusal(writing: false) is { } why)
            Info(why);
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

    /// <summary>Status text in tx2 (being offline or refused is not an error).</summary>
    void Info(string text) => SetStatus(text);
    /// <summary>Status text for a real error (danger).</summary>
    void Warn(string text) => SetStatus(text, error: true);

    /// <summary>Why the pedal cannot be used now, or null.</summary>
    string? Refusal(bool writing) =>
        !host.Connected ? MacText.T("GP-200 desconectada. Conéctala en la ventana principal para editar ritmos.")
        : writing && host.Busy ? MacText.T("Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo.")
        : null;

    /// <summary>Checks connection and live edits, and asks once per window before the first live write to the pedal.</summary>
    async Task<bool> MayWrite()
    {
        if (Refusal(writing: true) is { } why) { Info(why); return false; }
        if (!liveConsent)
        {
            liveConsent = await host.ConfirmAsync(OwnerWindow, MacText.T("Las ediciones del editor de ritmos se envían a la GP-200 al escuchar o cambiar el tempo (patrón activo, reproducción y RAM del patrón). Son temporales: solo «Guardar» las graba de forma permanente. ¿Continuar?"));
            if (!liveConsent) { Info(MacText.T("Cancelado: no se envió nada a la GP-200.")); return false; }
            if (Refusal(writing: true) is { } after) { Info(after); return false; }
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
            if (removed > 0 && !await host.ConfirmAsync(OwnerWindow, string.Format(MacText.T("Al acortar el patrón se eliminarán {0} golpes fuera del nuevo final. ¿Continuar?"), removed)))
            { ShowLength(); return; }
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

    void UpdateTitle()
    {
        Title = MacText.T("Editor de ritmos") + " · GP-200" + (edited.Count == 0 ? "" : " *");
        save.Classes.Set("primary", edited.Count > 0);
        dirty.IsVisible = edited.Count > 0;
        dirty.Text = "● " + (edited.Count == 1 ? MacText.T("Cambios sin guardar") : string.Format(MacText.T("Cambios sin guardar: {0}"), edited.Count));
    }

    /// <summary>Marks the slot as edited when it differs from what the pedal has saved (without the Drum Bank firmware: from what was loaded).</summary>
    void Track(int slot, byte[] bytes)
    {
        bool differs = host.HasBank ? host.Differs(slot, bytes) : !bytes.AsSpan().SequenceEqual(DrumLive.Encode(saved[slot]));
        if (differs) edited.Add(slot); else edited.Remove(slot);
        UpdateTitle();
    }

    void ShowState(string? message = null)
    {
        Info(message ?? (!host.HasBank
            ? MacText.T("GP-200 · Edición temporal. Guardar requiere el firmware Drum Bank.")
            : edited.Count == 0 ? MacText.T("GP-200 · Al día")
            : string.Format(MacText.T("GP-200 · Patrones sin guardar: {0}"), edited.Count) +
              (active?.Playing == true ? MacText.T(" · Para la batería antes de guardar.") : "")));
    }

    /// <summary>Applies a step edit to the local draft only: nothing is sent to the pedal until Escuchar or Guardar.</summary>
    void Edit(Action mutate)
    {
        if (active is null || busy) return;
        mutate();
        Changed();
    }

    void Changed()
    {
        if (active is null) return;
        try { Track(active.Slot, DrumLive.Encode(Pattern)); }
        catch (InvalidDataException ex)
        {
            bank[active.Slot] = Copy(saved[active.Slot]);
            Track(active.Slot, DrumLive.Encode(Pattern));
            selected = -1;
            Draw();
            Refresh();
            Warn(ex.Message);
            return;
        }
        Draw();
        Refresh();
        ShowState();
    }

    void Refresh()
    {
        empty.IsVisible = rows.Children.Count == 0;
        patterns.IsEnabled = host.Connected;
        timing.IsEnabled = scroll.IsEnabled = active is not null;
        edit.IsEnabled = true;
        ShowHit();
        play.IsEnabled = active?.Playing == false;
        stop.IsEnabled = active?.Playing == true;
        save.IsEnabled = host.HasBank && edited.Count > 0 && active?.Playing == false;
        listen.IsEnabled = active is not null;
        revert.IsEnabled = active is not null && (edited.Contains(active.Slot) || ramDirty);
    }

    /// <summary>The hit strip shows the hit fields only while a hit is selected, else its hint.</summary>
    void ShowHit()
    {
        edit.IsVisible = active is not null && selected >= 0;
        hitHint.IsVisible = !edit.IsVisible;
    }

    async Task Run(Func<Task> action, bool allowEdits = false)
    {
        if (busy) return;
        busy = true;
        patterns.IsEnabled = timing.IsEnabled = play.IsEnabled = stop.IsEnabled = save.IsEnabled = listen.IsEnabled = revert.IsEnabled = false;
        if (!allowEdits) scroll.IsEnabled = edit.IsEnabled = false;
        try { await action(); }
        catch (Exception ex)
        {
            ramDirty = false;
            active = null;
            selected = -1;
            patterns.SelectedIndex = -1;
            rows.Children.Clear();
            labels.Children.Clear();
            lengthPreview.Text = "";
            SetStatusHint("");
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
                saved = [.. bank.Select(Copy)];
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
        if (selectedOnPedal) ramDirty = false; // Selecting a pattern reloads its saved contents into RAM.
        if (!selectedOnPedal) currentBpm = await host.ReadTempoAsync();
        tempo.Text = currentBpm.ToString();
        int slot = current.Slot;
        var incoming = Decode(current);
        // The pedal only keeps the active pattern in RAM. This slot's unsaved draft stays in the grid; Escuchar sends it.
        if (!edited.Contains(slot))
        {
            bank[slot] = incoming;
            saved[slot] = Copy(incoming);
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
        if (Refusal(writing: true) is { } why) { Info(why); return; }
        Task<bool> Confirm(int changed) => host.ConfirmAsync(OwnerWindow, string.Format(
            MacText.T("¿Guardar el banco de forma permanente en la GP-200? Patrones modificados: {0}. No apagues la GP-200."), changed));
        if (!await host.WriteBankAsync([.. bank.Select(DrumBank.EncodePattern)], lengths, Confirm, Info)) { ShowState(); return; }
        edited.Clear();
        saved = [.. bank.Select(Copy)];
        ramDirty = false;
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

    /// <summary>Escuchar: sends the edited pattern to the pedal RAM and plays it. Saves nothing.</summary>
    async Task Audition()
    {
        if (active is null || !await MayWrite()) return;
        byte[] bytes;
        try { bytes = DrumLive.Encode(Pattern); }
        catch (InvalidDataException ex) { Warn(ex.Message); return; }
        active = await host.WriteAsync(active, bytes);
        ramDirty = true;
        if (!active.Playing) active = active with { Playing = await host.PlayAsync(active, true) };
        ShowState(MacText.T("GP-200 · Escuchando el patrón editado (temporal, sin guardar)"));
    }

    /// <summary>Revertir: drops this pattern's unsaved edits and, if it was auditioned, puts the saved one back in RAM.</summary>
    async Task Revert()
    {
        if (active is null) return;
        int slot = active.Slot;
        bank[slot] = Copy(saved[slot]);
        selected = -1;
        Track(slot, DrumLive.Encode(Pattern));
        Draw();
        if (ramDirty && await MayWrite())
        {
            active = await host.WriteAsync(active, DrumLive.Encode(Pattern));
            ramDirty = false;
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
        SetStatusHint($"{p.Duration} ticks   ·   {MacText.T("Golpes")}: {p.Hits.Count}   ·   1/16 = {Step} ticks");
        ShowHit();
        var hit = selected >= 0 ? p.Hits[selected] : null;
        voices.SelectedIndex = hit is null ? -1 : Array.IndexOf(DrumBank.Voices, hit.Voice);
        tick.Text = hit?.Tick.ToString() ?? "";
        value.Text = hit?.Value.ToString() ?? "";
        var groups = p.Hits.Select((h, i) => (h, i)).ToLookup(x => (x.h.Voice, x.h.Tick / Step), x => x.i);
        // The grid is rebuilt on every edit: keep the keyboard focus on the same step.
        var focusedAt = FocusedCell();
        rows.Children.Clear();
        labels.Children.Clear();
        var header = Row(MacText.T("Compás.Tiempo"));
        int columns = (p.Duration + Step - 1) / Step;
        var signature = p.Meter ?? DrumMeter.Factory(patterns.SelectedIndex);
        bool BarStart(int col) => col > 0 && col * Step % signature.BarTicks == 0;
        for (int col = 0; col < columns; col++)
        {
            int t = col * Step, phase = t % signature.BarTicks;
            string label = t + Step > p.Duration && phase == 0 ? $"+{p.Duration - t}"
                : phase % signature.BeatTicks == 0 ? $"{t / signature.BarTicks + 1}.{phase / signature.BeatTicks + 1}" : "·";
            if (BarStart(col)) header.Children.Add(BarRule());
            header.Children.Add(new TextBlock
            {
                Width = CellWidth + CellGap, Text = label, FontSize = 10.5, TextAlignment = TextAlignment.Center,
                Foreground = phase == 0 ? UiTheme.Text2 : UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        cells = new Button?[DrumBank.Voices.Length, columns];
        for (int voiceRow = 0; voiceRow < DrumBank.Voices.Length; voiceRow++)
        {
            int voice = DrumBank.Voices[voiceRow];
            var row = Row(Instruments[voiceRow]);
            for (int col = 0; col < columns; col++)
            {
                if (BarStart(col)) row.Children.Add(BarRule());
                var cell = Cell(p, voice, voiceRow, col, groups[(voice, col)].ToArray());
                cells[voiceRow, col] = cell;
                row.Children.Add(cell);
            }
        }
        if (focusedAt is var (fr, fc) && fr < cells.GetLength(0) && fc < cells.GetLength(1)) cells[fr, fc]?.Focus();
    }

    /// <summary>Row and column of the grid cell that has the keyboard focus, or null.</summary>
    (int Row, int Column)? FocusedCell()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Button { Name: { } name } || !name.StartsWith("DrumCell_", StringComparison.Ordinal)) return null;
        var parts = name.Split('_');
        return parts.Length == 3 && int.TryParse(parts[1], out int r) && int.TryParse(parts[2], out int c) ? (r, c) : null;
    }

    /// <summary>Arrows move between steps and voices, Home/End jump to the row ends; Space and Enter toggle through the cell's own click.</summary>
    void GridKey(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers != KeyModifiers.None || FocusedCell() is not var (row, col)) return;
        (int dr, int dc) = args.Key switch
        {
            Key.Left => (0, -1), Key.Right => (0, 1), Key.Up => (-1, 0), Key.Down => (1, 0),
            Key.Home => (0, -col), Key.End => (0, cells.GetLength(1)),
            _ => (0, 0),
        };
        if (args.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)) return;
        args.Handled = true;
        int r = Math.Clamp(row + dr, 0, cells.GetLength(0) - 1), c = Math.Clamp(col + dc, 0, cells.GetLength(1) - 1);
        if (cells[r, c] is { } target) { target.Focus(); target.BringIntoView(); }
    }

    HeaderMenu? cellMenu;

    /// <summary>The menu that asks which hit of a step to remove or edit, while it is open (odd/tasks/studio-custom-dropdowns.md S2).</summary>
    internal HeaderMenu? CellMenu => cellMenu is { IsOpen: true } ? cellMenu : null;

    void ShowCellMenu(Button cell, IReadOnlyList<HeaderMenuItem> items)
    {
        cellMenu?.Close();
        if (cell.Parent is not Panel host) return;
        var menu = new HeaderMenu(cell, items, MacText.T("Golpes"), PlacementMode.BottomEdgeAlignedLeft, 4);
        host.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => host.Children.Remove(menu.Popup));
        cellMenu = menu;
        menu.Open();
    }

    Button Cell(DrumPattern p, int voice, int voiceRow, int col, int[] indices)
    {
        int start = col * Step;
        bool chosen = indices.Contains(selected);
        var cell = new Button
        {
            Name = $"DrumCell_{voiceRow}_{col}", Width = CellWidth, Height = CellHeight, MinHeight = 0, MinWidth = 0, Margin = new Thickness(CellGap / 2.0),
            Padding = new Thickness(0), FontSize = 10, CornerRadius = new CornerRadius(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = indices.Length switch { 0 => "", 1 => p.Hits[indices[0]].Value >= AccentFrom ? "◆" : "●", _ => indices.Length.ToString() },
            // Empty: s1 + line; hit: s3 + tx2 border, tx dot; selected: amber with acc-ink dot (no amber for plain hits).
            Background = indices.Length == 0 ? UiTheme.Surface1 : chosen ? UiTheme.Accent : UiTheme.Surface3,
            Foreground = chosen ? UiTheme.AccentInk : UiTheme.Text,
            BorderBrush = indices.Length == 0 ? UiTheme.Line : chosen ? UiTheme.Accent : UiTheme.Text2, BorderThickness = new Thickness(1),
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
            // Which of the hits of this step: the app's HeaderMenu under the cell (the grid is rebuilt by the edit that follows).
            var verb = remove ? MacText.T("Quitar") : MacText.T("Editar");
            ShowCellMenu(cell, [.. indices.Select(index => new HeaderMenuItem($"{verb} · Tick {p.Hits[index].Tick} · {p.Hits[index].Value}", null, () => Choose(index, remove)))]);
        }
        cell.Click += (_, _) =>
        {
            if (indices.Length == 0)
            {
                Edit(() => { p.Hits.Add(new DrumHit(start, voice, NormalValue)); selected = p.Hits.Count - 1; });
                return;
            }
            Pick(true);
        };
        // "A" toggles the accent (velocity) of the step's only hit.
        cell.KeyDown += (_, args) =>
        {
            if (args.Key != Key.A || args.KeyModifiers != KeyModifiers.None || indices.Length != 1) return;
            args.Handled = true;
            int index = indices[0];
            Edit(() => { p.Hits[index] = p.Hits[index] with { Value = p.Hits[index].Value >= AccentFrom ? NormalValue : AccentValue }; selected = index; });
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
            Child = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Foreground = UiTheme.Text2 },
        });
        rows.Children.Add(row);
        return row;
    }

    /// <summary>The 1 px line2 rule drawn left of the first column of each bar.</summary>
    static Border BarRule() => new() { Width = 1, Background = UiTheme.Line2 };
}
