// Our own (redesign T6, design/editor-signal-flow/04-signal-flow-pro.html): preset management on the pedal and on this Mac.
using System.Text;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace Gp200.Replica;

/// <summary>One of the 256 pedal positions ("01-A" … "64-D").</summary>
internal sealed record PedalSlot(int Slot, string Name, bool Empty, string? Fingerprint = null)
{
    internal string Position => BankService.Position(Slot);
}

/// <summary>Pedal bank operations; the real one wraps Goaltoday's BankService, which backs up before each write.</summary>
internal interface IPedalBank
{
    Task<IReadOnlyList<PedalSlot>> ReadAllAsync();
    Task<byte[]> ReadAsync(int slot);
    /// <summary>Reads the slot now (not the cached list) to know whether writing there replaces a preset.</summary>
    Task<bool> IsEmptyAsync(int slot);
    Task RenameAsync(int slot, string name);
    Task CopyAsync(int source, int destination, bool move);
    Task SwapAsync(int first, int second);
    Task ClearAsync(int slot);
    /// <summary>Banks are addressed by their first slot (multiple of 4).</summary>
    Task CopyBankAsync(int source, int destination, bool move);
    Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets);
    /// <summary>Reads one stored slot now, for its current name (usb-fixes S4: confirmations name what is on the pedal).</summary>
    Task<PedalSlot> ReadSlotAsync(int slot);
}

/// <summary>
/// What a full backup saves besides the 256 presets (usb-fixes S5): the identity bytes and the state records read on
/// the connected firmware (globals, EQ, footswitch templates), and the IR (0x1009) and SnapTone (0x1012) catalog records,
/// or why each could not be read.
/// </summary>
internal sealed record DeviceBackupParts(
    byte[]? Identity, IReadOnlyList<WireRecord>? Settings, string? SettingsError,
    IReadOnlyList<WireRecord>? IrCatalog = null, string? IrError = null,
    IReadOnlyList<WireRecord>? SnapToneCatalog = null, string? SnapToneError = null);

/// <summary>One complete backup folder offered by "Restaurar" (usb-fixes S6).</summary>
internal sealed record BackupChoice(string Folder, DateTime When, bool BeforeFirmware)
{
    internal string Label => Path.GetFileName(Folder) + (BeforeFirmware ? " · " + LibraryPanel.BeforeFirmwareFolder : "");
}

/// <summary>What the panel needs from the window: dialogs, messages, the pedal when connected and where backups go.</summary>
internal interface ILibraryHost
{
    IPedalBank? Pedal { get; }
    string BackupRoot { get; }
    /// <summary>Where Goaltoday's BankService writes the automatic backup made before each write.</summary>
    string AutomaticBackupFolder { get; }
    /// <summary>A live edit is being sent: pedal writes must wait.</summary>
    bool Busy { get; }
    /// <summary>Moving a whole bank needs the Custom (MX42) profile in BankService.</summary>
    bool SupportsBankMove { get; }
    /// <summary>Called after every pedal write (also when it failed) so the window rereads the active preset.</summary>
    Task AfterPedalWriteAsync();
    Task<bool> ConfirmAsync(string message);
    Task<int?> AskSlotAsync(string title);
    void Announce(string message);
    /// <summary>Custom was not detected while the Custom (MX42) catalog is loaded: bank writes cannot work (usb-fixes S1).</summary>
    bool SuggestStock { get; }
    /// <summary>"Pasar a Stock y reiniciar": the window's guarded restart path.</summary>
    Task SwitchToStockAsync();
    /// <summary>Identity and state records for a full backup (usb-fixes S5).</summary>
    Task<DeviceBackupParts> ReadDevicePartsAsync();
    /// <summary>Lets the user pick one backup (newest first); null when cancelled (usb-fixes S6).</summary>
    Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices);
    /// <summary>
    /// Scene count (4 or 8) of the pedal slots the app knows have a Scene bank (studio-scene-badges.md S2); the panel paints a
    /// badge on those rows. Empty when offline, on stock firmware or when nothing was read: the default for hosts without scenes.
    /// </summary>
    IReadOnlyDictionary<int, int> SceneCounts => SceneBadgeStore.None;
    /// <summary>
    /// The panel just read the whole list: the host may reread what it knows about scenes (and call RefreshSceneBadges).
    /// <paramref name="changedOnPedal"/>: the pedal's presets changed on their own since the last read, so earlier counts are stale.
    /// </summary>
    void PedalListRead(bool changedOnPedal) { }
    /// <summary>The "Buscar escenas" scan can run here: connected on Custom with Scenes (studio-scene-badges.md S4).</summary>
    bool SceneScanAvailable => false;
    /// <summary>
    /// Reads the Scene bank of every non-empty slot of the list on request (selecting each, then returning to the active preset),
    /// reporting (done, total); it refuses with a message of its own when it must not start. Null: this host has no scan.
    /// </summary>
    Task<SceneScanResult?> ScanScenesAsync(Action<int, int> progress, CancellationToken cancel) => Task.FromResult<SceneScanResult?>(null);
    /// <summary>The panel is about to write these slots (also when the write fails): what was remembered about them is stale (S5).</summary>
    void PedalSlotsWritten(IReadOnlyCollection<int> slots) { }
    /// <summary>
    /// "Cargar canción…" / "Cargar setlist…" (odd/tasks/roadmap-songs-live.md S11): the host gathers the choice, asks its one confirmation, backs up and writes
    /// (Studio/Device/SongWriter); the panel only offers the entries. A host without songs does nothing.
    /// </summary>
    Task LoadSongAsync() => Task.CompletedTask;
    Task LoadSetlistAsync() => Task.CompletedTask;
    /// <summary>
    /// "Nivelar volumen…" of a bank (odd/tasks/live-studio-ideas.md T2, S1): the host opens the leveler over the bank's 4 slots (<paramref name="firstSlot"/> is the first,
    /// a multiple of 4); it audition-selects, asks its one confirmation, backs up and writes. A host without the leveler does nothing.
    /// </summary>
    Task LevelBankAsync(int firstSlot) => Task.CompletedTask;
    /// <summary>
    /// The tag index (odd/tasks/live-studio-ideas.md T6, S7): the panel draws, toggles and filters by what it holds. The default is the app's
    /// own file; a host with its own store (tests) returns that one.
    /// </summary>
    TagStore Tags => TagStore.Shared;
}

/// <summary>Goaltoday BankService behind <see cref="IPedalBank"/>.</summary>
internal sealed class BankPedal : IPedalBank
{
    readonly BankService bank = new();
    /// <summary>What ties a remembered scene count to the preset it was learned on (odd/tasks/studio-scene-badges.md S5).</summary>
    internal static string FingerprintOf(PresetDocument document) => SceneBadgeStore.Fingerprint(document.ToBytes());
    public async Task<IReadOnlyList<PedalSlot>> ReadAllAsync() =>
        (await bank.ReadLibraryAsync()).Select(e => new PedalSlot(e.Slot, e.Document.Name, BankService.IsCleared(e.Document), FingerprintOf(e.Document))).ToList();
    public async Task<byte[]> ReadAsync(int slot) => (await bank.ReadAsync(slot)).ToBytes();
    public async Task<bool> IsEmptyAsync(int slot) => BankService.IsCleared(await bank.ReadAsync(slot));
    public Task RenameAsync(int slot, string name) => bank.RenameAsync(slot, name);
    public Task CopyAsync(int source, int destination, bool move) => bank.CopyAsync(source, destination, move);
    public Task SwapAsync(int first, int second) => bank.SwapAsync(first, second);
    public Task ClearAsync(int slot) => bank.ClearAsync(slot);
    public Task CopyBankAsync(int source, int destination, bool move) => move ? bank.MoveBankAsync(source, destination) : bank.CopyBankAsync(source, destination);
    public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => bank.ReplaceManyAsync(first, presets.Select(b => new PresetDocument(b)).ToList());
    public async Task<PedalSlot> ReadSlotAsync(int slot)
    {
        var document = await bank.ReadAsync(slot);
        return new PedalSlot(slot, document.Name, BankService.IsCleared(document), FingerprintOf(document));
    }
}

/// <summary>
/// One preset on this Mac as the panel lists it: <paramref name="Id"/> is the window's own object, <paramref name="Kind"/>
/// the label in the slot column (".prst", "IA"), <paramref name="Draft"/> puts it under "Borradores de IA".
/// </summary>
internal sealed record LocalPreset(object Id, string Kind, string Name, bool Draft, DateTime? Modified, bool Unsaved, int Scenes = 0);

