// Our own (redesign T6, design/editor-signal-flow/04-signal-flow-pro.html): preset management on the pedal and on this Mac.
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace Gp200.Replica;

/// <summary>One of the 256 pedal positions ("01-A" … "64-D").</summary>
internal sealed record PedalSlot(int Slot, string Name, bool Empty)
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
}

/// <summary>Goaltoday BankService behind <see cref="IPedalBank"/>.</summary>
internal sealed class BankPedal : IPedalBank
{
    readonly BankService bank = new();
    public async Task<IReadOnlyList<PedalSlot>> ReadAllAsync() =>
        (await bank.ReadLibraryAsync()).Select(e => new PedalSlot(e.Slot, e.Document.Name, BankService.IsCleared(e.Document))).ToList();
    public async Task<byte[]> ReadAsync(int slot) => (await bank.ReadAsync(slot)).ToBytes();
    public async Task<bool> IsEmptyAsync(int slot) => BankService.IsCleared(await bank.ReadAsync(slot));
    public Task RenameAsync(int slot, string name) => bank.RenameAsync(slot, name);
    public Task CopyAsync(int source, int destination, bool move) => bank.CopyAsync(source, destination, move);
    public Task SwapAsync(int first, int second) => bank.SwapAsync(first, second);
    public Task ClearAsync(int slot) => bank.ClearAsync(slot);
    public Task CopyBankAsync(int source, int destination, bool move) => move ? bank.MoveBankAsync(source, destination) : bank.CopyBankAsync(source, destination);
    public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => bank.ReplaceManyAsync(first, presets.Select(b => new PresetDocument(b)).ToList());
}

internal sealed class LibraryPanel : DockPanel
{
    static readonly Regex ValidName = new("^[\\x20-\\x7e]{1,16}$");
    readonly ILibraryHost host;
    // Artboard .lib-list: banks and rows, built for the banks that are open (or that match the search).
    readonly StackPanel pedalRows = new() { Margin = new Thickness(0, 0, 0, 6) };
    readonly ScrollViewer pedalList;
    readonly Panel notice = new() { Name = "LibraryNotice", Margin = new Thickness(12, 0) };
    readonly Border pickBar;
    readonly TextBlock pickCount = new() { FontSize = 11, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox search;
    readonly ToggleButton selectToggle;
    readonly ContentControl body = new();
    readonly ToggleButton pedalTab, localTab;
    readonly Dictionary<int, bool> bankOpen = [];
    readonly SortedSet<int> selected = [];
    DateTime? lastRead;
    int? currentSlot;
    bool unsaved;
    Control? localView;

    internal LibraryPanel(ILibraryHost host)
    {
        this.host = host;
        Styles.Add(LibraryLook.CreateStyles());
        var top = new StackPanel { Margin = new Thickness(0, 10, 0, 6), Spacing = 6 };

        // .lib-h: "PRESETS" · Respaldo · collapse.
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(12, 0) };
        title.Children.Add(LibraryLook.Cap(MacText.T("PRESETS")));
        var backup = new Button { Name = "LibraryBackup", Content = LibraryLook.IconText(LibraryLook.History, MacText.T("Respaldo"), 5), Classes = { "lib-sm" } };
        backup.Flyout = new MenuFlyout { Items = { Item(MacText.T("Respaldar los 256 presets"), () => Fire(() => BackupAsync())), Item(MacText.T("Restaurar un respaldo…"), () => Fire(() => RestoreAsync())) } };
        Grid.SetColumn(backup, 1);
        title.Children.Add(backup);
        var collapse = new Button { Name = "LibraryCollapse", Content = LibraryLook.Icon(LibraryLook.Collapse), Classes = { "lib-ib" }, Margin = new Thickness(6, 0, 0, 0) };
        ToolTip.SetTip(collapse, MacText.T("Ocultar la biblioteca"));
        Avalonia.Automation.AutomationProperties.SetName(collapse, MacText.T("Ocultar la biblioteca"));
        collapse.Click += (_, _) => RequestCollapse();
        Grid.SetColumn(collapse, 2);
        title.Children.Add(collapse);
        top.Children.Add(title);

        // .src: segmented "En la GP-200 | En este Mac" with icons.
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        pedalTab = TabButton("SourcePedal", LibraryLook.Pedal, MacText.T("En la GP-200"), () => Show(pedal: true));
        localTab = TabButton("SourceMac", LibraryLook.Laptop, MacText.T("En este Mac"), () => Show(pedal: false));
        var localCell = new Border { BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1, 0, 0, 0), Child = localTab };
        Grid.SetColumn(localCell, 1);
        tabs.Children.Add(pedalTab);
        tabs.Children.Add(localCell);
        top.Children.Add(new Border { Margin = new Thickness(12, 0), BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = tabs });

