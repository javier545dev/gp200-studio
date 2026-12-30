// "Historial" rail area (odd/tasks/roadmap-songs-live.md S6 / T6 and S5 / T5), two tabs over the real backup folders:
//  - Respaldos: the full backups (app and agent folders, newest first), the 256 slots of the selected one with the name read from
//    each .prst, a preview that opens a slot as a local document ("En este Mac") and "Restaurar en la GP-200", which hands the slot
//    and its bytes to the host: the library's own guarded write (confirmation, automatic backup), never a write path of this view.
//  - Diario: the agent's write journal (tool, slot, time, status, approval), the change lines of the selected entry, "Comparar A/B"
//    (its before and after presets as two local documents the editor switches between) and "Abrir antes en el editor".
// Reads come from one injectable root (the host's), and the view never opens MIDI or writes a file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>What the history view needs from the main window: the folder to read and the three things it can ask for.</summary>
internal interface IHistoryHost
{
    /// <summary>The backups folder ("GP200 Respaldos"); tests point it at a temp folder.</summary>
    string Root { get; }
    /// <summary>Opens a preset as a local document and shows it in the editor; nothing is written.</summary>
    void OpenPreset(byte[] bytes, string name);
    /// <summary>Opens the before (A) and after (B) presets as local documents with an A/B switch in the editor; nothing is written.</summary>
    void OpenComparison(byte[] before, byte[] after, string name);
    /// <summary>Writes one preset to one slot through the library's guarded write (confirmation and backup included).</summary>
    Task RestoreAsync(int slot, byte[] bytes);
}

internal sealed class HistoryAreaView : AreaView
{
    internal const string WindowKey = "HistoryWindow";

    readonly IHistoryHost host;
    readonly HistoryStore store;
    readonly ListBox tabs;
    readonly ListBox backupList = Rows("BackupList");
    readonly ListBox slotList = Rows("SlotList");
    readonly ListBox journalList = Rows("JournalList");
    readonly Grid respaldos, diario;
    readonly Control backupsEmpty, slotsHint, journalEmpty, journalHint;
    readonly StackPanel journalDetail = new() { Name = "JournalDetail", Spacing = 4 };
    readonly StackPanel journalChanges = new() { Name = "JournalChanges", Spacing = 3 };
    readonly Border journalDetailPanel;
    readonly Button slotOpen, slotRestore, journalCompare, journalOpenBefore, reload;
    IReadOnlyList<HistoryBackup> backups = [];
    IReadOnlyList<HistoryBackupSlot> slots = [];
    IReadOnlyList<HistoryJournalEntry> journal = [];
    bool restoring;

    internal HistoryAreaView(IHistoryHost host)
        : base(MacText.T("Historial"), "", 1100, 680)
    {
        this.host = host;
        store = new HistoryStore(host.Root);
        Title = MacText.T("GP-200 · Historial");
        MinWidth = 860;
        MinHeight = 480;
        SetSubtitle(host.Root);

        reload = AreaKit.ReloadButton("HistoryReload");
        reload.Click += (_, _) => Reload();
        AddHeaderAction(reload);

        tabs = AreaKit.Tabs("HistoryTabs", [MacText.T("Respaldos"), MacText.T("Diario")], 0);
        tabs.Width = 280;
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        tabs.SelectionChanged += (_, _) => ShowTab();

        // Respaldos: backups on the left, the slots of the selected one on the right.
        backupsEmpty = AreaKit.Empty(Icons.Backup, MacText.T("No hay respaldos completos todavía."), MacText.T("Los respaldos de la app y del agente aparecen aquí."));
        backupsEmpty.Name = "BackupsEmpty";
        slotsHint = Hint(MacText.T("Elige un respaldo para ver sus 256 slots."), "SlotsHint");
        respaldos = TwoColumns(Stacked(backupList, backupsEmpty), Stacked(slotList, slotsHint), "380,12,*");
        backupList.SelectionChanged += (_, _) => LoadSlots();
        slotList.SelectionChanged += (_, _) => UpdateSlotButtons();
        slotList.DoubleTapped += (_, _) => OpenSelectedSlot();

        // Diario: entries on the left, the selected entry's details and change lines on the right.
        journalEmpty = AreaKit.Empty(Icons.Agent, MacText.T("No hay entradas en el diario del agente."), MacText.T("Cada escritura del agente deja una entrada con su antes y su después."));
        journalEmpty.Name = "JournalEmpty";
        journalHint = Hint(MacText.T("Elige una entrada para ver sus cambios."), "JournalHint");
        journalDetailPanel = new Border
        {
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = new StackPanel
                {
                    Spacing = 12, Margin = new Thickness(14),
                    Children = { journalDetail, AreaKit.SectionLabel(MacText.T("Cambios")), journalChanges },
                },
            },
            IsVisible = false,
        };
        diario = TwoColumns(Stacked(journalList, journalEmpty), Stacked(journalDetailPanel, journalHint), "*,12,380");
        journalList.SelectionChanged += (_, _) => ShowEntry();