internal sealed partial class LibraryPanel : DockPanel
{
    static readonly Regex ValidName = new("^[\\x20-\\x7e]{1,16}$");
    readonly ILibraryHost host;
    // Artboard .lib-list: banks and rows, built for the banks that are open (or that match the search).
    readonly StackPanel pedalRows = new() { Margin = new Thickness(0, 0, 0, 6) };
    readonly ScrollViewer pedalList;
    readonly Panel notice = new() { Name = "LibraryNotice", Margin = new Thickness(12, 0) };
    readonly Border stockBanner;
    readonly Border pickBar;
    readonly TextBlock pickCount = new() { FontSize = 12, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock pickNote = new() { Name = "LibrarySelNote", FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly Button sendSelected, exportSelected;
    // Artboard libList() for src=mac: group captions and one list per group, in the same scroll area.
    readonly StackPanel localRows = new() { Margin = new Thickness(0, 0, 0, 6) };
    readonly ScrollViewer localList;
    readonly List<LocalPreset> local = [];
    readonly HashSet<object> localSelected = [];
    object? localCurrent;
    bool syncingLocal;
    readonly TextBox search;
    readonly ToggleButton selectToggle;
    readonly ContentControl body = new();
    readonly ToggleButton pedalTab, localTab;
    readonly Dictionary<int, bool> bankOpen = [];
    readonly SortedSet<int> selected = [];
    readonly Memory memory;
    int? currentSlot;
    int? picked;
    readonly List<PedalSlot> visibleSlots = [];
    bool unsaved;

    /// <summary>
    /// What outlives one panel (the shell builds a new one on every rebuild): the source the user chose and the pedal
    /// list read last time, shown greyed while the pedal is offline (Fable review L3). Kept per window (host).
    /// </summary>
    sealed class Memory
    {
        public bool Pedal = true;
        public List<PedalSlot> Slots = [];
        public DateTime? LastRead;
        /// <summary>The pedal changed presets on its own since the last full read (usb-fixes S4).</summary>
        public bool Stale;
    }

    static readonly ConditionalWeakTable<ILibraryHost, Memory> Memories = new();

    internal LibraryPanel(ILibraryHost host)
    {
        this.host = host;
        memory = Memories.GetValue(host, _ => new Memory());
        PedalSlots.AddRange(memory.Slots);
        DropdownStyles.Install();
        Styles.Add(LibraryLook.CreateStyles());
        var top = new StackPanel { Margin = new Thickness(0, 10, 0, 6), Spacing = 6 };

        // .lib-h: "PRESETS" · collapse. Respaldo lives in the header "…" menu (studio-custom-dropdowns.md S5).
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0) };
        title.Children.Add(LibraryLook.Cap(MacText.T("PRESETS")));
        // L1 .ib.libhide: 24x24, 1 px --line2 border on --s2, radius 6, icon 14x14.
        var collapse = UiButtons.IconOnly(ButtonKind.Icon, Icons.HideLibrary, 14);
        collapse.Name = "LibraryCollapse";
        ToolTip.SetTip(collapse, MacText.T("Ocultar la biblioteca"));
        Avalonia.Automation.AutomationProperties.SetName(collapse, MacText.T("Ocultar la biblioteca"));
        collapse.Click += (_, _) => RequestCollapse();
        Grid.SetColumn(collapse, 1);
        title.Children.Add(collapse);
        top.Children.Add(title);

        // .src: segmented "En la GP-200 | En este Mac" with icons.
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        pedalTab = TabButton("SourcePedal", Icons.Pedal, MacText.T("En la GP-200"), () => Show(pedal: true));
        localTab = TabButton("SourceMac", Icons.Laptop, MacText.T("En este Mac"), () => Show(pedal: false));
        var localCell = new Border { BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1, 0, 0, 0), Child = localTab };
        Grid.SetColumn(localCell, 1);
        tabs.Children.Add(pedalTab);
        tabs.Children.Add(localCell);
        top.Children.Add(new Border { Margin = new Thickness(12, 0), BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = tabs });

        // .srcnote: last read and connection (pedal), or how many presets live on this Mac.
        top.Children.Add(notice);
        stockBanner = StockBanner(host);
        top.Children.Add(stockBanner);
        UpdateStockBanner();