        // .srcnote: last read and connection (pedal source only).
        top.Children.Add(notice);

        // .lib-tools: search + Seleccionar.
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0) };
        search = new TextBox { Name = "LibrarySearch", Watermark = MacText.T("Buscar preset o slot"), Classes = { "lib-search" } };
        Avalonia.Automation.AutomationProperties.SetName(search, MacText.T("Buscar preset o slot"));
        search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) SearchChangedNow(); };
        tools.Children.Add(search);
        selectToggle = new ToggleButton { Name = "LibrarySelect", Content = MacText.T("Seleccionar"), Classes = { "lib-sm" }, Height = 26, MinHeight = 26, Margin = new Thickness(6, 0, 0, 0) };
        selectToggle.IsCheckedChanged += (_, _) =>
        {
            if (selectToggle.IsChecked != true) selected.Clear();
            RebuildPedalRows();
        };
        Grid.SetColumn(selectToggle, 1);
        tools.Children.Add(selectToggle);
        top.Children.Add(tools);

        // .pickbar: what is selected and what can be done with it without writing to the pedal.
        var export = new Button { Content = MacText.T("Exportar .prst"), Classes = { "lib-sm" } };
        export.Click += (_, _) => Fire(async () => await ExportSelectedAsync());
        var pickRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        pickRow.Children.Add(pickCount);
        Grid.SetColumn(export, 1);
        pickRow.Children.Add(export);
        pickBar = new Border
        {
            Name = "LibraryPickBar", Margin = new Thickness(12, 0), Padding = new Thickness(8, 5, 8, 6), CornerRadius = new CornerRadius(7),
            BorderBrush = UiTheme.Text2, BorderThickness = new Thickness(1), Background = UiTheme.Surface3, Child = pickRow, IsVisible = false,
        };
        top.Children.Add(pickBar);

        DockPanel.SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(body);
        pedalList = new ScrollViewer { Content = pedalRows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Show(pedal: false);
    }

    /// <summary>The collapse button in the header ("«"): the window hides the library column.</summary>
    internal event Action? CollapseRequested;
    internal void RequestCollapse() => CollapseRequested?.Invoke();

    /// <summary>The search box text changed; the panel filters the pedal rows and the list on this Mac itself.</summary>
    internal event Action<string>? SearchChanged;

    /// <summary>The window's active preset when it came from the pedal: that row is highlighted.</summary>
    internal int? CurrentSlot
    {
        get => currentSlot;
        set { if (currentSlot == value) return; currentSlot = value; RebuildPedalRows(); }
    }

    /// <summary>The active preset has unsaved edits: the current row shows an amber dot.</summary>
    internal bool Unsaved
    {
        get => unsaved;
        set { if (unsaved == value) return; unsaved = value; RebuildPedalRows(); }
    }

    /// <summary>How rows of the list on this Mac are matched by the search box (default: the list's display text).</summary>
    internal Func<object, string>? LocalText { get; set; }

    internal List<PedalSlot> PedalSlots { get; } = [];
    internal bool PedalAvailable => host.Pedal is not null;

    /// <summary>The existing list of presets on this Mac (the window's library ListBox).</summary>
    internal void SetLocalView(Control view)
    {
        if (localView is ItemsControl old) old.ContainerPrepared -= LocalContainerPrepared;
        localView = view;
        if (view is ItemsControl items) items.ContainerPrepared += LocalContainerPrepared;
        if (localTab.IsChecked == true) body.Content = view;
        FilterLocal();
    }

    internal void ShowSource(bool pedal) => Show(pedal);

    void Show(bool pedal)
    {
        pedalTab.IsChecked = pedal;
        localTab.IsChecked = !pedal;
        notice.IsVisible = pedal;
        selectToggle.IsEnabled = pedal;
        if (!pedal)
        {
            selectToggle.IsChecked = false;
            body.Content = localView;
            return;
        }
        body.Content = pedalList;
        UpdateNotice();
        Fire(RefreshPedalAsync);
    }

    static ToggleButton TabButton(string name, string icon, string text, Action action)
    {
        var tab = new ToggleButton { Name = name, Content = LibraryLook.IconText(icon, text), Classes = { "lib-src" } };
        tab.Click += (_, _) => action();
        return tab;
    }

    sealed class Relay(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }

    /// <summary>Menu actions run in the background; any error is shown instead of being lost.</summary>
    void Fire(Func<Task> operation) => _ = Guarded(operation);

    async Task Guarded(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception error) when (error is not OutOfMemoryException) { host.Announce(MacText.T("No se pudo completar:") + $" {error.Message}"); }
    }

    static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    // ---------- notice, search and selection ----------

    void UpdateNotice()
    {
        bool online = host.Pedal is not null;
        string when = lastRead is not { } read ? MacText.T("nunca")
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
        FilterLocal();
        SearchChanged?.Invoke(search.Text ?? "");
    }

    string Query => (search.Text ?? "").Trim();

    bool Matches(PedalSlot slot)
    {
        string q = Query;
        return q.Length == 0 || slot.Position.Contains(q, StringComparison.OrdinalIgnoreCase) || (!slot.Empty && slot.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    string LocalLabel(object item)
    {
        if (LocalText is { } text) return text(item);
        if (localView is ItemsControl { DisplayMemberBinding: Avalonia.Data.Binding { Path: { Length: > 0 } path } }
            && item.GetType().GetProperty(path)?.GetValue(item) is { } value)
            return value.ToString() ?? "";
        return item.ToString() ?? "";
    }

    bool MatchesLocal(object? item) => Query.Length == 0 || item is null || LocalLabel(item).Contains(Query, StringComparison.OrdinalIgnoreCase);

    void LocalContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is ItemsControl items) e.Container.IsVisible = MatchesLocal(items.ItemFromContainer(e.Container));
    }

    void FilterLocal()
    {
        if (localView is not ItemsControl items) return;
        foreach (var container in items.GetRealizedContainers())
            container.IsVisible = MatchesLocal(items.ItemFromContainer(container));
    }

    bool Selecting => selectToggle.IsChecked == true;

    void UpdatePickBar()
    {
        pickBar.IsVisible = Selecting;
        pickCount.Text = $"{selected.Count} {MacText.T("seleccionados")}";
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

    bool IsOpen(int bank, int used) => Query.Length > 0 || (bankOpen.TryGetValue(bank, out var open) ? open : used > 0);

    bool rebuilding;

    void RebuildPedalRows()
    {
        UpdatePickBar();
        rebuilding = true;
        try { BuildRows(); }
        finally { rebuilding = false; }
    }

    void BuildRows()
    {
        pedalRows.Children.Clear();
        for (int bank = 0; bank * 4 < PedalSlots.Count; bank++)
        {
            var slots = PedalSlots.Skip(bank * 4).Take(4).ToList();
            var shown = slots.Where(Matches).ToList();
            if (Query.Length > 0 && shown.Count == 0) continue;
            int used = slots.Count(s => !s.Empty);
            bool open = IsOpen(bank, used);
            pedalRows.Children.Add(BankHeader(bank, used, open));
            if (open)
                foreach (var slot in shown) pedalRows.Children.Add(SlotRow(slot));
        }
    }

    Control BankHeader(int bank, int used, bool open)
    {
        // .bank: 24 px, margin-top 3, padding 0 6 0 5; .bk-t: chevron, "BANCO 01", " · 4 de 4" in normal case.
        var header = new Grid { Name = $"Bank{bank + 1:00}", ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 24, Margin = new Thickness(5, 3, 6, 0) };
        var chevron = LibraryLook.Icon(LibraryLook.Chevron, 10);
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

    static Button Kebab(string name, Func<MenuFlyout> menu)
    {
        var more = new Button { Content = "⋯", Classes = { "lib-kebab" }, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(more, name);
        // Built on demand: 256 rows with their menus built up front would slow every refresh.
        more.Click += (_, _) => menu().ShowAt(more);
        return more;
    }

    Control SlotRow(PedalSlot slot)
    {
        bool current = currentSlot == slot.Slot;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,30,*,Auto,Auto"), Tag = slot.Slot };
        if (Selecting)
        {
            var check = new CheckBox { IsChecked = selected.Contains(slot.Slot), Margin = new Thickness(9, 0, 0, 0), MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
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
            if (!slot.Empty) name.DoubleTapped += (_, e) => { e.Handled = true; BeginRename(slot.Slot); };
        }
        name.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(name, 2);
        grid.Children.Add(name);
        if (current && unsaved)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Fill = UiTheme.Accent, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(dot, MacText.T("Sin guardar"));
            Grid.SetColumn(dot, 3);
            grid.Children.Add(dot);
        }
        var more = Kebab($"{MacText.T("Acciones de")} {slot.Position}", () => SlotMenu(slot));
        Grid.SetColumn(more, 4);
        grid.Children.Add(more);

        var row = new Border { Name = $"Slot{slot.Slot}", Tag = slot.Slot, Height = 26, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(0, 0, 6, 0), Child = grid, Classes = { "lib-row" } };
        if (current) row.Classes.Add("cur");
        if (slot.Empty) row.Classes.Add("empty");
        if (Selecting && selected.Contains(slot.Slot)) row.Classes.Add("sel");
        row.ContextRequested += (_, e) => { e.Handled = true; SlotMenu(slot).ShowAt(row, showAtPointer: true); };
        // Drag a slot onto another to swap them (that is how presets are reordered on the pedal).
        DragDrop.SetAllowDrop(row, true);
        row.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText($"slot:{slot.Slot}"));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        };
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

    MenuFlyout BankMenu(int bank) => new()
    {
        Items =
        {
            Item(MacText.T("Copiar banco a…"), () => Fire(() => CopyBankAsync(bank / 4))),
            new MenuItem { Header = MacText.T("Mover banco a…"), IsEnabled = host.SupportsBankMove, Command = new Relay(() => Fire(() => MoveBankAsync(bank / 4))) },
        },
    };

    MenuFlyout SlotMenu(PedalSlot slot)
    {
        int bank = slot.Slot / 4 * 4;
        return new MenuFlyout
        {
            Items =
            {
                Item(MacText.T("Renombrar"), () => BeginRename(slot.Slot)),
                Item(MacText.T("Duplicar en…"), () => Fire(() => DuplicatePedalAsync(slot.Slot))),
                Item(MacText.T("Mover a…"), () => Fire(() => MovePedalAsync(slot.Slot))),
                Item(MacText.T("Intercambiar con…"), () => Fire(() => SwapWithAsync(slot.Slot))),
                Item(MacText.T("Exportar .prst"), () => Fire(() => ExportAsync(slot.Slot))),
                Item(MacText.T("Eliminar (vaciar slot)"), () => Fire(() => ClearPedalAsync(slot.Slot))),
                new Separator(),
                Item(MacText.T("Copiar banco a…"), () => Fire(() => CopyBankAsync(bank / 4))),
                new MenuItem { Header = MacText.T("Mover banco a…"), IsEnabled = host.SupportsBankMove, Command = new Relay(() => Fire(() => MoveBankAsync(bank / 4))) },
            },
        };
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

    string Backup(string what) => $"{what}\n\n" + MacText.T("Antes de escribir se guarda un respaldo automático en") + $" {host.AutomaticBackupFolder}. " + MacText.T("Para poder restaurar todo desde «Respaldo», usa antes «Respaldar los 256 presets».");
    string SlotName(int slot) => PedalSlots.FirstOrDefault(s => s.Slot == slot) is { Empty: false } s ? $"{s.Position} «{s.Name}»" : BankService.Position(slot);

    internal Task RefreshPedalSafeAsync() => Guarded(RefreshPedalAsync);

    internal async Task RefreshPedalAsync()
    {
        PedalSlots.Clear();
        if (host.Pedal is { } pedal)
        {
            PedalSlots.AddRange(await pedal.ReadAllAsync());
            lastRead = DateTime.Now;
        }
        UpdateNotice();
        RebuildPedalRows();
    }

    /// <summary>Runs one pedal write: refused while a live edit is sending, errors reported, the active preset reread afterwards.</summary>
    async Task Run(Func<IPedalBank, Task> write, string done)
    {
        if (RequirePedal() is not { } pedal) return;
        try
        {
            await write(pedal);
            host.Announce(done);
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
        await Run(p => p.RenameAsync(slot, name), $"{BankService.Position(slot)} → {name}");
    }

    internal async Task DuplicatePedalAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Duplicar en…")) is not int destination || Same(slot, destination)) return;
        if (!await host.Pedal!.IsEmptyAsync(destination) &&
            !await host.ConfirmAsync(Backup($"{MacText.T("Se reemplazará")} {SlotName(destination)} {MacText.T("con una copia de")} {SlotName(slot)}.")))
            return;
        await Run(p => p.CopyAsync(slot, destination, false), $"{SlotName(slot)} → {BankService.Position(destination)}");
    }

    internal async Task MovePedalAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Mover a…")) is not int destination || Same(slot, destination)) return;
        string replaces = await host.Pedal!.IsEmptyAsync(destination) ? "" : $" {MacText.T("Se reemplazará")} {SlotName(destination)}.";
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se moverá")} {SlotName(slot)} {MacText.T("a")} {BankService.Position(destination)} {MacText.T("y su posición quedará vacía.")}{replaces}"))) return;
        await Run(p => p.CopyAsync(slot, destination, true), $"{SlotName(slot)} → {BankService.Position(destination)}");
    }

    async Task SwapWithAsync(int slot)
    {
        if (RequirePedal() is null || await host.AskSlotAsync(MacText.T("Intercambiar con…")) is not int other) return;
        await SwapPedalAsync(slot, other);
    }

    internal async Task SwapPedalAsync(int first, int second)
    {
        if (RequirePedal() is null || Same(first, second)) return;
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se intercambiarán")} {SlotName(first)} {MacText.T("y")} {SlotName(second)}."))) return;
        await Run(p => p.SwapAsync(first, second), $"{BankService.Position(first)} ⇄ {BankService.Position(second)}");
    }

    internal async Task ClearPedalAsync(int slot)
    {
        if (RequirePedal() is null) return;
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se vaciará")} {SlotName(slot)}."))) return;
        await Run(p => p.ClearAsync(slot), $"{BankService.Position(slot)} " + MacText.T("vacío"));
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
        await Run(p => p.CopyBankAsync(source, destination, move), what);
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

    /// <summary>Reads all 256 presets into a new dated folder under <see cref="ILibraryHost.BackupRoot"/>.</summary>
    internal async Task<string?> BackupAsync()
    {
        if (RequirePedal() is not { } pedal) return null;
        string folder = Path.Combine(host.BackupRoot, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
        Directory.CreateDirectory(folder);
        for (int slot = 0; slot < 256; slot++)
            await File.WriteAllBytesAsync(Path.Combine(folder, $"{slot:000} {BankService.Position(slot)}.prst"), await pedal.ReadAsync(slot));
        host.Announce($"{MacText.T("Respaldo guardado en")} {folder}");
        return folder;
    }

    async Task RestoreAsync()
    {
        if (RequirePedal() is null) return;
        // Only dated folders written by BackupAsync with all 256 presets count as restorable.
        var folders = Directory.Exists(host.BackupRoot)
            ? Directory.GetDirectories(host.BackupRoot).Where(d => Regex.IsMatch(Path.GetFileName(d), @"^\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}$") && Directory.GetFiles(d, "*.prst").Length == 256).Order().ToList()
            : [];
        if (folders.Count == 0)
        {
            host.Announce(MacText.T("No hay respaldos completos para restaurar."));
            return;
        }
        string latest = folders[^1];
        if (!await host.ConfirmAsync(Backup($"{MacText.T("Se restaurarán los 256 presets del respaldo")} {Path.GetFileName(latest)}."))) return;
        var presets = Directory.GetFiles(latest, "*.prst").Order().Select(File.ReadAllBytes).ToList();
        await Run(p => p.ReplaceManyAsync(0, presets), $"{MacText.T("Restaurado")} {Path.GetFileName(latest)}");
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
        await Run(p => p.ReplaceManyAsync(first, presets), $"{presets.Count} → {BankService.Position(first)}");
    }
}
