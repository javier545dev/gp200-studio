// "Conciertos" rail area (odd/tasks/concert-mode.md T3 / S4): plan a concert as an ordered list of songs of the songs files, each with its pedal slot, stage
// notes and the order of its scenes, saved as presets/concerts/<name>.json (format: presets/concerts/README.md, rules and error texts: Ai/Concert/ConcertFile).
//  - The list page shows every concert file with its name, song count and the validation error, and creates, renames and deletes them.
//  - The editor page (ConcertsAreaView.Editor.cs) edits one concert: add songs from the library, remove, reorder (drag, or the up/down buttons and Alt+arrows),
//    slot, notes and sections per song, validation with ConcertFile's own texts before anything is written.
// It works offline: it only reads and writes files of the repository. "Cargar en la GP-200" hands the saved file to the host (EditorWindow, which owns the
// connection and the guarded write); this view never opens MIDI, and the tests replace the host and the dialogs.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;

namespace Gp200.Replica;

/// <summary>What the concerts area needs from the main window.</summary>
internal interface IConcertsHost
{
    /// <summary>The repository root (the folder that holds presets/), or null when the app does not run from a checkout.</summary>
    string? RepoRoot { get; }
    /// <summary>True while a GP-200 is connected: only then a concert can be loaded.</summary>
    bool Connected { get; }
    /// <summary>Writes the saved concert file to the pedal (the host asks for the confirmation and takes the backup).</summary>
    Task LoadConcertAsync(string path);
    /// <summary>
    /// The pedal's slot names (one read of the 256 slots, nothing written) for "Añadir preset de la GP-200" and the pedal rows; null when no pedal is
    /// connected or the read cannot run now. Without an answer the area works from the typed positions.
    /// </summary>
    Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync() => Task.FromResult<IReadOnlyList<PedalSlot>?>(null);
    /// <summary>
    /// "Nivelar volumen" (odd/tasks/live-studio-ideas.md T2, S1): opens the leveler over the slots of the saved concert file; the host owns the audition, the one
    /// confirmation, the backup and the write. A host without the leveler does nothing.
    /// </summary>
    Task LevelConcertAsync(string path) => Task.CompletedTask;
}

internal sealed partial class ConcertsAreaView : AreaView
{
    internal const string WindowKey = "ConcertsWindow";

    /// <summary>Rail icon (viewBox 24, stroke 1.6): a ticket.</summary>
    internal const string Icon = "M3 9V7.5A1.5 1.5 0 0 1 4.5 6h15A1.5 1.5 0 0 1 21 7.5V9a3 3 0 0 0 0 6v1.5a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 16.5V15a3 3 0 0 0 0-6zM14.5 6v12";

    /// <summary>The pointer has to travel this far (px, either axis) before a press on a song row becomes a drag.</summary>
    internal const double DragThreshold = 4;

    // 16-px line icons (viewBox 16, stroke 1.5) the shared set lacks.
    const string PlusIcon = "M8 3v10M3 8h10", BackIcon = "M13 8H4M7.5 4.5L4 8l3.5 3.5", RemoveIcon = "M4 4l8 8M12 4l-8 8", GripIcon = "M4 5h8M4 8h8M4 11h8";
    // "Nivelar volumen": two slider tracks with their knobs.
    const string LevelIcon = "M2.5 5h11M2.5 11h11M6 3v4M10 9v4";
    const string PencilIcon = "M10.5 2.5l3 3-7.5 7.5H3v-3z", RenameIcon = "M5 3h6M5 13h6M8 3v10", TrashIcon = "M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5";

    IConcertsHost host;
    readonly ConcertStore? store;
    readonly ConcertCatalog? catalog;
    Task pending = Task.CompletedTask;
    bool busy, painting;
    DispatcherTimer? timer;