        // .lib-tools: search + Seleccionar.
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(12, 0) };
        search = new TextBox { Name = "LibrarySearch", Watermark = MacText.T("Buscar preset o slot"), Classes = { "lib-search" } };
        Avalonia.Automation.AutomationProperties.SetName(search, MacText.T("Buscar preset o slot"));
        search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) SearchChangedNow(); };
        tools.Children.Add(search);
        // L10: .btn.sm at the search row's 26 px.
        selectToggle = UiButtons.Shape(new ToggleButton { Name = "LibrarySelect", Content = MacText.T("Seleccionar"), Margin = new Thickness(6, 0, 0, 0) }, ButtonKind.SmallSearch);
        selectToggle.Classes.Add("lib-toggle");
        selectToggle.IsCheckedChanged += (_, _) =>
        {
            if (selectToggle.IsChecked != true) { selected.Clear(); localSelected.Clear(); }
            RebuildPedalRows();
            RebuildLocal();
        };
        Grid.SetColumn(selectToggle, 3);
        tools.Children.Add(selectToggle);
        // studio-scene-badges.md S4: reads the Scene bank of every preset on request; progress and Cancel replace it while it runs.
        scanButton = UiButtons.IconOnly(ButtonKind.Icon, Icons.Scenes, 14);
        scanButton.Name = "LibraryScanScenes";
        scanButton.Margin = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(scanButton, MacText.T("Buscar escenas"));
        Avalonia.Automation.AutomationProperties.SetName(scanButton, MacText.T("Buscar escenas"));
        scanButton.Click += (_, _) => StartSceneScan();
        Grid.SetColumn(scanButton, 2);
        tools.Children.Add(scanButton);
        // T6, S7: the tag filter, next to the search (multi-select, every ticked tag must match).
        Grid.SetColumn(tagFilterButton = BuildTagFilterButton(), 1);
        tools.Children.Add(tagFilterButton);
        top.Children.Add(tools);
        top.Children.Add(BuildScanBar());
        top.Children.Add(BuildSongActions());
        UpdateSceneScanButton();

        // .selbar, under the list: how many are selected + Listo, what can be done with them, and a note.
        var done = UiButtons.Text(ButtonKind.Small, MacText.T("Listo"));
        done.Name = "LibrarySelDone";
        done.Margin = new Thickness(0, 0, 6, 0);
        done.Click += (_, _) => selectToggle.IsChecked = false;
        var pickHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        pickHead.Children.Add(pickCount);
        Grid.SetColumn(done, 1);
        pickHead.Children.Add(done);
        sendSelected = UiButtons.Text(ButtonKind.Small, MacText.T("Enviar a slots consecutivos…"));
        sendSelected.Name = "LibrarySelSend";
        sendSelected.Click += (_, _) => Fire(SendSelectedLocalAsync);
        exportSelected = UiButtons.Text(ButtonKind.Small, MacText.T("Exportar…"));
        exportSelected.Name = "LibrarySelExport";
        exportSelected.Click += (_, _) => Fire(async () => { if (pedalTab.IsChecked == true) await ExportSelectedAsync(); else await ExportSelectedLocalAsync(); });
        // .sb-a: one line with a 6 px gap (268 px with the artboard's font); a wider font wraps instead of clipping.
        sendSelected.Margin = new Thickness(0, 0, 6, 0);
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, LineSpacing = 5, Children = { sendSelected, exportSelected } };
        pickBar = new Border
        {
            // The artboard's two actions are 268 px wide in a 288 px column: 12 px on the left, what is left on the right.
            Name = "LibraryPickBar", Padding = new Thickness(12, 7, 6, 8), BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(0, 1, 0, 0),
            Background = UiTheme.Surface2, IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 5,
                Children = { pickHead, actions, pickNote },
            },
        };
        DockPanel.SetDock(pickBar, Dock.Bottom);
        Children.Add(pickBar);

        DockPanel.SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(body);
        pedalList = new ScrollViewer { Name = "PedalList", Content = pedalRows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = true };
        Avalonia.Automation.AutomationProperties.SetName(pedalList, MacText.T("Presets de la GP-200"));
        pedalList.KeyDown += OnPedalKey;
        localList = new ScrollViewer { Content = localRows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // L3: open on the source chosen last (the GP-200 by default) and never switch it automatically; the pedal is
        // read here only if it never was (the window rereads it on connect).
        Show(memory.Pedal, refresh: memory.LastRead is null && host.Pedal is not null);
    }

    /// <summary>The collapse button in the header ("«"): the window hides the library column.</summary>
    internal event Action? CollapseRequested;
    internal void RequestCollapse() => CollapseRequested?.Invoke();

    /// <summary>The search box text changed; the panel filters the pedal rows and the list on this Mac itself.</summary>
    internal event Action<string>? SearchChanged;

    /// <summary>
    /// A non-empty pedal row was chosen (click, Enter/Space, arrows) while the pedal is connected: the window switches the
    /// pedal to that slot the way the upstream editor does. Offline the row is only marked (<see cref="PickedSlot"/>).
    /// </summary>
    internal event Action<int>? PedalSlotSelected;

    /// <summary>The row the user chose in the list (click or keyboard); the window's active preset takes over once it follows.</summary>
    internal int? PickedSlot => picked;

    /// <summary>The window could not switch to the chosen row: the mark goes back to the active preset.</summary>
    internal void ClearPicked()
    {
        if (picked is null) return;
        picked = null;
        PaintHighlight();
    }

    /// <summary>Starts the drag of a slot (tests replace it: a headless drag has no operating system behind it).</summary>
    internal Func<PointerEventArgs, int, Task> BeginDrag { get; set; } = static async (e, slot) =>
    {
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText($"slot:{slot}"));
        await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
    };

    /// <summary>The pointer has to travel this far (px, either axis) before a press on a row becomes a drag.</summary>
    internal const double DragThreshold = 4;

    /// <summary>Gives the pedal list the keyboard focus (a click on a row does it too).</summary>
    internal void FocusPedalList() => pedalList.Focus();

    /// <summary>The window's active preset when it came from the pedal: that row is highlighted.</summary>
    internal int? CurrentSlot
    {
        get => currentSlot;
        set { if (currentSlot == value) return; currentSlot = value; picked = null; RebuildPedalRows(); }
    }

    /// <summary>The active preset has unsaved edits: the current row shows an amber dot.</summary>
    internal bool Unsaved
    {
        get => unsaved;
        set { if (unsaved == value) return; unsaved = value; RebuildPedalRows(); }
    }

    /// <summary>The host's scene counts changed (a bank was read, created or dropped): repaint the rows.</summary>
    internal void RefreshSceneBadges()
    {
        RebuildPedalRows();
        UpdateSceneScanButton();
    }

    // ---------- studio-scene-badges.md S4: "Buscar escenas" ----------

    Button scanButton = null!;
    Border scanBar = null!;
    TextBlock scanProgress = null!;
    Button scanCancel = null!;
    CancellationTokenSource? scanCancellation;
    Task scanTask = Task.CompletedTask;

    /// <summary>A scene scan is running (the button is disabled, the bar with progress and Cancel shows).</summary>
    internal bool Scanning => scanCancellation is not null;

    /// <summary>Completes when the scan started from the button has ended (tests await it).</summary>
    internal Task ScanFinished() => scanTask;

    Border BuildScanBar()
    {
        scanProgress = new TextBlock { Name = "SceneScanProgress", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Text2 };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(scanProgress, Avalonia.Automation.AutomationLiveSetting.Polite);
        scanCancel = UiButtons.Text(ButtonKind.Small, MacText.T("Cancelar"));
        scanCancel.Name = "SceneScanCancel";
        scanCancel.Click += (_, _) => scanCancellation?.Cancel();
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        line.Children.Add(scanProgress);
        Grid.SetColumn(scanCancel, 1);
        line.Children.Add(scanCancel);
        scanBar = new Border { Name = "SceneScanBar", Margin = new Thickness(12, 0), IsVisible = false, Child = line };
        return scanBar;
    }

    /// <summary>Shows the scan button only on the pedal list, connected, when the host can scan (Custom with Scenes).</summary>
    internal void UpdateSceneScanButton()
    {
        UpdateSongActions();
        if (scanButton is null) return;
        scanButton.IsVisible = pedalTab.IsChecked == true && Online && host.SceneScanAvailable;
        scanButton.IsEnabled = !Scanning;
    }

    // ---------- roadmap-songs-live.md S11: "Cargar canción…" and "Cargar setlist…" ----------

    Button loadSong = null!, loadSetlist = null!;
    Border songActions = null!;

    /// <summary>The two entries of S11, under the search row of the pedal list. Offline they stay visible but disabled, with the reason as a tooltip.</summary>
    Border BuildSongActions()
    {
        loadSong = UiButtons.Text(ButtonKind.Small, MacText.T("Cargar canción…"));
        loadSong.Name = "LibraryLoadSong";
        loadSong.Click += (_, _) => Fire(host.LoadSongAsync);
        loadSetlist = UiButtons.Text(ButtonKind.Small, MacText.T("Cargar setlist…"));
        loadSetlist.Name = "LibraryLoadSetlist";
        loadSetlist.Click += (_, _) => Fire(host.LoadSetlistAsync);
        foreach (var button in new[] { loadSong, loadSetlist })
        {
            ToolTip.SetShowOnDisabled(button, true);
            Avalonia.Automation.AutomationProperties.SetName(button, button.Content as string);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { loadSong, loadSetlist } };
        songActions = new Border { Name = "LibrarySongActions", Margin = new Thickness(12, 0), Child = row };
        return songActions;
    }

    /// <summary>Shown on the pedal list; enabled while the GP-200 is connected (the window answers the busy and firmware refusals itself).</summary>
    void UpdateSongActions()
    {
        if (songActions is null) return;
        songActions.IsVisible = pedalTab.IsChecked == true;
        bool online = Online;
        string hint = online
            ? MacText.T("Escribe canciones de un archivo de canciones en la GP-200, con su confirmación y respaldo.")
            : MacText.T("Conecta la GP-200 para cargar canciones.");
        foreach (var button in new[] { loadSong, loadSetlist })
        {
            button.IsEnabled = online;
            ToolTip.SetTip(button, hint);
        }
    }

    /// <summary>The scan button was pressed: the host reads every non-empty slot while the bar shows its progress.</summary>
    internal void StartSceneScan()
    {
        if (Scanning) return;
        scanTask = RunSceneScanAsync();
    }

    async Task RunSceneScanAsync()
    {
        using var cancellation = new CancellationTokenSource();
        scanCancellation = cancellation;
        scanProgress.Text = MacText.T("Escenas: ") + "0/…";
        scanBar.IsVisible = true;
        UpdateSceneScanButton();
        try
        {
            await host.ScanScenesAsync(ReportScanProgress, cancellation.Token);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            host.Announce(MacText.T("No se pudo completar:") + $" {error.Message}");
        }
        finally
        {
            scanCancellation = null;
            scanBar.IsVisible = false;
            UpdateSceneScanButton();
            RebuildPedalRows();
        }
    }

    void ReportScanProgress(int done, int total)
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ReportScanProgress(done, total));
            return;
        }
        if (Scanning) scanProgress.Text = MacText.T("Escenas: ") + $"{done}/{total}";
    }

    internal List<PedalSlot> PedalSlots { get; } = [];
    internal bool PedalAvailable => host.Pedal is not null;

    /// <summary>A row of the list on this Mac was clicked: the window opens that preset.</summary>
    internal event Action<object>? LocalOpened;
    /// <summary>The "⋯" menu of a preset on this Mac: the window's operations for it.</summary>
    internal Func<object, IReadOnlyList<(string Header, Action Run)>>? LocalMenu { get; set; }
    /// <summary>The .prst bytes of presets on this Mac, to send the selected ones to the pedal.</summary>
    internal Func<IReadOnlyList<object>, IReadOnlyList<byte[]>>? LocalBytes { get; set; }
    /// <summary>Exports the selected presets of this Mac (the window asks where).</summary>
    internal Func<IReadOnlyList<object>, Task>? LocalExport { get; set; }

    /// <summary>The presets on this Mac (files first, AI drafts after) and which one is open in the editor.</summary>
    internal void SetLocal(IReadOnlyList<LocalPreset> presets, object? current)
    {
        // Unchanged (the window redraws on every edit): keep the rows, their scroll position and any open menu.
        if (Equals(current, localCurrent) && local.SequenceEqual(presets)) return;
        local.Clear();
        local.AddRange(presets);
        localCurrent = current;
        localSelected.RemoveWhere(id => local.All(p => !Equals(p.Id, id)));
        RebuildLocal();
        if (pedalTab.IsChecked != true) UpdateNotice();
    }

    /// <summary>The user picked a source (also from the window): kept for the next panel of this window.</summary>
    internal void ShowSource(bool pedal) => Show(pedal);

    void Show(bool pedal, bool refresh = true)
    {
        // The selection belongs to one source: changing it leaves select mode.
        if (memory.Pedal != pedal) selectToggle.IsChecked = false;
        memory.Pedal = pedal;
        pedalTab.IsChecked = pedal;
        localTab.IsChecked = !pedal;
        UpdateSelectable();
        UpdateNotice();
        UpdatePickBar();
        if (!pedal)
        {
            body.Content = localList;
            return;
        }
        body.Content = pedalList;
        RebuildPedalRows();
        if (refresh) Fire(RefreshPedalAsync);
    }

    bool Online => host.Pedal is not null;

    /// <summary>Selecting on the pedal reads from it (L3 greyed actions); on this Mac it needs no connection.</summary>
    void UpdateSelectable()
    {
        bool enabled = pedalTab.IsChecked != true || Online;
        if (!enabled) selectToggle.IsChecked = false;
        selectToggle.IsEnabled = enabled;
        UpdateSceneScanButton();
    }

    /// <summary>Segment (.src button): 28 high, padding 0, icon 14 + gap 6 and a centred label without LineHeight.</summary>
    static ToggleButton TabButton(string name, string icon, string text, Action action)
    {
        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                Icons.Make(icon, 14),
                new TextBlock { Text = text, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        var tab = new ToggleButton { Name = name, Content = label, Classes = { "lib-src" } };
        tab.Click += (_, _) => action();
        return tab;
    }

    /// <summary>Menu actions run in the background; any error is shown instead of being lost.</summary>
    void Fire(Func<Task> operation) => _ = Guarded(operation);

    async Task Guarded(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception error) when (error is not OutOfMemoryException) { host.Announce(MacText.T("No se pudo completar:") + $" {error.Message}"); }
    }

    /// <summary>The header "…" menu's "Respaldar los 256 presets": <see cref="BackupAsync"/> in the background, errors announced.</summary>
    internal void StartBackup() => Fire(() => BackupAsync());

    /// <summary>The header "…" menu's "Restaurar un respaldo…": <see cref="RestoreAsync"/> in the background, errors announced.</summary>
    internal void StartRestore() => Fire(() => RestoreAsync());

    // ---------- kebab and context menus: the app's HeaderMenu (odd/tasks/studio-custom-dropdowns.md S2) ----------

    HeaderMenu? lastMenu;
    /// <summary>The panel the last menu's popup lives in (the tags menu that follows "Etiquetas…" reuses it).</summary>
    Panel? lastMenuHost;

    /// <summary>The kebab or right-click menu on screen, or null. Only one is open at a time.</summary>
    internal HeaderMenu? OpenMenu => lastMenu is { IsOpen: true } ? lastMenu : null;

    void CloseMenu() => lastMenu?.Close();

    /// <summary>
    /// Opens a <see cref="HeaderMenu"/> over <paramref name="anchor"/>. The popup lives in <paramref name="host"/> (a panel of the row)
    /// only while it is open: the rows are rebuilt on every refresh, so nothing is built or kept per row up front.
    /// </summary>
    void ShowMenu(Control anchor, Panel? host, IReadOnlyList<HeaderMenuItem> items, string name, PlacementMode placement, double verticalOffset)
    {
        CloseMenu();
        if (host is null || items.Count == 0) return;
        var menu = new HeaderMenu(anchor, items, name, placement, verticalOffset);
        host.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => host.Children.Remove(menu.Popup));
        lastMenu = menu;
        lastMenuHost = host;
        menu.Open();
    }

    /// <summary>The kebab's own click: closes its open menu, ignores the press that just light-dismissed it, otherwise opens it.</summary>
    void ToggleKebabMenu(Button kebab, Func<IReadOnlyList<HeaderMenuItem>?> items, string name)
    {
        if (lastMenu is { } last && ReferenceEquals(last.Anchor, kebab))
        {
            if (last.IsOpen) { last.Close(); return; }
            if (last.ConsumeRecentDismissal()) return;
        }
        if (items() is { } list) ShowMenu(kebab, kebab.Parent as Panel, list, name, PlacementMode.BottomEdgeAlignedRight, 4);
    }

    // ---------- notice, search and selection ----------

    void UpdateNotice()
    {
        if (pedalTab.IsChecked != true)
        {
            // .srcnote for this Mac: "<b>7 en este Mac</b>: archivos .prst y borradores de IA. No necesitan conexión."
            var text = new TextBlock { FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
            text.Inlines!.Add(new Avalonia.Controls.Documents.Run($"{local.Count} {MacText.T("en este Mac")}") { Foreground = UiTheme.Text, FontWeight = FontWeight.SemiBold });
            text.Inlines.Add(new Avalonia.Controls.Documents.Run(MacText.T(": archivos .prst y borradores de IA. No necesitan conexión.")));
            notice.Children.Clear();
            notice.Children.Add(new Rectangle { Fill = UiTheme.Bg, Stroke = UiTheme.Line, StrokeThickness = 1, RadiusX = 7, RadiusY = 7 });
            notice.Children.Add(new Border { Padding = new Thickness(8, 5, 8, 6), Child = text });
            return;
        }
        bool online = Online;
        string when = memory.LastRead is not { } read ? MacText.T("nunca")
            : read.Date == DateTime.Today ? $"{MacText.T("hoy")} {read:HH:mm}"
            : read.ToString("dd/MM HH:mm");
        var line = new WrapPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new Ellipse
        {
            Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = online ? UiTheme.Live : Brushes.Transparent, Stroke = online ? UiTheme.Live : UiTheme.Text3, StrokeThickness = 1.5,
        });
        TextBlock Part(string text, bool strong) => new()
        {
            Text = text, FontSize = 11, LineHeight = 14, Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = strong ? UiTheme.Text : UiTheme.Text2, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
        };
        line.Children.Add(Part(MacText.T("Última lectura:"), false));
        line.Children.Add(Part(when, true));
        line.Children.Add(Part("·", false));
        line.Children.Add(Part(online ? $"{PedalSlots.Count} {MacText.T("presets leídos")}" : MacText.T("sin conexión"), true));
        var sub = new TextBlock
        {
            Text = online ? MacText.T("Arrastra uno sobre otro para intercambiarlos; doble clic en el nombre para renombrarlo.")
                : MacText.T("Conecta la GP-200 para reordenar, renombrar, mover o borrar. «En este Mac» sigue disponible."),
            FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0),
        };
        notice.Children.Clear();
        // .srcnote: --bg card, 1 px --line border, dashed while offline; radius 7.
        notice.Children.Add(new Rectangle
        {
            Fill = UiTheme.Bg, Stroke = UiTheme.Line, StrokeThickness = 1, RadiusX = 7, RadiusY = 7,
            StrokeDashArray = online ? null : [4, 3],
        });
        notice.Children.Add(new StackPanel { Margin = new Thickness(8, 5, 8, 6), Children = { line, sub } });
    }

    void SearchChangedNow()
    {
        RebuildPedalRows();
        RebuildLocal();
        SearchChanged?.Invoke(search.Text ?? "");
    }

    string Query => (search.Text ?? "").Trim();

    bool Matches(PedalSlot slot)
    {
        string q = Query;
        return (q.Length == 0 || slot.Position.Contains(q, StringComparison.OrdinalIgnoreCase) || (!slot.Empty && slot.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            && host.Tags.SlotMatches(slot.Slot, slot.Empty ? "" : slot.Name, tagFilter);
    }

    // ---------- the list on this Mac (artboard libList() / localRow() for src=mac) ----------

    bool MatchesLocal(LocalPreset preset) =>
        (Query.Length == 0 || preset.Name.Contains(Query, StringComparison.OrdinalIgnoreCase) || preset.Kind.Contains(Query, StringComparison.OrdinalIgnoreCase))
        && host.Tags.FileMatches(tagFilter.Count == 0 ? null : LocalTagKey(preset.Id), tagFilter);

    static readonly string[] Months = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    /// <summary>.dt: "hoy", "ayer" or day and month ("28 dic").</summary>
    internal static string DateLabel(DateTime? when, DateTime now)
    {
        if (when is not { } date) return "";
        int days = (now.Date - date.Date).Days;
        return days == 0 ? MacText.T("hoy") : days == 1 ? MacText.T("ayer") : $"{date.Day} {MacText.T(Months[date.Month - 1])}";
    }

    void RebuildLocal()
    {
        CloseMenu();
        UpdatePickBar();
        syncingLocal = true;
        try
        {
            localRows.Children.Clear();
            foreach (var (draft, name, title) in new[] { (false, "LocalGroupFiles", MacText.T("ARCHIVOS .PRST")), (true, "LocalGroupDrafts", MacText.T("BORRADORES DE IA")) })
            {
                var rows = local.Where(p => p.Draft == draft && MatchesLocal(p)).ToList();
                if (rows.Count == 0) continue;
                // .bank.grp-h.cap: 24 px, margin-top 3, padding 0 6 0 12.
                localRows.Children.Add(new Border { Name = name, Height = 24, Margin = new Thickness(0, 3, 0, 0), Padding = new Thickness(12, 0, 6, 0), Child = LibraryLook.Cap($"{title} · {rows.Count}") });
                localRows.Children.Add(LocalGroup(rows));
            }
            if (localRows.Children.Count == 0 && Filtering)
                localRows.Children.Add(new TextBlock { Text = MacText.T("Nada coincide con la búsqueda."), FontSize = 10.5, LineHeight = 13, Foreground = UiTheme.Text2, Margin = new Thickness(12, 8), TextWrapping = TextWrapping.Wrap });
        }
        finally { syncingLocal = false; }
    }

    /// <summary>The rows of one group: a list whose selected row is the preset open in the editor.</summary>
    ListBox LocalGroup(List<LocalPreset> rows)
    {
        var list = new ListBox { ItemsSource = rows, ItemTemplate = LocalRowTemplate(), Classes = { "lib-group" }, SelectionMode = SelectionMode.Single };
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ContainerPrepared += (_, e) =>
        {
            e.Container.Classes.Set("lib-local", true);
            var preset = list.ItemFromContainer(e.Container) as LocalPreset;
            e.Container.Classes.Set("sel", preset is not null && Selecting && localSelected.Contains(preset.Id));
        };
        list.SelectedItem = rows.FirstOrDefault(p => Equals(p.Id, localCurrent));
        list.SelectionChanged += (_, _) =>
        {
            if (syncingLocal || list.SelectedItem is not LocalPreset picked) return;
            localCurrent = picked.Id;
            syncingLocal = true;
            try
            {
                foreach (var other in localRows.Children.OfType<ListBox>())
                    if (other != list) other.SelectedItem = null;
            }
            finally { syncingLocal = false; }
            LocalOpened?.Invoke(picked.Id);
        };
        list.ContextRequested += (_, e) =>
        {
            if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } row || list.ItemFromContainer(row) is not LocalPreset preset || LocalMenuFor(preset) is not { } items) return;
            e.Handled = true;
            ShowMenu(row, row.GetVisualDescendants().OfType<Grid>().FirstOrDefault(), items, $"{MacText.T("Acciones de")} {preset.Name}", PlacementMode.Pointer, 0);
        };
        return list;
    }

    IReadOnlyList<HeaderMenuItem>? LocalMenuFor(LocalPreset preset)
    {
        List<HeaderMenuItem> items = LocalMenu?.Invoke(preset.Id) is { Count: > 0 } actions ? [.. actions.Select(a => new HeaderMenuItem(a.Header, null, a.Run))] : [];
        // T6, S7: the panel's own "Etiquetas…" after the host's actions, for a row that has a tag key (a file on disk).
        if (FileTarget(preset) is { } target)
        {
            if (items.Count > 0) items.Add(HeaderMenuItem.Separator);
            items.Add(TagsMenuItem(target));
        }
        return items.Count == 0 ? null : items;
    }

    /// <summary>
    /// .row for this Mac: [check 14 after 9] kind 11 px --tx3 in 30 px (after 9), gap 8, name 12.5 with ellipsis, date 10.5
    /// --tx3 at the right, the amber dot when unsaved, kebab; right padding 6.
    /// </summary>
    FuncDataTemplate<LocalPreset> LocalRowTemplate() => new((preset, _) =>
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,30,*,Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(0, 0, 6, 0), Background = Brushes.Transparent };
        if (preset is null) return grid;
        if (Selecting)
        {
            var check = new CheckBox { IsChecked = localSelected.Contains(preset.Id), Classes = { "lib-check" } };
            Avalonia.Automation.AutomationProperties.SetName(check, $"{MacText.T("Seleccionar")} {preset.Name}");
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) localSelected.Add(preset.Id); else localSelected.Remove(preset.Id);
                check.FindAncestorOfType<ListBoxItem>()?.Classes.Set("sel", check.IsChecked == true);
                UpdatePickBar();
            };
            grid.Children.Add(check);
        }
        var kind = new TextBlock { Text = preset.Kind, FontSize = 11, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        var name = new TextBlock { Text = preset.Name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 4, 0), Classes = { "nm" } };
        var date = new TextBlock { Text = DateLabel(preset.Modified, DateTime.Now), FontSize = 10.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), Classes = { "dt" } };
        var dot = new Ellipse { Width = 7, Height = 7, Fill = UiTheme.Accent, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = preset.Unsaved };
        ToolTip.SetTip(dot, MacText.T("Sin guardar"));
        var more = Kebab($"{MacText.T("Acciones de")} {preset.Name}", () => LocalMenuFor(preset), enabled: LocalMenu is not null || LocalTagKey(preset.Id) is not null);
        Grid.SetColumn(kind, 1);
        Grid.SetColumn(name, 2);
        Grid.SetColumn(date, 5);
        Grid.SetColumn(dot, 6);
        Grid.SetColumn(more, 7);
        grid.Children.Add(kind);
        grid.Children.Add(name);
        // Tag chips (T6, S7) in column 3.
        if (FileChips(preset) is { } chips)
        {
            Grid.SetColumn(chips, 3);
            grid.Children.Add(chips);
        }
        // The file carries Scenes (a .gpscene): the same badge as on the pedal rows, in column 4 before the date.
        if (preset.Scenes > 0)
        {
            var badge = LibraryLook.SceneBadge(preset.Scenes);
            Grid.SetColumn(badge, 4);
            grid.Children.Add(badge);
        }
        grid.Children.Add(date);
        grid.Children.Add(dot);
        grid.Children.Add(more);
        return grid;
    });

    IReadOnlyList<object> SelectedLocal() => local.Where(p => localSelected.Contains(p.Id)).Select(p => p.Id).ToList();

    /// <summary>Sends the presets checked on this Mac to consecutive pedal slots, from the one the user picks.</summary>
    internal async Task SendSelectedLocalAsync()
    {
        var ids = SelectedLocal();
        if (ids.Count == 0 || LocalBytes is null) return;
        await SendToPedalAsync(LocalBytes(ids));
    }

    /// <summary>Exports the presets checked on this Mac; nothing is written to the pedal.</summary>
    internal async Task ExportSelectedLocalAsync()
    {
        var ids = SelectedLocal();
        if (ids.Count > 0 && LocalExport is not null) await LocalExport(ids);
    }

    bool Selecting => selectToggle.IsChecked == true;

    /// <summary>.selbar: count, the actions of the shown source (greyed when they cannot run) and why.</summary>
    void UpdatePickBar()
    {
        bool pedal = pedalTab.IsChecked == true, online = Online;
        int count = pedal ? selected.Count : localSelected.Count;
        pickBar.IsVisible = Selecting;
        pickCount.Text = $"{count} {(count == 1 ? MacText.T("seleccionado") : MacText.T("seleccionados"))}";
        sendSelected.IsVisible = !pedal;
        sendSelected.IsEnabled = count > 0 && online;
        ((TextBlock)exportSelected.Content!).Text = pedal ? MacText.T("Exportar .prst") : MacText.T("Exportar…");
        exportSelected.IsEnabled = count > 0 && (!pedal || online);
        pickNote.Text = count == 0 ? MacText.T("Marca los presets de la lista.")
            : pedal ? (online ? MacText.T("Se guardan como archivos .prst en este Mac.") : MacText.T("Sin conexión: exportar desde la GP-200 no está disponible."))
            : online ? MacText.T("Ocupan slots seguidos desde el que elijas.") : MacText.T("Sin conexión: enviar a la GP-200 no está disponible.");
    }

    /// <summary>Exports every selected pedal preset as a .prst file (reads only; nothing is written to the pedal).</summary>
    internal async Task<List<string>> ExportSelectedAsync()
    {
        var files = new List<string>();
        if (selected.Count == 0)
        {
            host.Announce(MacText.T("Marca los presets que quieres exportar."));
            return files;
        }
        foreach (int slot in selected.ToList())
            if (await ExportAsync(slot, announce: false) is { } file) files.Add(file);
        if (files.Count > 0) host.Announce($"{files.Count} {MacText.T("exportados en")} {Path.GetDirectoryName(files[0])}");
        return files;
    }

    // ---------- banks and rows ----------

    bool IsOpen(int bank, int used) => Filtering || (bankOpen.TryGetValue(bank, out var open) ? open : used > 0);

    bool rebuilding;

    void RebuildPedalRows()
    {
        CloseMenu();
        UpdatePickBar();
        rebuilding = true;
        try { BuildRows(); }
        finally { rebuilding = false; }
    }

    void BuildRows()
    {
        pedalRows.Children.Clear();
        visibleSlots.Clear();
        for (int bank = 0; bank * 4 < PedalSlots.Count; bank++)
        {
            var slots = PedalSlots.Skip(bank * 4).Take(4).ToList();
            var shown = slots.Where(Matches).ToList();
            if (Filtering && shown.Count == 0) continue;
            int used = slots.Count(s => !s.Empty);
            bool open = IsOpen(bank, used);
            pedalRows.Children.Add(BankHeader(bank, used, open));
            if (open)
                foreach (var slot in shown) { visibleSlots.Add(slot); pedalRows.Children.Add(SlotRow(slot)); }
        }
    }

    Control BankHeader(int bank, int used, bool open)
    {
        // .bank: 24 px, margin-top 3, padding 0 6 0 5; .bk-t: chevron, "BANCO 01", " · 4 de 4" in normal case.
        var header = new Grid { Name = $"Bank{bank + 1:00}", ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 24, Margin = new Thickness(5, 3, 6, 0) };
        var chevron = Icons.Make(Icons.BankChevron, 10);
        if (open) chevron.RenderTransform = new RotateTransform(90);
        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Children =
            {
                chevron,
                LibraryLook.Cap($"{MacText.T("BANCO")} {bank + 1:00}"),
                new TextBlock
                {
                    Text = used == 0 ? $" · {MacText.T("vacío")}" : $" · {used} {MacText.T("de")} 4",
                    FontSize = 10.5, FontWeight = FontWeight.Medium, LetterSpacing = 0.2, VerticalAlignment = VerticalAlignment.Center,
                },
            },
        };
        var toggle = new Button { Name = $"Bank{bank + 1:00}Toggle", Content = label, Classes = { "lib-bank" } };
        Avalonia.Automation.AutomationProperties.SetName(toggle, $"{MacText.T("BANCO")} {bank + 1:00}");
        toggle.Click += (_, _) => { bankOpen[bank] = !open; RebuildPedalRows(); };
        header.Children.Add(toggle);
        var more = Kebab($"{MacText.T("Acciones del banco")} {bank + 1:00}", () => BankMenu(bank * 4));
        Grid.SetColumn(more, 1);
        header.Children.Add(more);
        return header;
    }

    /// <summary>L9: three 3 px dots, 3 px apart, drawn (a text glyph sits high or low depending on the font).</summary>
    const string KebabDots = "M0 1.5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0M6 1.5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0M12 1.5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0";

    Button Kebab(string name, Func<IReadOnlyList<HeaderMenuItem>?> items, bool? enabled = null)
    {
        var more = new Button
        {
            Content = Icons.Make(KebabDots, 15, 15, filled: true, viewHeight: 3, height: 3), Classes = { "lib-kebab" },
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = enabled ?? Online,
        };
        Avalonia.Automation.AutomationProperties.SetName(more, name);
        // Built on demand: 256 rows with their menus built up front would slow every refresh.
        more.Click += (_, _) => ToggleKebabMenu(more, items, name);
        return more;
    }

    Control SlotRow(PedalSlot slot)
    {
        bool current = Highlighted == slot.Slot;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,30,*,Auto,Auto,Auto,Auto"), Tag = slot.Slot };
        if (Selecting)
        {
            var check = new CheckBox { IsChecked = selected.Contains(slot.Slot), Classes = { "lib-check" } };
            Avalonia.Automation.AutomationProperties.SetName(check, $"{MacText.T("Seleccionar")} {slot.Position}");
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) selected.Add(slot.Slot); else selected.Remove(slot.Slot);
                if (grid.Parent is Border owner) owner.Classes.Set("sel", check.IsChecked == true);
                UpdatePickBar();
            };
            grid.Children.Add(check);
        }
        var code = new TextBlock { Text = slot.Position, FontSize = 11, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        Grid.SetColumn(code, 1);
        grid.Children.Add(code);
        Control name;
        if (renaming == slot.Slot) name = RenameBox(slot);
        else
        {
            var text = new TextBlock { Text = slot.Empty ? MacText.T("vacío") : slot.Name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (slot.Empty) { text.FontStyle = FontStyle.Italic; text.Foreground = UiTheme.Text3; }
            else if (current) { text.Foreground = UiTheme.Text; text.FontWeight = FontWeight.Bold; }
            else text.Classes.Add("nm");
            name = text;
        }
        name.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(name, 2);
        grid.Children.Add(name);
        // Tag chips (T6, S7), dimmed when the slot's tags were made on another preset.
        if (SlotChips(slot) is { } chips)
        {
            Grid.SetColumn(chips, 3);
            grid.Children.Add(chips);
        }
        // Scene badge: only while connected and for a preset that exists (the list offline is the remembered one, greyed).
        if (Online && !slot.Empty && host.SceneCounts.TryGetValue(slot.Slot, out int scenes) && scenes > 0)
        {
            var badge = LibraryLook.SceneBadge(scenes);
            Grid.SetColumn(badge, 4);
            grid.Children.Add(badge);
        }
        if (currentSlot == slot.Slot && unsaved)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Fill = UiTheme.Accent, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(dot, MacText.T("Sin guardar"));
            Grid.SetColumn(dot, 5);
            grid.Children.Add(dot);
        }
        var more = Kebab($"{MacText.T("Acciones de")} {slot.Position}", () => SlotMenu(slot));
        Grid.SetColumn(more, 6);
        grid.Children.Add(more);

        var row = new Border { Name = $"Slot{slot.Slot}", Tag = slot.Slot, Height = 26, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(0, 0, 6, 0), Child = grid, Classes = { "lib-row" } };
        if (current) row.Classes.Add("cur");
        if (slot.Empty) row.Classes.Add("empty");
        if (Selecting && selected.Contains(slot.Slot)) row.Classes.Add("sel");
        row.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            if (Online) ShowMenu(row, grid, SlotMenu(slot), $"{MacText.T("Acciones de")} {slot.Position}", PlacementMode.Pointer, 0);
        };
        // Drag a slot onto another to swap them (that is how presets are reordered on the pedal).
        DragDrop.SetAllowDrop(row, true);
        if (Online) DragCursor.Apply(row);
        // A press is a click until the pointer travels DragThreshold: only then the drag starts, so a click is never swallowed.
        Point? pressedAt = null;
        bool dragging = false;
        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            pedalList.Focus();
            pressedAt = null;
            if (e.ClickCount == 2)
            {
                // Double click on the name renames. Decided here (not by DoubleTapped on the name) because the first click may
                // have rebuilt the rows, and a double tap needs the very control that got the first press.
                if (Online && !slot.Empty && renaming != slot.Slot && OverName(row, e)) { e.Handled = true; BeginRename(slot.Slot); }
                return;
            }
            if (e.ClickCount == 1) { pressedAt = e.GetPosition(row); dragging = false; }
        };
        row.PointerMoved += async (_, e) =>
        {
            if (pressedAt is not Point origin || dragging || !Online || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            var now = e.GetPosition(row);
            if (Math.Abs(now.X - origin.X) < DragThreshold && Math.Abs(now.Y - origin.Y) < DragThreshold) return;
            pressedAt = null;
            dragging = true;
            try { await BeginDrag(e, slot.Slot); }
            catch (Exception error) when (error is not OutOfMemoryException) { host.Announce(MacText.T("No se pudo completar:") + $" {error.Message}"); }
            finally { dragging = false; }
        };
        row.PointerReleased += (_, e) =>
        {
            bool click = e.InitialPressMouseButton == MouseButton.Left && pressedAt is not null && !dragging && new Rect(row.Bounds.Size).Contains(e.GetPosition(row));
            pressedAt = null;
            if (click) ChooseRow(slot);
        };
        row.PointerCaptureLost += (_, _) => pressedAt = null;
        row.AddHandler(DragDrop.DragEnterEvent, (_, _) => row.Classes.Add("drop"));
        row.AddHandler(DragDrop.DragLeaveEvent, (_, _) => row.Classes.Remove("drop"));
        row.AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = DragDropEffects.Move; e.Handled = true; });
        row.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            row.Classes.Remove("drop");
            var text = e.DataTransfer.TryGetText();
            if (text?.StartsWith("slot:", StringComparison.Ordinal) == true && int.TryParse(text[5..], out var source) && source != slot.Slot)
            {
                e.Handled = true;
                await Guarded(() => SwapPedalAsync(source, slot.Slot));
            }
        });
        return row;
    }

    /// <summary>Whether the press landed on the preset's name (its cell, not only the glyphs).</summary>
    static bool OverName(Border row, PointerPressedEventArgs press)
    {
        var name = row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Parent is Grid && Grid.GetColumn(t) == 2);
        return name is not null && new Rect(name.Bounds.Size).Contains(press.GetPosition(name));
    }

    // ---------- choosing a row: click, Enter/Space, arrows ----------

    /// <summary>The row painted as the chosen one: what the user just picked, otherwise the window's active preset.</summary>
    int? Highlighted => picked ?? currentSlot;

    /// <summary>A click or Enter/Space on a row. Empty slots never load; in select mode the row toggles its check box.</summary>
    void ChooseRow(PedalSlot slot)
    {
        if (slot.Empty) return;
        if (Selecting)
        {
            if (RowOf(slot.Slot)?.GetLogicalDescendants().OfType<CheckBox>().FirstOrDefault() is { } check) check.IsChecked = check.IsChecked != true;
            return;
        }
        Pick(slot.Slot, load: true);
    }

    Border? RowOf(int slot) => pedalRows.Children.OfType<Border>().FirstOrDefault(r => r.Tag is int n && n == slot);

    /// <summary>Marks <paramref name="slot"/> as the chosen row and, when the pedal is connected, asks the window to switch to it.</summary>
    void Pick(int slot, bool load)
    {
        picked = slot;
        PaintHighlight();
        RowOf(slot)?.BringIntoView();
        if (load && Online) PedalSlotSelected?.Invoke(slot);
    }

    /// <summary>Moves the chosen-row look in place (rebuilding here would replace the row under a double click).</summary>
    void PaintHighlight()
    {
        foreach (var row in pedalRows.Children.OfType<Border>())
        {
            if (row.Tag is not int slot) continue;
            bool on = Highlighted == slot;
            row.Classes.Set("cur", on);
            if (row.Child is not Grid grid || grid.Children.OfType<TextBlock>().FirstOrDefault(t => Grid.GetColumn(t) == 2 && t.FontStyle != FontStyle.Italic) is not { } name) continue;
            name.Classes.Set("nm", !on);
            if (on) { name.Foreground = UiTheme.Text; name.FontWeight = FontWeight.Bold; }
            else { name.ClearValue(TextBlock.ForegroundProperty); name.ClearValue(TextBlock.FontWeightProperty); }
        }
    }

    /// <summary>Up/Down move the chosen row over the presets that can load (bank headers and empty slots are skipped), Home/End go to the ends.</summary>
    void OnPedalKey(object? sender, KeyEventArgs args)
    {
        if (args.Handled || args.Source is TextBox || (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) != 0) return;
        var loadable = visibleSlots.Where(s => !s.Empty).ToList();
        int? anchor = Highlighted;
        PedalSlot? target;
        switch (args.Key)
        {
            case Key.Down: target = anchor is { } below ? loadable.FirstOrDefault(s => s.Slot > below) : loadable.FirstOrDefault(); break;
            case Key.Up: target = anchor is { } above ? loadable.LastOrDefault(s => s.Slot < above) : loadable.LastOrDefault(); break;
            case Key.Home: target = loadable.FirstOrDefault(); break;
            case Key.End: target = loadable.LastOrDefault(); break;
            case Key.Enter or Key.Space:
                args.Handled = true;
                if (anchor is { } chosen && loadable.FirstOrDefault(s => s.Slot == chosen) is { } same) ChooseRow(same);
                return;
            default: return;
        }
        args.Handled = true;
        if (target is not null) Pick(target.Slot, load: !Selecting);
    }

    /// <summary>The items of a bank's menu; <paramref name="bank"/> is the bank's first slot.</summary>
    IReadOnlyList<HeaderMenuItem> BankMenu(int bank) =>
    [
        new(MacText.T("Copiar banco a…"), null, () => Fire(() => CopyBankAsync(bank / 4))),
        new(MacText.T("Mover banco a…"), null, () => Fire(() => MoveBankAsync(bank / 4)), Enabled: host.SupportsBankMove),
        new(MacText.T("Nivelar volumen…"), null, () => Fire(() => host.LevelBankAsync(bank)), Enabled: Online,
            Tooltip: Online ? MacText.T("Iguala el volumen de los 4 presets del banco (escuchar, ajustar y escribir solo los cambios).") : MacText.T("Conecta la GP-200 para nivelar el volumen.")),
    ];

    IReadOnlyList<HeaderMenuItem> SlotMenu(PedalSlot slot) =>
    [
        new(MacText.T("Renombrar"), null, () => BeginRename(slot.Slot)),
        new(MacText.T("Duplicar en…"), null, () => Fire(() => DuplicatePedalAsync(slot.Slot))),
        new(MacText.T("Mover a…"), null, () => Fire(() => MovePedalAsync(slot.Slot))),
        new(MacText.T("Intercambiar con…"), null, () => Fire(() => SwapWithAsync(slot.Slot))),
        new(MacText.T("Exportar .prst"), Icons.Export, () => Fire(() => ExportAsync(slot.Slot))),
        new(MacText.T("Eliminar (vaciar slot)"), null, () => Fire(() => ClearPedalAsync(slot.Slot))),
        TagsMenuItem(SlotTarget(slot)),
        HeaderMenuItem.Separator,
        .. BankMenu(slot.Slot / 4 * 4),
    ];

    // ---------- Custom not detected on the Custom catalog (usb-fixes S1) ----------

    static Border StockBanner(ILibraryHost host)
    {
        var action = UiButtons.Text(ButtonKind.Header, MacText.T(FirmwareSession.StockActionText), true);
        action.Name = "SwitchToStock";
        action.HorizontalAlignment = HorizontalAlignment.Left;
        action.Click += async (_, _) =>
        {
            try { await host.SwitchToStockAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException) { host.Announce(error.Message); }
        };
        var text = new TextBlock
        {
            Name = "StockBannerText", Text = MacText.T(FirmwareSession.StockBannerText), FontSize = 11, LineHeight = 14,
            Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap,
        };
        return new Border
        {
            Name = "StockBanner", Margin = new Thickness(12, 0), Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(7),
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 6, Children = { text, action } },
        };
    }

    /// <summary>Shows the banner while the host reports the Custom catalog on a pedal that is not Custom.</summary>
    internal void UpdateStockBanner() => stockBanner.IsVisible = host.SuggestStock;

    // ---------- changes made on the pedal itself (usb-fixes S4) ----------

    /// <summary>The window saw the pedal change its presets: the next confirmation reads the whole list first.</summary>
    internal void MarkPedalStale() => memory.Stale = true;
    internal bool PedalStale => memory.Stale;

    /// <summary>
    /// Before a confirmation that names slots: the whole list when the pedal changed it, otherwise those slots again, so
    /// the confirmation names what is stored now. A failed read keeps the last names (the write still reads them itself).
    /// </summary>
    async Task FreshNamesAsync(IPedalBank pedal, params int[] slots)
    {
        try
        {
            if (memory.Stale)
            {
                await RefreshPedalAsync();
                return;
            }
            foreach (int slot in slots.Distinct())
            {
                var read = await pedal.ReadSlotAsync(slot);
                int index = PedalSlots.FindIndex(s => s.Slot == slot);
                if (index >= 0) PedalSlots[index] = read;
                int kept = memory.Slots.FindIndex(s => s.Slot == slot);
                if (kept >= 0) memory.Slots[kept] = read;
            }
            RebuildPedalRows();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            host.Announce(MacText.T("No se pudo leer la lista del pedal:") + $" {error.Message}");
        }
    }

    // ---------- operations ----------

    IPedalBank? RequirePedal()
    {
        if (host.Pedal is { } pedal)
        {
            if (!host.Busy) return pedal;
            host.Announce(MacText.T("Espera a que termine la edición en vivo antes de cambiar presets en el pedal."));
            return null;
        }
        host.Announce(MacText.T("Conecta la GP-200 para leer, reordenar, renombrar o borrar sus presets. Los presets de este Mac siguen disponibles."));
        return null;
    }

    /// <summary>Moving, copying or swapping a slot or bank onto itself could clear it on the pedal: refused before any write.</summary>
    bool Same(int source, int destination)
    {
        if (source != destination) return false;
        host.Announce(MacText.T("Elige una posición distinta de la de origen."));
        return true;
    }

    string Backup(string what) => $"{what}\n\n" + MacText.T("Antes de escribir se guarda un respaldo automático en") + $" {host.AutomaticBackupFolder}. " + MacText.T("Para poder restaurar todo después, usa antes «…» → «Respaldar los 256 presets».");
    string SlotName(int slot) => PedalSlots.FirstOrDefault(s => s.Slot == slot) is { Empty: false } s ? $"{s.Position} «{s.Name}»" : BankService.Position(slot);

    internal Task RefreshPedalSafeAsync() => Guarded(RefreshPedalAsync);

    internal async Task RefreshPedalAsync()
    {
        // Offline the list read last time stays (L3); only a new read replaces it.
        if (host.Pedal is { } pedal)
        {
            var read = await pedal.ReadAllAsync();
            PedalSlots.Clear();
            PedalSlots.AddRange(read);
            memory.Slots = [.. read];
            memory.LastRead = DateTime.Now;
            bool changedOnPedal = memory.Stale;
            memory.Stale = false;
            // The host rereads what it knows about scenes (it may call RefreshSceneBadges again when that read ends).
            host.PedalListRead(changedOnPedal);
        }
        UpdateSelectable();
        UpdateNotice();
        RebuildPedalRows();
    }

    /// <summary>Runs one pedal write: refused while a live edit is sending, errors reported, the active preset reread afterwards.</summary>
    async Task Run(Func<IPedalBank, Task> write, string done, IReadOnlyCollection<int> slots)
    {
        if (RequirePedal() is not { } pedal) return;
        host.PedalSlotsWritten(slots); // whatever happens next, what was remembered about these slots is stale (S5)
        try
        {
            await write(pedal);
            host.Announce(done);
        }
        catch (NotSupportedException) when (host.SuggestStock)
        {
            // The Custom (MX42) catalog refused before sending: explain it and offer the Stock profile (usb-fixes S1).
            host.Announce(MacText.T(FirmwareSession.StockRefusalText));
            UpdateStockBanner();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            host.Announce(MacText.T("No se pudo completar:") + $" {error.Message}");
        }
        finally
        {
            await host.AfterPedalWriteAsync();
            try { await RefreshPedalAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException) { host.Announce(MacText.T("No se pudo leer la lista del pedal:") + $" {error.Message}"); }
        }
    }

    /// <summary>The four slots of the bank that starts at <paramref name="first"/> (banks are addressed by their first slot).</summary>
    static IEnumerable<int> BankSlots(int first) => Enumerable.Range(first, 4).Where(slot => slot is >= 0 and < 256);

    int? renaming;
    Task last = Task.CompletedTask;

    /// <summary>Completes when the last rename started from the list has finished (tests await it).</summary>
    internal Task Idle() => last;

    /// <summary>Turns the slot's name into a text box in the list: Enter renames on the pedal, Escape or leaving cancels.</summary>
    internal void BeginRename(int slot)
    {
        if (RequirePedal() is null) return;
        renaming = slot;
        bankOpen[slot / 4] = true;
        if (pedalTab.IsChecked != true) Show(true);
        RebuildPedalRows();
    }

    void EndRename()
    {
        renaming = null;
        RebuildPedalRows();
    }

    Control RenameBox(PedalSlot slot)
    {
        var box = new TextBox { Name = "RenameBox", Text = slot.Name, MaxLength = 16, FontSize = 13, Padding = new Thickness(4, 1), MinHeight = 22 };
        Avalonia.Automation.AutomationProperties.SetName(box, $"{MacText.T("Nuevo nombre para")} {slot.Position}");
        bool done = false;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                done = true;
                string name = box.Text ?? "";
                EndRename();
                if (name != slot.Name) last = Guarded(() => RenamePedalAsync(slot.Slot, name));
            }
            else if (e.Key == Avalonia.Input.Key.Escape)
            {
                e.Handled = true;
                done = true;
                EndRename();
            }
        };
        box.LostFocus += (_, _) => { if (!done && !rebuilding && renaming == slot.Slot) { done = true; EndRename(); } };
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        return box;
    }

    internal async Task RenamePedalAsync(int slot, string name)
    {
        if (RequirePedal() is null) return;
        if (!ValidName.IsMatch(name))
        {
            host.Announce(MacText.T("El nombre debe tener de 1 a 16 caracteres ASCII imprimibles."));
            return;
        }
        await Run(p => p.RenameAsync(slot, name), $"{BankService.Position(slot)} → {name}", [slot]);
    }

    internal async Task DuplicatePedalAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Duplicar en…")) is not int destination || Same(slot, destination)) return;
        await FreshNamesAsync(host.Pedal!, slot, destination);
        if (!await host.Pedal!.IsEmptyAsync(destination) &&
            !await host.ConfirmAsync(Backup($"{MacText.T("Se reemplazará")} {SlotName(destination)} {MacText.T("con una copia de")} {SlotName(slot)}.")))
            return;
        await Run(p => p.CopyAsync(slot, destination, false), $"{SlotName(slot)} → {BankService.Position(destination)}", [destination]);
    }

    internal async Task MovePedalAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Mover a…")) is not int destination || Same(slot, destination)) return;
        await FreshNamesAsync(host.Pedal!, slot, destination);
        string replaces = await host.Pedal!.IsEmptyAsync(destination) ? "" : $" {MacText.T("Se reemplazará")} {SlotName(destination)}.";
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se moverá")} {SlotName(slot)} {MacText.T("a")} {BankService.Position(destination)} {MacText.T("y su posición quedará vacía.")}{replaces}"))) return;
        await Run(p => p.CopyAsync(slot, destination, true), $"{SlotName(slot)} → {BankService.Position(destination)}", [slot, destination]);
    }

    async Task SwapWithAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Intercambiar con…")) is not int other) return;
        await SwapPedalAsync(slot, other);
    }

    internal async Task SwapPedalAsync(int first, int second)
    {
        if (RequirePedal() is not { } pedal || Same(first, second)) return;
        await FreshNamesAsync(pedal, first, second);
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se intercambiarán")} {SlotName(first)} {MacText.T("y")} {SlotName(second)}."))) return;
        await Run(p => p.SwapAsync(first, second), $"{BankService.Position(first)} ⇄ {BankService.Position(second)}", [first, second]);
    }

    internal async Task ClearPedalAsync(int slot)
    {
        if (RequirePedal() is not { } pedal) return;
        await FreshNamesAsync(pedal, slot);
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se vaciará")} {SlotName(slot)}."))) return;
        await Run(p => p.ClearAsync(slot), $"{BankService.Position(slot)} " + MacText.T("vacío"), [slot]);
    }

    internal Task CopyBankAsync(int bank) => BankAsync(bank, move: false);
    internal Task MoveBankAsync(int bank) => BankAsync(bank, move: true);

    async Task BankAsync(int bank, bool move)
    {
        if (move && !host.SupportsBankMove)
        {
            host.Announce(MacText.T("Mover un banco completo solo está disponible con el firmware Custom (perfil MX42)."));
            return;
        }
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T(move ? "Mover banco a…" : "Copiar banco a…")) is not int target) return;
        int source = bank * 4, destination = target / 4 * 4;
        if (Same(source, destination)) return;
        string what = $"{MacText.T(move ? "Se moverá el banco" : "Se copiará el banco")} {source / 4 + 1:00} {MacText.T("sobre el banco")} {destination / 4 + 1:00}.";
        if (!await host.ConfirmAsync(Backup(what))) return;
        await Run(p => p.CopyBankAsync(source, destination, move), what, [.. BankSlots(destination), .. move ? BankSlots(source) : Enumerable.Empty<int>()]);
    }

    async Task<string?> ExportAsync(int slot, bool announce = true)
    {
        if (RequirePedal() is not { } pedal) return null;
        var folder = Path.Combine(Path.GetDirectoryName(host.BackupRoot.TrimEnd(Path.DirectorySeparatorChar)) ?? host.BackupRoot, "GP200 Exportados");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"{BankService.Position(slot)} {Safe(PedalSlots.FirstOrDefault(s => s.Slot == slot)?.Name)}.prst");
        await File.WriteAllBytesAsync(file, await pedal.ReadAsync(slot));
        if (announce) host.Announce($"{MacText.T("Exportado en")} {file}");
        return file;
    }

    static string Safe(string? name) => Regex.Replace(name ?? "", "[^A-Za-z0-9 _-]", "_").Trim();

    /// <summary>Subfolder of <see cref="ILibraryHost.BackupRoot"/> for backups made from the firmware assistant (usb-fixes S5).</summary>
    internal const string BeforeFirmwareFolder = "antes de actualizar";
    const string DateFormat = "yyyy-MM-dd HH-mm-ss";

    /// <summary>
    /// Reads all 256 presets into a new dated folder under <see cref="ILibraryHost.BackupRoot"/> (or its "antes de
    /// actualizar" subfolder), plus the identity, global settings and footswitch records the connected firmware answers,
    /// each in its own file, and a manifest listing what was saved and what could not be read (usb-fixes S5).
    /// </summary>
    internal async Task<string?> BackupAsync(bool beforeFirmware = false)
    {
        if (RequirePedal() is not { } pedal) return null;
        var made = DateTime.Now;
        string root = beforeFirmware ? Path.Combine(host.BackupRoot, BeforeFirmwareFolder) : host.BackupRoot;
        string folder = Path.Combine(root, made.ToString(DateFormat));
        Directory.CreateDirectory(folder);
        await FullBackup.WriteAllAsync(folder, pedal, host.ReadDevicePartsAsync, made, beforeFirmware);
        host.Announce($"{MacText.T("Respaldo guardado en")} {folder}");
        return folder;
    }

    /// <summary>Every complete backup (256 presets) at the root and in "antes de actualizar", newest first.</summary>
    internal IReadOnlyList<BackupChoice> ListBackups()
    {
        IEnumerable<BackupChoice> In(string root, bool beforeFirmware) => !Directory.Exists(root) ? [] :
            Directory.GetDirectories(root)
                .Where(d => Directory.GetFiles(d, "*.prst").Length == 256)
                .Select(d => DateTime.TryParseExact(Path.GetFileName(d), DateFormat, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when)
                    ? new BackupChoice(d, when, beforeFirmware) : null)
                .OfType<BackupChoice>();
        return [.. In(host.BackupRoot, false).Concat(In(Path.Combine(host.BackupRoot, BeforeFirmwareFolder), true)).OrderByDescending(c => c.When)];
    }

    /// <summary>The user picks which complete backup to restore (usb-fixes S6); same confirmation and write as before.</summary>
    internal async Task RestoreAsync()
    {
        if (RequirePedal() is null) return;
        var choices = ListBackups();
        if (choices.Count == 0)
        {
            host.Announce(MacText.T("No hay respaldos completos para restaurar."));
            return;
        }
        if (await host.ChooseBackupAsync(choices) is not { } chosen || choices.All(c => c.Folder != chosen)) return;
        var choice = choices.First(c => c.Folder == chosen);
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se restaurarán los 256 presets del respaldo")} {choice.Label}."))) return;
        var presets = Directory.GetFiles(chosen, "*.prst").Order().Select(File.ReadAllBytes).ToList();
        if (presets.Count != 256)
        {
            host.Announce(MacText.T("No hay respaldos completos para restaurar."));
            return;
        }
        await Run(p => p.ReplaceManyAsync(0, presets), $"{MacText.T("Restaurado")} {choice.Label}", [.. Enumerable.Range(0, Math.Min(presets.Count, 256))]);
    }

    /// <summary>Sends presets from this Mac into consecutive slots starting where the user chooses.</summary>
    internal async Task SendToPedalAsync(IReadOnlyList<byte[]> presets)
    {
        if (RequirePedal() is null || presets.Count == 0 || await host.AskSlotAsync(MacText.T("Enviar a la GP-200 desde…")) is not int first) return;
        if (first + presets.Count > 256)
        {
            host.Announce(MacText.T("No caben a partir de esa posición."));
            return;
        }
        string last = BankService.Position(first + presets.Count - 1);
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se escribirán")} {presets.Count} {MacText.T("presets de")} {BankService.Position(first)} {MacText.T("a")} {last}."))) return;
        await Run(p => p.ReplaceManyAsync(first, presets), $"{presets.Count} → {BankService.Position(first)}", [.. Enumerable.Range(first, Math.Max(0, Math.Min(presets.Count, 256 - first)))]);
    }
}
