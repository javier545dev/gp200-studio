// The editor page of the "Conciertos" area (odd/tasks/concert-mode.md T3 / S4): one concert as a ConcertDraft. Left, its songs in order (drag a row, the
// up/down buttons or Alt+arrows reorder; "Añadir canciones…" picks from the songs files); right, the selected song's slot, notes and section order.
// Every change validates the draft with ConcertFile (ConcertStore.Validate: same rules and texts as the tools and the gateway) and shows the result;
// "Guardar" writes presets/concerts/<name>.json only when it is valid and never over another concert's file.
// "Añadir preset de la GP-200" (odd/tasks/concert-mode.md T8, S7) adds a preset that already sits in the pedal: picked from the pedal's slot names when connected,
// typed offline. Its row reads "45-B «Name» → 20-B" (or "· en su sitio"), warns when the source cannot be read, and its sections offer BASE and A-H (they
// are checked against the preset's own Scene bank when the concert is loaded).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;

namespace Gp200.Replica;

internal sealed partial class ConcertsAreaView
{
    const string DragPrefix = "concert-song:";

    ConcertDraft? draft;
    ConcertPlan? plan;
    string? planError;
    int selected = -1;

    TextBox? nameBox, firstSlotBox, slotBox, notesBox;
    TextBlock? validation, orderWarning, notesCount;
    ListBox? songList;
    Control? songsEmpty;
    StackPanel? detail, sectionsList;
    Border? sectionsNote;
    Button? sectionsReset, sectionAdd;
    readonly List<TextBlock> positions = [];

    // Pedal presets (T8): the last read of the pedal's slot names and the row texts that follow it.
    IReadOnlyList<PedalSlot>? pedalSlots;
    bool pedalRead, pedalConnected;
    readonly Dictionary<int, (TextBlock Title, TextBlock State)> pedalRows = [];
    TextBlock? pedalDetailTitle;
    static readonly string[] PedalSceneChoices = ["BASE", "A", "B", "C", "D", "E", "F", "G", "H"];