    // list page
    readonly ListBox concertList = new() { Name = "ConcertList", SelectionMode = SelectionMode.Single };
    readonly Border listEmpty = new() { Name = "ConcertsEmpty" };
    readonly Control listPage;
    readonly Border editorHost = new() { Name = "ConcertEditorHost" };
    readonly Button reloadButton, backButton, newButton, editButton, renameButton, deleteButton, listLoadButton, listLevelButton;
    readonly TextBlock listHint = new() { Name = "ConcertListHint", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    IReadOnlyList<ConcertSummary> summaries = [];

    // Dialogs and the drag, replaceable by the tests (a headless run has no operating system dialogs or drag behind it).
    internal Func<string, string, Func<string, string?>, Task<string?>> AskName { get; set; }
    /// <summary>Title, message and the confirm button's text; true when the user confirms.</summary>
    internal Func<string, string, string, Task<bool>> Confirm { get; set; }
    internal Func<ConcertCatalog, Task<IReadOnlyList<SongPick>>> PickSongs { get; set; }
    /// <summary>The pedal presets to add (odd/tasks/concert-mode.md T8): given the pedal's slot names, or null to ask for a typed position; the chosen slots (0-255).</summary>
    internal Func<IReadOnlyList<PedalSlot>?, Task<IReadOnlyList<int>>> PickPedal { get; set; }
    /// <summary>Starts the operating system drag of the song at an index.</summary>
    internal Func<PointerEventArgs, int, Task> BeginDrag { get; set; }

    /// <summary>The window's connection and loader; tests replace it.</summary>
    internal IConcertsHost Host { get => host; set => host = value; }

    /// <summary>Completes when the last action started from a button has finished (tests await it).</summary>
    internal Task IdleForTest => pending;

    internal ConcertsAreaView(IConcertsHost host)
        : base(MacText.T("Conciertos"), "", 1100, 680)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Conciertos");
        MinWidth = 860;
        MinHeight = 480;
        if (host.RepoRoot is { } root)
        {
            store = new ConcertStore(root);
            catalog = new ConcertCatalog(root);
        }

        AskName = async (title, current, validate) =>
        {
            var dialog = new ConcertNameDialog(title, current, validate);
            await dialog.ShowDialog(OwnerWindow);
            return dialog.Result;
        };
        Confirm = (title, message, confirm) => ConcertConfirmDialog.AskAsync(OwnerWindow, title, message, confirm);
        PickSongs = async songs =>
        {
            var dialog = new ConcertSongPicker(songs);
            await dialog.ShowDialog(OwnerWindow);
            return dialog.Result;
        };
        PickPedal = async slots =>
        {
            var dialog = new ConcertPedalPicker(slots);
            await dialog.ShowDialog(OwnerWindow);
            return dialog.Result;
        };
        BeginDrag = static async (e, index) =>
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText($"{DragPrefix}{index}"));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        };

        var drop = new Style(x => x.OfType<Border>().Class("concert-row").Class("drop"));
        drop.Setters.Add(new Setter(Border.BackgroundProperty, UiTheme.Surface3));
        drop.Setters.Add(new Setter(Border.BorderBrushProperty, UiTheme.Accent));
        Styles.Add(drop);

        reloadButton = AreaKit.ReloadButton("ConcertsReload");
        reloadButton.Click += (_, _) => Reload();
        backButton = AreaKit.IconButton(BackIcon, MacText.T("Conciertos"), "ConcertBack");
        backButton.Click += (_, _) => Run(BackAsync);
        backButton.IsVisible = false;
        AddHeaderAction(reloadButton);
        AddHeaderAction(backButton);

        newButton = AreaKit.Primary(AreaKit.IconButton(PlusIcon, MacText.T("Nuevo concierto"), "ConcertNew"));
        editButton = AreaKit.IconButton(PencilIcon, MacText.T("Editar"), "ConcertEdit");
        renameButton = AreaKit.IconButton(RenameIcon, MacText.T("Renombrar"), "ConcertRename");
        deleteButton = AreaKit.DangerText(AreaKit.IconButton(TrashIcon, MacText.T("Eliminar"), "ConcertDelete"));
        listLoadButton = AreaKit.IconButton(Icons.Pedal, MacText.T("Cargar en la GP-200"), "ConcertListLoad");
        listLevelButton = AreaKit.IconButton(LevelIcon, MacText.T("Nivelar volumen"), "ConcertListLevel");
        newButton.Click += (_, _) => Run(NewAsync);
        editButton.Click += (_, _) => Run(EditSelectedAsync);
        renameButton.Click += (_, _) => Run(RenameSelectedAsync);
        deleteButton.Click += (_, _) => Run(DeleteSelectedAsync);
        listLoadButton.Click += (_, _) => Run(() => LoadAsync(SelectedSummary?.Path));
        listLevelButton.Click += (_, _) => Run(() => LevelAsync(SelectedSummary?.Path));

        concertList.SelectionChanged += (_, _) => { if (!painting) UpdateListButtons(); };
        concertList.DoubleTapped += (_, _) => { if (SelectedSummary is not null) Run(EditSelectedAsync); };
        concertList.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || SelectedSummary is null) return;
            e.Handled = true;
            Run(EditSelectedAsync);
        };
        Avalonia.Automation.AutomationProperties.SetName(concertList, MacText.T("Conciertos"));

        var stack = new Grid();
        stack.Children.Add(concertList);
        stack.Children.Add(listEmpty);
        listPage = AreaKit.TablePanel(stack);
        Body = new Grid { Children = { listPage, editorHost } };
        SetStatusHint(MacText.T("Funciona sin conexión: solo edita archivos de presets/concerts."));

        ShowList();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        timer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => RefreshConnection());
        timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        timer?.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Leaving asks first while the editor holds changes that are not saved.</summary>
    internal override async Task<bool> CanLeaveAsync()
    {
        if (draft is not { Dirty: true } unsaved) return true;
        return await Confirm(MacText.T("Cambios sin guardar"), string.Format(MacText.T("Hay cambios sin guardar en «{0}». ¿Descartarlos?"), unsaved.Name), MacText.T("Descartar"));
    }

    // ---------- running actions ----------

    /// <summary>Runs one action at a time; a failure is shown in the status bar, never thrown at the button.</summary>
    Task Run(Func<Task> work) => pending = RunCoreAsync(work);

    async Task RunCoreAsync(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        UpdateButtons();
        try { await work(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(string.Format(MacText.T("No se pudo completar: {0}"), error.Message), error: true);
        }
        finally
        {
            busy = false;
            UpdateButtons();
            ReadPedalIfNeeded();
        }
    }

    /// <summary>The connection may have changed: the two "Cargar en la GP-200" buttons follow it (a timer calls this while the area is shown).</summary>
    internal void RefreshConnection()
    {
        bool connected = host.Connected;
        if (connected != pedalConnected)
        {
            pedalConnected = connected;
            pedalRead = false;
            if (!connected && pedalSlots is not null)
            {
                pedalSlots = null;
                RepaintPedalRows();
            }
        }
        UpdateButtons();
        ReadPedalIfNeeded();
    }

    void UpdateButtons()
    {
        UpdateListButtons();
        UpdateEditorButtons();
    }

    // ---------- the list page ----------

    ConcertSummary? SelectedSummary => concertList.SelectedIndex >= 0 && concertList.SelectedIndex < summaries.Count ? summaries[concertList.SelectedIndex] : null;

    static string SongCount(int count) => count == 1 ? MacText.T("1 canción") : string.Format(MacText.T("{0} canciones"), count);

    void ShowList()
    {
        draft = null;
        editorHost.Child = null;
        editorHost.IsVisible = false;
        listPage.IsVisible = true;
        reloadButton.IsVisible = true;
        backButton.IsVisible = false;
        SetFooter(listHint, deleteButton, renameButton, editButton, listLoadButton, listLevelButton, newButton);
        Reload();
    }

    /// <summary>Reads the concerts folder again (the header reload); the selected concert stays selected when it is still there.</summary>
    internal void Reload() => Reload(null);

    void Reload(string? select)
    {
        catalog?.Reload();
        string? keep = select ?? SelectedSummary?.Path;
        summaries = store?.List() ?? [];
        painting = true;
        concertList.Items.Clear();
        foreach (var summary in summaries) concertList.Items.Add(new ListBoxItem { Content = ListRow(summary), Height = double.NaN, MinHeight = 52 });
        concertList.SelectedIndex = keep is null ? -1 : summaries.Select(s => s.Path).ToList().FindIndex(path => string.Equals(path, keep, StringComparison.Ordinal));
        painting = false;

        listEmpty.Child = store is null
            ? AreaKit.Empty(Icon, MacText.T("No se encontró la carpeta del proyecto."),
                MacText.T("Los conciertos viven en presets/concerts, dentro del repositorio del proyecto: abre GP200 Studio desde una copia del proyecto."))
            : AreaKit.Empty(Icon, MacText.T("Todavía no hay conciertos."),
                MacText.T("Crea uno con «Nuevo concierto»: una lista ordenada de canciones con su posición en la GP-200, notas y escenas."));
        listEmpty.IsVisible = summaries.Count == 0;
        if (draft is null)
            SetSubtitle(store is null ? MacText.T("Sin carpeta del proyecto") : $"{ConcertStore.RelativeFolder} · {(summaries.Count == 1 ? MacText.T("1 concierto") : string.Format(MacText.T("{0} conciertos"), summaries.Count))}");
        UpdateListButtons();
    }

    Border ListRow(ConcertSummary summary)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Name = "ConcertItemName", Text = summary.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock { Text = $"{Path.GetFileName(summary.Path)} · {SongCount(summary.Songs)}", FontSize = 11.5, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis });
        if (summary.Error is { } error)
            text.Children.Add(new TextBlock { Name = "ConcertError", Text = error, FontSize = 11.5, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap });
        var state = AreaKit.Chip(summary.Error is null ? MacText.T("Válido") : MacText.T("Con errores"), summary.Error is null ? UiTheme.Live : UiTheme.Danger);
        state.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(text);
        Grid.SetColumn(state, 1);
        grid.Children.Add(state);
        return new Border { Name = "ConcertRow", Tag = summary.Path, Child = grid, Padding = new Thickness(4, 6) };
    }

    void UpdateListButtons()
    {
        var selected = SelectedSummary;
        bool available = store is not null && !busy;
        newButton.IsEnabled = available;
        editButton.IsEnabled = available && selected is not null;
        renameButton.IsEnabled = available && selected is not null;
        deleteButton.IsEnabled = available && selected is not null;
        (listLoadButton.IsEnabled, string hint) = selected switch
        {
            _ when !host.Connected => (false, MacText.T("Conecta la GP-200 para cargar el concierto.")),
            null => (false, ""),
            { Error: not null } => (false, MacText.T("El concierto no es válido: corrige los errores antes de cargarlo.")),
            _ => (available, ""),
        };
        (listLevelButton.IsEnabled, string levelHint) = selected switch
        {
            _ when !host.Connected => (false, MacText.T("Conecta la GP-200 para nivelar el volumen.")),
            null => (false, ""),
            { Error: not null } => (false, MacText.T("El concierto no es válido: corrige los errores antes de nivelarlo.")),
            _ => (available, ""),
        };
        ToolTip.SetTip(listLevelButton, levelHint.Length > 0 ? levelHint : LevelTip);
        listHint.Text = hint;
        ToolTip.SetTip(listLoadButton, hint.Length > 0 ? hint : MacText.T("Carga las canciones del concierto en la GP-200 (pide confirmación antes de escribir)."));
    }

    // ---------- create, rename, delete, open ----------

    async Task NewAsync()
    {
        if (store is null) return;
        string? name = await AskName(MacText.T("Nuevo concierto"), "", typed => store.NameProblem(typed));
        if (name is null) return;
        if (store.NameProblem(name) is { } problem) { SetStatus(problem, error: true); return; }
        OpenEditor(ConcertDraft.Empty(name.Trim()));
        SetStatus("");
    }

    async Task RenameSelectedAsync()
    {
        if (store is null || SelectedSummary is not { } concert) return;
        string? name = await AskName(MacText.T("Renombrar concierto"), concert.Name, typed => store.NameProblem(typed, concert.Path));
        if (name is null || name == concert.Name) return;
        try
        {
            string moved = store.Rename(concert.Path, name);
            Reload(moved);
            SetStatus(string.Format(MacText.T("Concierto renombrado: {0}"), $"{ConcertStore.RelativeFolder}/{Path.GetFileName(moved)}"));
        }
        catch (Exception error) when (error is ConcertException or ConcertStoreException or IOException or UnauthorizedAccessException)
        {
            SetStatus(error.Message, error: true);
        }
    }

    async Task DeleteSelectedAsync()
    {
        if (store is null || SelectedSummary is not { } concert) return;
        string message = string.Format(MacText.T("¿Eliminar «{0}»? Se borra el archivo {1} y no se puede deshacer."), concert.Name, Path.GetFileName(concert.Path));
        if (!await Confirm(MacText.T("Eliminar concierto"), message, MacText.T("Eliminar"))) return;
        try
        {
            store.Delete(concert.Path);
            Reload();
            SetStatus(string.Format(MacText.T("Concierto eliminado: {0}"), Path.GetFileName(concert.Path)));
        }
        catch (Exception error) when (error is ConcertStoreException or IOException or UnauthorizedAccessException)
        {
            SetStatus(error.Message, error: true);
        }
    }

    Task EditSelectedAsync()
    {
        if (store is null || SelectedSummary is not { } concert) return Task.CompletedTask;
        try
        {
            OpenEditor(store.Read(concert.Path));
            SetStatus("");
        }
        catch (Exception error) when (error is ConcertException or ConcertStoreException or IOException or UnauthorizedAccessException)
        {
            SetStatus(string.Format(MacText.T("No se puede abrir {0}: {1}"), Path.GetFileName(concert.Path), error.Message), error: true);
        }
        return Task.CompletedTask;
    }

    async Task BackAsync()
    {
        if (!await CanLeaveAsync()) return;
        ShowList();
        SetStatus("");
    }

    static string LevelTip => MacText.T("Iguala el volumen de los presets del concierto: escuchar, ajustar y escribir solo los cambios (pide confirmación).");

    /// <summary>"Nivelar volumen": the host opens the leveler over the saved concert's slots. Only a connected pedal gets here.</summary>
    async Task LevelAsync(string? path)
    {
        if (path is null || !host.Connected) return;
        try { await host.LevelConcertAsync(path); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(string.Format(MacText.T("No se pudo nivelar el concierto: {0}"), error.Message), error: true);
        }
    }

    /// <summary>"Cargar en la GP-200": the host writes the saved file to the pedal; what it did is its own dialog. Only a connected pedal gets here.</summary>
    async Task LoadAsync(string? path)
    {
        if (path is null || !host.Connected) return;
        try { await host.LoadConcertAsync(path); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(string.Format(MacText.T("No se pudo cargar el concierto: {0}"), error.Message), error: true);
        }
    }
}