        slotOpen = AreaKit.IconButton(Icons.Import, MacText.T("Abrir en el editor"), "SlotOpen");
        slotOpen.Click += (_, _) => OpenSelectedSlot();
        slotRestore = AreaKit.Primary(AreaKit.IconButton(Icons.Backup, MacText.T("Restaurar en la GP-200"), "SlotRestore"));
        slotRestore.Click += async (_, _) => await RestoreSelectedSlotAsync();
        journalOpenBefore = AreaKit.IconButton(Icons.Undo, MacText.T("Abrir antes en el editor"), "JournalOpenBefore");
        journalOpenBefore.Click += (_, _) => OpenBefore();
        journalCompare = AreaKit.Primary(AreaKit.IconButton(Icons.Scenes, MacText.T("Comparar A/B"), "JournalCompare"));
        journalCompare.Click += (_, _) => Compare();

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,12,*") };
        content.Children.Add(tabs);
        Grid.SetRow(respaldos, 2);
        Grid.SetRow(diario, 2);
        content.Children.Add(respaldos);
        content.Children.Add(diario);
        Body = content;

        Reload();
        ShowTab();
    }

    // ---------- layout helpers ----------

    static ListBox Rows(string name) => new() { Name = name, SelectionMode = SelectionMode.Single };

    static TextBlock Hint(string text, string name) => new()
    {
        Name = name, Text = text, FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300,
    };

    /// <summary>A list card with its empty state or hint laid over it (only one of the two shows).</summary>
    static Control Stacked(Control list, Control overlay)
    {
        var grid = new Grid();
        grid.Children.Add(list);
        grid.Children.Add(overlay);
        return AreaKit.TablePanel(grid);
    }

    static Grid TwoColumns(Control left, Control right, string columns)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    void ShowTab()
    {
        bool journalTab = tabs.SelectedIndex == 1;
        respaldos.IsVisible = !journalTab;
        diario.IsVisible = journalTab;
        if (journalTab) SetFooter(null, journalOpenBefore, journalCompare);
        else SetFooter(null, slotOpen, slotRestore);
        UpdateSlotButtons();
        UpdateJournalButtons();
    }

    /// <summary>Rereads both folders (the header reload); keeps nothing selected.</summary>
    internal void Reload()
    {
        backups = store.Backups();
        backupList.Items.Clear();
        foreach (var backup in backups) backupList.Items.Add(BackupRow(backup));
        backupsEmpty.IsVisible = backups.Count == 0;
        journal = store.Journal();
        journalList.Items.Clear();
        foreach (var entry in journal) journalList.Items.Add(JournalRow(entry));
        journalEmpty.IsVisible = journal.Count == 0;
        LoadSlots();
        ShowEntry();
    }

    // ---------- Respaldos ----------

    static TextBlock Cell(string text, IBrush? brush = null, double size = 12.5, FontWeight? weight = null, bool italic = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? UiTheme.Text, FontWeight = weight ?? FontWeight.Normal, FontStyle = italic ? FontStyle.Italic : FontStyle.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontFeatures = [FontFeature.Parse("tnum")],
    };

    static string OriginLabel(BackupOrigin origin) => origin switch
    {
        BackupOrigin.Agent => MacText.T("agente"),
        BackupOrigin.BeforeFirmware => MacText.T("antes de actualizar"),
        _ => MacText.T("aplicación"),
    };

    static string PresetCount(int count) => string.Format(count == 1 ? MacText.T("{0} preset") : MacText.T("{0} presets"), count);

    static Control BackupRow(HistoryBackup backup)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,112"), VerticalAlignment = VerticalAlignment.Center };
        var count = Cell(PresetCount(backup.Presets), UiTheme.Text2, 11.5);
        count.Margin = new Thickness(8, 0);
        var origin = Cell(OriginLabel(backup.Origin), UiTheme.Text3, 11.5);
        origin.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(Cell(backup.When.ToString("yyyy-MM-dd HH:mm:ss")));
        Grid.SetColumn(count, 1);
        grid.Children.Add(count);
        Grid.SetColumn(origin, 2);
        grid.Children.Add(origin);
        return grid;
    }

    static Control SlotRow(HistoryBackupSlot slot)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("54,*"), VerticalAlignment = VerticalAlignment.Center };
        var (text, brush, italic) = slot.State switch
        {
            SlotState.Preset => (slot.Name, UiTheme.Text, false),
            SlotState.Empty => (MacText.T("vacío"), UiTheme.Text3, true),
            SlotState.Unreadable => (MacText.T("ilegible"), UiTheme.Danger, true),
            _ => (MacText.T("sin archivo"), UiTheme.Text3, true),
        };
        var name = Cell(text, brush, italic: italic);
        Grid.SetColumn(name, 1);
        grid.Children.Add(Cell(slot.Position, UiTheme.Text2, 11.5));
        grid.Children.Add(name);
        return grid;
    }

    HistoryBackup? SelectedBackup => backupList.SelectedIndex is >= 0 and var index && index < backups.Count ? backups[index] : null;
    HistoryBackupSlot? SelectedSlot => slotList.SelectedIndex is >= 0 and var index && index < slots.Count ? slots[index] : null;

    void LoadSlots()
    {
        slotList.Items.Clear();
        slots = [];
        if (SelectedBackup is { } backup)
        {
            slots = store.Slots(backup);
            foreach (var slot in slots) slotList.Items.Add(SlotRow(slot));
        }
        slotsHint.IsVisible = slots.Count == 0;
        UpdateSlotButtons();
    }

    void UpdateSlotButtons()
    {
        // A slot that has no file or a damaged one has nothing to preview or to restore.
        bool usable = SelectedSlot is { State: SlotState.Preset or SlotState.Empty };
        slotOpen.IsEnabled = usable;
        slotRestore.IsEnabled = usable && !restoring;
    }

    (HistoryBackup Backup, HistoryBackupSlot Slot, byte[] Bytes)? ReadSelectedSlot()
    {
        if (SelectedBackup is not { } backup || SelectedSlot is not { File: { } file, State: SlotState.Preset or SlotState.Empty } slot) return null;
        try { return (backup, slot, File.ReadAllBytes(file)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus(error.Message, error: true);
            return null;
        }
    }

    void OpenSelectedSlot()
    {
        if (ReadSelectedSlot() is not { } read) return;
        var (backup, slot, bytes) = read;
        string label = slot.State == SlotState.Empty ? MacText.T("vacío") : slot.Name;
        host.OpenPreset(bytes, $"{backup.Name} {slot.Position} {label}.prst");
    }

    async Task RestoreSelectedSlotAsync()
    {
        if (restoring || ReadSelectedSlot() is not { } read) return;
        var (_, slot, bytes) = read;
        restoring = true;
        UpdateSlotButtons();
        try { await host.RestoreAsync(slot.Slot, bytes); }
        catch (Exception error) when (error is not OutOfMemoryException) { SetStatus(error.Message, error: true); }
        finally
        {
            restoring = false;
            UpdateSlotButtons();
        }
    }

    // ---------- Diario ----------

    static string Time(DateTime when) => when == default ? "" : when.ToString("yyyy-MM-dd HH:mm");

    static bool Failed(string status) => status is "fallo" or "verificacion-fallida" or "escenas-no-restauradas";

    /// <summary>The journal's status words are Spanish tokens; known ones read in the current language, any other shows as written.</summary>
    internal static string StatusText(string status) => status switch
    {
        "aplicado" or "pendiente" or "cancelado" or "fallo" or "verificacion-fallida" or "sin-verificar" or "posicion-cambiada" or "escribiendo" or "escenas-no-restauradas" => MacText.T(status),
        _ => status,
    };

    static string ApprovalText(string? approval) => approval switch
    {
        "aprobado por permiso" or "aprobado en el diálogo" => MacText.T(approval),
        null => "",
        _ => approval,
    };

    static Control JournalRow(HistoryJournalEntry entry)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,52,118,Auto"), VerticalAlignment = VerticalAlignment.Center };
        var tool = Cell(entry.Tool, weight: FontWeight.SemiBold);
        var status = Cell(StatusText(entry.Status), Failed(entry.Status) ? UiTheme.Danger : UiTheme.Text2, 11.5);
        status.Margin = new Thickness(8, 0, 0, 0);
        status.ClipToBounds = true;
        var approval = Cell(ApprovalText(entry.Approval), UiTheme.Text3, 11);
        approval.Margin = new Thickness(8, 0, 0, 0);
        var position = Cell(entry.Position, UiTheme.Text2, 11.5);
        var time = Cell(Time(entry.When), UiTheme.Text2, 11.5);
        Grid.SetColumn(position, 1);
        Grid.SetColumn(time, 2);
        // The status and the approval share the last column.
        var tail = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { status, approval } };
        Grid.SetColumn(tail, 3);
        grid.Children.Add(tool);
        grid.Children.Add(position);
        grid.Children.Add(time);
        grid.Children.Add(tail);
        return grid;
    }

    HistoryJournalEntry? SelectedEntry => journalList.SelectedIndex is >= 0 and var index && index < journal.Count ? journal[index] : null;

    void ShowEntry()
    {
        journalDetail.Children.Clear();
        journalChanges.Children.Clear();
        var entry = SelectedEntry;
        journalDetailPanel.IsVisible = entry is not null;
        journalHint.IsVisible = entry is null;
        if (entry is not null)
        {
            void Line(string label, string value)
            {
                if (value.Length > 0) journalDetail.Children.Add(AreaKit.KeyValue(label, new TextBlock { Text = value, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text }, 110));
            }
            Line(MacText.T("Herramienta"), entry.Tool);
            Line(MacText.T("Posición"), entry.Position);
            Line(MacText.T("Hora"), Time(entry.When));
            Line(MacText.T("Estado"), StatusText(entry.Status));
            Line(MacText.T("Aprobación"), ApprovalText(entry.Approval));
            Line(MacText.T("Nombre"), entry.BeforeName == entry.NewName || entry.NewName.Length == 0 ? entry.BeforeName : $"{entry.BeforeName} → {entry.NewName}");
            Line(MacText.T("Fallo"), entry.Error ?? "");
            if (entry.Changes.Count == 0)
                journalChanges.Children.Add(new TextBlock { Text = MacText.T("Sin cambios registrados."), FontSize = 12, Foreground = UiTheme.Text3, FontStyle = FontStyle.Italic });
            foreach (string change in entry.Changes)
                journalChanges.Children.Add(new TextBlock { Text = change, FontSize = 12, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap });
        }
        UpdateJournalButtons();
    }

    void UpdateJournalButtons()
    {
        journalOpenBefore.IsEnabled = SelectedEntry?.BeforeFile is not null;
        journalCompare.IsEnabled = SelectedEntry is { BeforeFile: not null, AfterFile: not null };
    }

    string EntryName(HistoryJournalEntry entry) => $"{entry.Position} {entry.Tool}";

    void OpenBefore()
    {
        if (SelectedEntry is not { BeforeFile: { } file } entry) return;
        if (ReadFile(file) is { } bytes) host.OpenPreset(bytes, $"{MacText.T("antes")} {EntryName(entry)}.prst");
    }

    void Compare()
    {
        if (SelectedEntry is not { BeforeFile: { } before, AfterFile: { } after } entry) return;
        if (ReadFile(before) is { } a && ReadFile(after) is { } b) host.OpenComparison(a, b, EntryName(entry));
    }

    byte[]? ReadFile(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus(error.Message, error: true);
            return null;
        }
    }
}