    readonly Button saveButton = AreaKit.Primary(AreaKit.IconButton(Icons.Save, MacText.T("Guardar"), "ConcertSave"));
    readonly Button loadButton = AreaKit.IconButton(Icons.Pedal, MacText.T("Cargar en la GP-200"), "ConcertLoad");
    readonly Button levelButton = AreaKit.IconButton(LevelIcon, MacText.T("Nivelar volumen"), "ConcertLevel");
    readonly TextBlock loadHint = new() { Name = "ConcertLoadHint", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    bool footerWired;

    // ---------- opening and closing ----------

    void OpenEditor(ConcertDraft concert)
    {
        draft = concert;
        selected = concert.Songs.Count > 0 ? 0 : -1;
        pedalRead = false;
        pedalSlots = null;
        if (!footerWired)
        {
            footerWired = true;
            saveButton.Click += (_, _) => Run(() => SaveAsync());
            loadButton.Click += (_, _) => Run(() => LoadAsync(draft?.Path));
            levelButton.Click += (_, _) => Run(() => LevelAsync(draft?.Path));
        }
        editorHost.Child = BuildEditor();
        editorHost.IsVisible = true;
        listPage.IsVisible = false;
        reloadButton.IsVisible = false;
        backButton.IsVisible = true;
        SetFooter(loadHint, loadButton, levelButton, saveButton);
        Populate();
        ReadPedalIfNeeded();
    }

    Control BuildEditor()
    {
        nameBox = new TextBox { Name = "ConcertName", Width = 340, MaxLength = ConcertFile.NameMax + 16 };
        Avalonia.Automation.AutomationProperties.SetName(nameBox, MacText.T("Nombre del concierto"));
        OnText(nameBox, () => Edited(() => draft!.Name = nameBox.Text ?? ""));
        firstSlotBox = new TextBox { Name = "ConcertFirstSlot", Width = 130, Watermark = "20-A" };
        Avalonia.Automation.AutomationProperties.SetName(firstSlotBox, MacText.T("Primera posición"));
        OnText(firstSlotBox, () => Edited(() => draft!.FirstSlot = firstSlotBox.Text ?? ""));
        var fields = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        fields.Children.Add(AreaKit.Field(MacText.T("Nombre"), nameBox));
        fields.Children.Add(AreaKit.Field(MacText.T("Primera posición"), firstSlotBox));
        var firstNote = new TextBlock
        {
            Text = MacText.T("Las canciones sin posición se reparten una tras otra desde aquí (p. ej. 20-A)."), FontSize = 11, Foreground = UiTheme.Text3,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6),
        };
        fields.Children.Add(firstNote);

        validation = new TextBlock { Name = "ConcertValidation", FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 18, VerticalAlignment = VerticalAlignment.Center };
        // S6: a warning only (amber), shown when the resolved slots are not consecutive in concert order.
        orderWarning = new TextBlock { Name = "ConcertOrderWarning", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Accent, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };

        songList = new ListBox { Name = "ConcertSongs", SelectionMode = SelectionMode.Single };
        Avalonia.Automation.AutomationProperties.SetName(songList, MacText.T("Canciones del concierto"));
        songList.SelectionChanged += (_, _) =>
        {
            if (painting) return;
            selected = songList.SelectedIndex;
            BuildDetail();
        };
        // Alt+Up / Alt+Down move the selected song (a plain arrow only moves the selection). Tunnel: the list would otherwise take the arrow first.
        songList.AddHandler(InputElement.KeyDownEvent, (object? _, KeyEventArgs e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down) || selected < 0) return;
            e.Handled = true;
            MoveSong(selected, selected + (e.Key == Key.Up ? -1 : 1), focus: null);
            songList.Focus();
        }, RoutingStrategies.Tunnel);
        songsEmpty = new TextBlock
        {
            Name = "ConcertSongsEmpty", Text = MacText.T("Añade canciones de tus archivos de canciones (presets/songs)."), FontSize = 11.5, Foreground = UiTheme.Text2,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260,
        };
        var add = AreaKit.Small(AreaKit.IconButton(PlusIcon, MacText.T("Añadir canciones…"), "ConcertAddSongs"));
        add.Click += (_, _) => Run(AddSongsAsync);
        var addPedal = AreaKit.Small(AreaKit.IconButton(Icons.Pedal, MacText.T("Añadir preset de la GP-200"), "ConcertAddPedal"));
        addPedal.Click += (_, _) => Run(AddPedalAsync);
        ToolTip.SetTip(addPedal, MacText.T("Usa un preset que ya está en la GP-200: conectada eliges por su nombre, sin conexión escribes la posición."));
        var adds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        adds.Children.Add(addPedal);
        adds.Children.Add(add);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 40 };
        var cap = AreaKit.SectionLabel(MacText.T("Canciones"));
        cap.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(cap);
        Grid.SetColumn(adds, 1);
        head.Children.Add(adds);
        var rows = new Grid();
        rows.Children.Add(songList);
        rows.Children.Add(songsEmpty);
        var left = new DockPanel();
        var headBorder = new Border { Child = head, Padding = new Thickness(12, 0), BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(headBorder, Dock.Top);
        left.Children.Add(headBorder);
        left.Children.Add(rows);

        detail = new StackPanel { Name = "SongDetail", Spacing = 12 };
        var right = AreaKit.Panel(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = detail });

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,430") };
        columns.Children.Add(AreaKit.TablePanel(left));
        Grid.SetColumn(right, 2);
        columns.Children.Add(right);

        var page = new Grid { Name = "ConcertEditor", RowDefinitions = new RowDefinitions("Auto,8,Auto,4,Auto,12,*") };
        page.Children.Add(fields);
        Grid.SetRow(validation, 2);
        page.Children.Add(validation);
        Grid.SetRow(orderWarning, 4);
        page.Children.Add(orderWarning);
        Grid.SetRow(columns, 6);
        page.Children.Add(columns);
        return page;
    }

    /// <summary>Puts the draft into the controls (opening, and after a save that made the typed values canonical).</summary>
    void Populate()
    {
        if (draft is null || nameBox is null || firstSlotBox is null) return;
        painting = true;
        nameBox.Text = draft.Name;
        firstSlotBox.Text = draft.FirstSlot;
        painting = false;
        RebuildSongs();
        BuildDetail();
        Revalidate();
    }

    /// <summary>Runs <paramref name="changed"/> whenever the box's text changes (the property change is synchronous; TextChanged is not).</summary>
    static void OnText(TextBox box, Action changed) => box.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) changed(); };

    /// <summary>A typed change: stores it in the draft and validates again (nothing while the controls are being filled in).</summary>
    void Edited(Action apply)
    {
        if (painting || draft is null) return;
        apply();
        Revalidate();
    }

    // ---------- validation ----------

    void Revalidate()
    {
        if (draft is null || store is null || validation is null) return;
        try
        {
            plan = store.Validate(draft);
            planError = null;
        }
        catch (Exception error) when (error is ConcertException or IOException or UnauthorizedAccessException)
        {
            plan = null;
            planError = error.Message;
        }
        validation.Text = planError ?? string.Format(MacText.T("Concierto válido: {0}."), SongCount(draft.Songs.Count));
        validation.Foreground = planError is null ? UiTheme.Live : UiTheme.Danger;
        if (orderWarning is not null)
        {
            orderWarning.Text = plan is { } resolved ? ConcertOrder.Warning(resolved) ?? "" : "";
            orderWarning.IsVisible = orderWarning.Text.Length > 0;
        }
        for (int i = 0; i < positions.Count && i < draft.Songs.Count; i++) positions[i].Text = PositionOf(i);
        RepaintPedalRows();
        UpdateSlotPlaceholder();
        UpdateSectionsHeader();
        UpdateEditorButtons();
        SetSubtitle(string.Join(" · ", draft.Path is { } file ? $"{ConcertStore.RelativeFolder}/{Path.GetFileName(file)}" : MacText.T("concierto nuevo"), SongCount(draft.Songs.Count))
            + (draft.Dirty || draft.IsNew ? " " + MacText.T("(sin guardar)") : ""));
    }

    /// <summary>The position the song will get: the resolved one when the concert is valid, else what was typed, else "?".</summary>
    string PositionOf(int index)
    {
        if (plan is { } valid && index < valid.Songs.Count) return valid.Songs[index].Position;
        string typed = draft!.Songs[index].Slot.Trim();
        return typed.Length > 0 ? typed : "?";
    }

    void UpdateEditorButtons()
    {
        if (draft is null) return;
        saveButton.IsEnabled = !busy && planError is null && (draft.Dirty || draft.IsNew);
        string hint = !host.Connected ? MacText.T("Conecta la GP-200 para cargar el concierto.")
            : planError is not null ? MacText.T("El concierto no es válido: corrige los errores antes de cargarlo.")
            : draft.Dirty || draft.IsNew ? MacText.T("Guarda el concierto antes de cargarlo.")
            : "";
        loadButton.IsEnabled = !busy && hint.Length == 0;
        string levelHint = !host.Connected ? MacText.T("Conecta la GP-200 para nivelar el volumen.")
            : planError is not null ? MacText.T("El concierto no es válido: corrige los errores antes de nivelarlo.")
            : draft.Dirty || draft.IsNew ? MacText.T("Guarda el concierto antes de nivelarlo.")
            : "";
        levelButton.IsEnabled = !busy && levelHint.Length == 0;
        ToolTip.SetTip(levelButton, levelHint.Length > 0 ? levelHint : LevelTip);
        loadHint.Text = hint;
        ToolTip.SetTip(loadButton, hint.Length > 0 ? hint : MacText.T("Carga las canciones del concierto en la GP-200 (pide confirmación antes de escribir)."));
    }

    // ---------- saving ----------

    /// <summary>Writes the concert: validates first and refuses to overwrite another concert's file. True when it was written.</summary>
    internal Task<bool> SaveAsync()
    {
        if (draft is null || store is null) return Task.FromResult(false);
        try
        {
            string path = store.Save(draft);
            Populate();
            SetStatus(string.Format(MacText.T("Guardado en {0}"), $"{ConcertStore.RelativeFolder}/{Path.GetFileName(path)}"));
            return Task.FromResult(true);
        }
        catch (Exception error) when (error is ConcertException or ConcertStoreException or IOException or UnauthorizedAccessException)
        {
            SetStatus(error.Message, error: true);
            Revalidate();
            return Task.FromResult(false);
        }
    }

    // ---------- the songs ----------

    async Task AddSongsAsync()
    {
        if (draft is null || catalog is null) return;
        var picks = await PickSongs(catalog);
        if (picks.Count == 0) return;
        int first = draft.Songs.Count;
        foreach (var pick in picks) draft.Songs.Add(new DraftSong(pick.SongsFile, pick.Song));
        selected = first;
        RebuildSongs();
        BuildDetail();
        Revalidate();
    }

    // ---------- pedal presets (T8, S7) ----------

    /// <summary>
    /// "Añadir preset de la GP-200": connected, the pedal's slot names are read (one read, nothing written) and the picker lists them; offline, or when the read
    /// gives nothing, the picker asks for a typed position. The chosen slots become pedal entries at the end of the list.
    /// </summary>
    internal async Task AddPedalAsync()
    {
        if (draft is null) return;
        IReadOnlyList<PedalSlot>? slots = null;
        if (host.Connected)
        {
            try { slots = await host.ReadPedalSlotsAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException) { SetStatus(string.Format(MacText.T("No se pudo completar: {0}"), error.Message), error: true); }
            pedalRead = true;
            pedalSlots = slots;
            if (slots is null) SetStatus(MacText.T("No se pudieron leer los presets de la GP-200 ahora: escribe la posición."), error: true);
        }
        var chosen = await PickPedal(slots);
        if (chosen.Count == 0) { RepaintPedalRows(); return; }
        int first = draft.Songs.Count;
        foreach (int slot in chosen) draft.Songs.Add(new DraftSong("", "") { PedalSlot = ConcertFile.PositionLabel(slot) });
        selected = first;
        RebuildSongs();
        BuildDetail();
        Revalidate();
    }

    /// <summary>Reads the pedal's slot names once per connection while the open concert has pedal entries (the rows show their names and warn about unreadable sources).</summary>
    void ReadPedalIfNeeded()
    {
        if (pedalRead || busy || !host.Connected || draft is null || !draft.Songs.Any(s => s.IsPedal)) return;
        Run(ReadPedalAsync);
    }

    async Task ReadPedalAsync()
    {
        pedalRead = true;
        try { pedalSlots = await host.ReadPedalSlotsAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException) { pedalSlots = null; }
        RepaintPedalRows();
    }

    /// <summary>The source of a pedal entry as its canonical position when it parses, else as typed ("?" when nothing).</summary>
    static string SourceLabel(DraftSong song)
    {
        if (ConcertDraft.TryParsePosition(song.PedalSlot ?? "", out int slot)) return ConcertFile.PositionLabel(slot);
        return (song.PedalSlot ?? "").Trim() is { Length: > 0 } typed ? typed : "?";
    }

    /// <summary>The preset name the pedal has at the source of a pedal entry; null without a read, for an empty slot or a position that does not parse.</summary>
    string? PedalNameOf(DraftSong song) =>
        pedalSlots is { } slots && ConcertDraft.TryParsePosition(song.PedalSlot ?? "", out int source) && slots.FirstOrDefault(s => s.Slot == source) is { Empty: false } found
            && found.Name.Trim() is { Length: > 0 } name ? name : null;

    /// <summary>"45-B «Name»" (or just the position while the name is not known).</summary>
    string PedalHead(DraftSong song) => PedalNameOf(song) is { } name ? $"{SourceLabel(song)} «{name}»" : SourceLabel(song);

    bool IsInPlace(int index)
    {
        if (plan is { } valid && index < valid.Songs.Count) return valid.Songs[index].InPlace;
        var song = draft!.Songs[index];
        return ConcertDraft.TryParsePosition(song.PedalSlot ?? "", out int source) && ConcertDraft.TryParsePosition(song.Slot, out int target) && source == target;
    }

    /// <summary>"45-B «Name» → 20-B", or "45-B «Name» · en su sitio" when the preset stays where it is.</summary>
    string PedalTitle(int index) =>
        PedalHead(draft!.Songs[index]) + (IsInPlace(index) ? " · " + MacText.T("en su sitio") : " → " + PositionOf(index));

    /// <summary>What the row says about the source: fine, not checked (offline), or a warning (empty slot, unreadable).</summary>
    (string Text, bool Warning) PedalState(DraftSong song)
    {
        string label = SourceLabel(song);
        if (!host.Connected) return (MacText.T("Preset de la GP-200 (sin comprobar: sin conexión)"), false);
        if (!pedalRead) return (MacText.T("Preset de la GP-200 (leyendo…)"), false);
        if (pedalSlots is null) return (string.Format(MacText.T("No se pudo leer {0} en la GP-200 ahora."), label), true);
        if (ConcertDraft.TryParsePosition(song.PedalSlot ?? "", out int source) && pedalSlots.FirstOrDefault(s => s.Slot == source) is not { Empty: false })
            return (string.Format(MacText.T("{0} está vacía en la GP-200: no hay nada que usar."), label), true);
        return (MacText.T("Preset de la GP-200"), false);
    }

    void PaintPedalRow(int index)
    {
        if (draft is null || index >= draft.Songs.Count || !draft.Songs[index].IsPedal || !pedalRows.TryGetValue(index, out var texts)) return;
        texts.Title.Text = PedalTitle(index);
        var (state, warning) = PedalState(draft.Songs[index]);
        texts.State.Text = state;
        texts.State.Foreground = warning ? UiTheme.Danger : UiTheme.Text3;
    }

    void RepaintPedalRows()
    {
        if (draft is null) return;
        foreach (int index in pedalRows.Keys) PaintPedalRow(index);
        if (pedalDetailTitle is not null && selected >= 0 && selected < draft.Songs.Count && draft.Songs[selected].IsPedal)
            pedalDetailTitle.Text = PedalHead(draft.Songs[selected]);
    }

    internal void RemoveSong(int index)
    {
        if (draft is null || index < 0 || index >= draft.Songs.Count) return;
        draft.Songs.RemoveAt(index);
        selected = Math.Min(selected, draft.Songs.Count - 1);
        RebuildSongs();
        BuildDetail();
        Revalidate();
    }

    /// <summary>Moves a song to a position and keeps it selected; <paramref name="focus"/> names the row button to give the keyboard focus back to (the row is rebuilt).</summary>
    internal bool MoveSong(int from, int to, string? focus = null)
    {
        if (draft is null || !draft.Move(from, to)) return false;
        selected = to;
        RebuildSongs();
        BuildDetail();
        Revalidate();
        if (focus is not null) Dispatcher.UIThread.Post(() => FocusRowButton(to, focus));
        return true;
    }

    void FocusRowButton(int index, string name)
    {
        if (songList is null || index < 0 || index >= songList.Items.Count) return;
        Button? button = null;
        if ((songList.Items[index] as ListBoxItem)?.Content is Visual row) button = row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name);
        (button is { IsEnabled: true } ? (Control)button : songList).Focus();
    }

    /// <summary>The text a dragged song carries.</summary>
    internal string DragPayload(int index) => $"{DragPrefix}{index}";

    /// <summary>A song dropped on the row at <paramref name="target"/>: moves it there. False for anything that is not one of this list's songs.</summary>
    internal bool DropSong(int target, string? payload)
    {
        if (payload is null || !payload.StartsWith(DragPrefix, StringComparison.Ordinal) || !int.TryParse(payload[DragPrefix.Length..], out int from)) return false;
        return MoveSong(from, target);
    }

    void RebuildSongs()
    {
        if (draft is null || songList is null || songsEmpty is null) return;
        painting = true;
        songList.Items.Clear();
        positions.Clear();
        pedalRows.Clear();
        for (int i = 0; i < draft.Songs.Count; i++)
            songList.Items.Add(new ListBoxItem { Content = SongRow(i), Height = double.NaN, MinHeight = 50, Padding = new Thickness(4, 2) });
        if (selected >= draft.Songs.Count) selected = draft.Songs.Count - 1;
        songList.SelectedIndex = selected;
        painting = false;
        songsEmpty.IsVisible = draft.Songs.Count == 0;
    }

    Border SongRow(int index)
    {
        var song = draft!.Songs[index];
        var info = song.IsPedal ? null : catalog?.Find(song.SongsFile, song.Song);
        var grip = AreaKit.Icon(GripIcon, 14, UiTheme.Text3);
        grip.VerticalAlignment = VerticalAlignment.Center;
        var number = new TextBlock { Text = (index + 1).ToString(), Foreground = UiTheme.Text3, FontSize = 11.5, Width = 24, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var titleText = new TextBlock { Name = "SongTitle", Text = info?.Title ?? song.Song, Foreground = UiTheme.Text, FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Children.Add(titleText);
        if (song.IsPedal)
        {
            var state = new TextBlock { Name = "PedalState", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            pedalRows[index] = (titleText, state);
            PaintPedalRow(index);
            title.Children.Add(state);
        }
        else
            title.Children.Add(info is null
                ? new TextBlock { Text = MacText.T("canción no encontrada"), Foreground = UiTheme.Danger, FontSize = 11 }
                : new TextBlock { Text = $"{Path.GetFileName(song.SongsFile)} · {info.File}", Foreground = UiTheme.Text3, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        var position = new TextBlock { Name = "SongPosition", Text = PositionOf(index), Foreground = UiTheme.Text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, FontFeatures = [FontFeature.Parse("tnum")] };
        positions.Add(position);
        var chip = AreaKit.ChipBorder(position);
        var up = RowButton("SongUp", ArrowGlyph(true), MacText.T("Subir canción"), index > 0, () => MoveSong(index, index - 1, "SongUp"));
        var down = RowButton("SongDown", ArrowGlyph(false), MacText.T("Bajar canción"), index < draft.Songs.Count - 1, () => MoveSong(index, index + 1, "SongDown"));
        var remove = RowButton("SongRemove", RemoveIcon, MacText.T("Quitar canción"), true, () => RemoveSong(index));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        Control[] cells = [grip, number, title, chip, up, down, remove];
        for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }
        var row = new Border
        {
            Name = "ConcertSongRow", Tag = index, Child = grid, Padding = new Thickness(4, 0), BorderThickness = new Thickness(0, 2, 0, 0), BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent, Classes = { "concert-row" },
        };
        WireDrag(row);
        return row;
    }

    static string ArrowGlyph(bool up) => up ? Icons.ArrowUp : Icons.ArrowDown;

    static Button RowButton(string name, string icon, string label, bool enabled, Action click)
    {
        var button = UiButtons.IconOnly(ButtonKind.Small, icon, 14);
        button.Name = name;
        button.IsEnabled = enabled;
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Drag a row onto another to move it there. A press is a click until the pointer travels <see cref="DragThreshold"/>, so selecting a row is never swallowed.</summary>
    void WireDrag(Border row)
    {
        DragDrop.SetAllowDrop(row, true);
        DragCursor.Apply(row);
        Point? pressedAt = null;
        bool dragging = false;
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) { pressedAt = e.GetPosition(row); dragging = false; }
        };
        row.PointerMoved += async (_, e) =>
        {
            if (pressedAt is not Point origin || dragging || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            var now = e.GetPosition(row);
            if (Math.Abs(now.X - origin.X) < DragThreshold && Math.Abs(now.Y - origin.Y) < DragThreshold) return;
            pressedAt = null;
            dragging = true;
            try { await BeginDrag(e, (int)row.Tag!); }
            catch (Exception error) when (error is not OutOfMemoryException) { SetStatus(string.Format(MacText.T("No se pudo completar: {0}"), error.Message), error: true); }
            finally { dragging = false; }
        };
        row.PointerReleased += (_, _) => pressedAt = null;
        row.PointerCaptureLost += (_, _) => pressedAt = null;
        row.AddHandler(DragDrop.DragEnterEvent, (_, _) => row.Classes.Add("drop"));
        row.AddHandler(DragDrop.DragLeaveEvent, (_, _) => row.Classes.Remove("drop"));
        row.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetText()?.StartsWith(DragPrefix, StringComparison.Ordinal) == true ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        });
        row.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            row.Classes.Remove("drop");
            if (DropSong((int)row.Tag!, e.DataTransfer.TryGetText())) e.Handled = true;
        });
    }

    // ---------- the selected song ----------

    void BuildDetail()
    {
        if (detail is null || draft is null) return;
        detail.Children.Clear();
        slotBox = notesBox = null;
        notesCount = null;
        sectionsList = null;
        sectionsNote = null;
        sectionsReset = sectionAdd = null;
        if (selected < 0 || selected >= draft.Songs.Count)
        {
            detail.Children.Add(new TextBlock
            {
                Name = "SongDetailHint", Text = MacText.T("Elige una canción para editar su posición, sus notas y el orden de sus escenas."), FontSize = 11.5,
                Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        var song = draft.Songs[selected];
        var info = song.IsPedal ? null : catalog?.Find(song.SongsFile, song.Song);
        pedalDetailTitle = null;
        painting = true;
        try
        {
            if (song.IsPedal)
            {
                pedalDetailTitle = new TextBlock { Name = "SongDetailTitle", Text = PedalHead(song), FontSize = 15, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
                detail.Children.Add(pedalDetailTitle);
                detail.Children.Add(new TextBlock
                {
                    Text = MacText.T("Preset que ya está en la GP-200: al cargar el concierto se copia, con sus escenas, a la posición de abajo."), FontSize = 11, Foreground = UiTheme.Text3,
                    TextWrapping = TextWrapping.Wrap,
                });
                var source = new TextBox { Name = "PedalSource", Text = song.PedalSlot ?? "", Watermark = "45-B" };
                Avalonia.Automation.AutomationProperties.SetName(source, MacText.T("Preset de la GP-200 (origen)"));
                OnText(source, () => Edited(() => song.PedalSlot = source.Text ?? ""));
                detail.Children.Add(AreaKit.Field(MacText.T("Preset de la GP-200 (origen)"), source, MacText.T("Escribe por ejemplo 45-B o un número 0-255. Si es igual a la posición de abajo, se usa en su sitio.")));
            }
            else
            {
                detail.Children.Add(new TextBlock { Name = "SongDetailTitle", Text = info?.Title ?? song.Song, FontSize = 15, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis });
                detail.Children.Add(new TextBlock { Text = $"{song.SongsFile} · {song.Song}", FontSize = 11, Foreground = UiTheme.Text3, TextTrimming = TextTrimming.CharacterEllipsis });
                if (info is null)
                    detail.Children.Add(AreaKit.Notice(MacText.T("La canción ya no está en su archivo de canciones: quítala o cámbiala por otra."), onBackground: true));
            }

            slotBox = new TextBox { Name = "SongSlot", Text = song.Slot };
            Avalonia.Automation.AutomationProperties.SetName(slotBox, MacText.T("Posición en la GP-200"));
            OnText(slotBox, () => Edited(() => song.Slot = slotBox.Text ?? ""));
            detail.Children.Add(AreaKit.Field(MacText.T("Posición en la GP-200"), slotBox, MacText.T("Vacía = automática. Escribe por ejemplo 20-A o un número 0-255.")));

            notesBox = new TextBox
            {
                Name = "SongNotes", Text = song.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = ConcertFile.NotesMax,
                Height = 96, MinHeight = 96, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(9, 6),
            };
            Avalonia.Automation.AutomationProperties.SetName(notesBox, MacText.T("Notas"));
            notesCount = new TextBlock { Name = "SongNotesCount", FontSize = 11, Foreground = UiTheme.Text3, HorizontalAlignment = HorizontalAlignment.Right, Text = $"{song.Notes.Length} / {ConcertFile.NotesMax}" };
            OnText(notesBox, () =>
            {
                notesCount.Text = $"{(notesBox.Text ?? "").Length} / {ConcertFile.NotesMax}";
                Edited(() => song.Notes = notesBox.Text ?? "");
            });
            var notes = new StackPanel { Spacing = 3 };
            notes.Children.Add(notesBox);
            notes.Children.Add(notesCount);
            detail.Children.Add(AreaKit.Field(MacText.T("Notas"), notes, MacText.T("Texto para el escenario: se muestra en «En vivo».")));

            detail.Children.Add(AreaKit.SectionLabel(MacText.T("Escenas")));
            sectionsNote = new Border { Name = "SectionsNote", Child = new TextBlock { FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap } };
            detail.Children.Add(sectionsNote);
            sectionsList = new StackPanel { Name = "SectionsList", Spacing = 6 };
            detail.Children.Add(sectionsList);
            sectionAdd = AreaKit.Small(AreaKit.IconButton(PlusIcon, MacText.T("Añadir sección"), "SectionAdd"));
            sectionsReset = AreaKit.Small(AreaKit.IconButton(Icons.Undo, MacText.T("Restablecer"), "SectionsReset"));
            sectionAdd.Click += (_, _) => AddSection();
            sectionsReset.Click += (_, _) => ResetSections();
            detail.Children.Add(AreaKit.Actions(false, sectionAdd, sectionsReset));
            BuildSections();
        }
        finally { painting = false; }
        UpdateSlotPlaceholder();
    }

    void UpdateSlotPlaceholder()
    {
        if (slotBox is null || selected < 0) return;
        slotBox.Watermark = plan is { } valid && selected < valid.Songs.Count ? string.Format(MacText.T("Automática: {0}"), valid.Songs[selected].Position) : MacText.T("Automática");
    }

    // ---------- the selected song's sections ----------

    CatalogSong? InfoOf(DraftSong song) => catalog?.Find(song.SongsFile, song.Song);

    /// <summary>The sections the concert uses for the song: its own list, else the song's scenes (ConcertFile's default).</summary>
    IReadOnlyList<DraftSection> EffectiveSections(DraftSong song) =>
        song.Sections ?? (song.IsPedal ? [] : [.. (InfoOf(song)?.DefaultSections ?? [new CatalogSection("BASE", "BASE")]).Select(s => new DraftSection(s.Label, s.Scene))]);

    /// <summary>The scenes a section can ask for: the song's own (and BASE), or for a pedal preset BASE and A-H (checked against its bank when the concert is loaded).</summary>
    IReadOnlyList<string> SceneChoicesOf(DraftSong song) => song.IsPedal ? PedalSceneChoices : InfoOf(song)?.SceneChoices ?? ["BASE"];

    /// <summary>The concert's own list for the song; the first edit copies the default into it.</summary>
    List<DraftSection> CustomSections(DraftSong song) => song.Sections ??= [.. EffectiveSections(song)];

    void BuildSections()
    {
        if (draft is null || sectionsList is null || selected < 0 || selected >= draft.Songs.Count) return;
        var song = draft.Songs[selected];
        var choices = SceneChoicesOf(song);
        var sections = EffectiveSections(song);
        bool wasPainting = painting;
        painting = true;
        sectionsList.Children.Clear();
        for (int j = 0; j < sections.Count; j++)
        {
            int at = j;
            var section = sections[j];
            var label = new TextBox { Name = "SectionLabel", Text = section.Label, MaxLength = ConcertFile.LabelMax };
            Avalonia.Automation.AutomationProperties.SetName(label, MacText.T("Nombre de la sección"));
            OnText(label, () => Edited(() => CustomSections(song)[at].Label = label.Text ?? ""));
            var items = choices.Contains(section.Scene) ? choices : [.. choices, section.Scene];
            var scene = new ComboBox { Name = "SectionScene", ItemsSource = items.ToList(), SelectedItem = section.Scene, Width = 104 };
            Avalonia.Automation.AutomationProperties.SetName(scene, MacText.T("Escena"));
            scene.SelectionChanged += (_, _) =>
            {
                if (scene.SelectedItem is string chosen) Edited(() => CustomSections(song)[at].Scene = chosen);
            };
            var up = RowButton("SectionUp", ArrowGlyph(true), MacText.T("Subir sección"), j > 0, () => MoveSection(at, at - 1));
            var down = RowButton("SectionDown", ArrowGlyph(false), MacText.T("Bajar sección"), j < sections.Count - 1, () => MoveSection(at, at + 1));
            var remove = RowButton("SectionRemove", RemoveIcon, MacText.T("Quitar sección"), sections.Count > ConcertFile.MinSections, () => RemoveSection(at));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 6 };
            Control[] cells = [label, scene, up, down, remove];
            for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }
            sectionsList.Children.Add(new Border { Name = "SectionRow", Tag = j, Child = grid });
        }
        painting = wasPainting;
        UpdateSectionsHeader();
    }

    void UpdateSectionsHeader()
    {
        if (draft is null || sectionsNote is null || selected < 0 || selected >= draft.Songs.Count) return;
        var song = draft.Songs[selected];
        bool custom = song.Sections is not null;
        ((TextBlock)sectionsNote.Child!).Text = song.IsPedal
            ? custom ? MacText.T("Orden propio de este concierto: cada sección elige BASE o una escena A-H del preset (se comprueba al cargar el concierto).")
                : MacText.T("Sin secciones: el concierto usa el preset tal cual. Añade secciones (BASE o A-H) para fijar el orden de sus escenas.")
            : custom
                ? MacText.T("Orden propio de este concierto: cada sección elige una escena de la canción.")
                : MacText.T("Usa las escenas de la canción (por defecto). Cambia algo para fijar tu propio orden.");
        if (sectionsReset is not null) sectionsReset.IsEnabled = custom;
        if (sectionAdd is not null) sectionAdd.IsEnabled = EffectiveSections(song).Count < ConcertFile.MaxSections;
    }

    void MoveSection(int from, int to)
    {
        if (draft is null || selected < 0) return;
        var list = CustomSections(draft.Songs[selected]);
        if (from == to || to < 0 || to >= list.Count) return;
        (list[from], list[to]) = (list[to], list[from]);
        BuildSections();
        Revalidate();
    }

    void RemoveSection(int index)
    {
        if (draft is null || selected < 0) return;
        var list = CustomSections(draft.Songs[selected]);
        if (list.Count <= ConcertFile.MinSections || index < 0 || index >= list.Count) return;
        list.RemoveAt(index);
        BuildSections();
        Revalidate();
    }

    /// <summary>A new section takes the first scene of the song the list does not use yet (BASE when all are used), named like the song's scene.</summary>
    void AddSection()
    {
        if (draft is null || selected < 0) return;
        var song = draft.Songs[selected];
        var list = CustomSections(song);
        if (list.Count >= ConcertFile.MaxSections) return;
        var info = InfoOf(song);
        string scene = SceneChoicesOf(song).FirstOrDefault(choice => list.All(s => s.Scene != choice)) ?? "BASE";
        list.Add(new DraftSection(info?.Scenes.FirstOrDefault(s => s.Id == scene)?.Label ?? scene, scene));
        BuildSections();
        Revalidate();
    }

    void ResetSections()
    {
        if (draft is null || selected < 0) return;
        draft.Songs[selected].Sections = null;
        BuildSections();
        Revalidate();
    }
}
