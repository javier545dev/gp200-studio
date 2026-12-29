// Our own (redesign T6, design/editor-signal-flow/04-signal-flow-pro.html): preset management on the pedal and on this Mac.
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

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
    readonly ListBox pedalList = new() { Background = Brushes.Transparent };
    readonly TextBlock pedalNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = UiTheme.Text3, Margin = new Thickness(10, 6) };
    readonly ContentControl body = new();
    readonly ToggleButton pedalTab, localTab;
    Control? localView;

    internal LibraryPanel(ILibraryHost host)
    {
        this.host = host;
        var top = new StackPanel { Margin = new Thickness(12, 12, 12, 6), Spacing = 8 };
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        title.Children.Add(new TextBlock { Text = MacText.T("PRESETS"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        var backup = new Button { Content = MacText.T("Respaldo"), Padding = new Thickness(8, 3), FontSize = 12, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1) };
        backup.Flyout = new MenuFlyout { Items = { Item(MacText.T("Respaldar los 256 presets"), () => Fire(() => BackupAsync())), Item(MacText.T("Restaurar un respaldo…"), () => Fire(() => RestoreAsync())) } };
        Grid.SetColumn(backup, 1);
        title.Children.Add(backup);
        top.Children.Add(title);
        var tabs = new UniformGrid { Columns = 2 };
        pedalTab = TabButton(MacText.T("En la GP-200"), () => Show(pedal: true));
        localTab = TabButton(MacText.T("En este Mac"), () => Show(pedal: false));
        tabs.Children.Add(pedalTab);
        tabs.Children.Add(localTab);
        top.Children.Add(tabs);
        DockPanel.SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(body);
        pedalList.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PedalSlot>((slot, _) => slot is null ? new TextBlock() : SlotRow(slot));
        Show(pedal: false);
    }

    internal List<PedalSlot> PedalSlots { get; } = [];
    internal bool PedalAvailable => host.Pedal is not null;

    /// <summary>The existing list of presets on this Mac (the window's library ListBox).</summary>
    internal void SetLocalView(Control view)
    {
        localView = view;
        if (localTab.IsChecked == true) body.Content = view;
    }

    void Show(bool pedal)
    {
        pedalTab.IsChecked = pedal;
        localTab.IsChecked = !pedal;
        if (!pedal)
        {
            body.Content = localView;
            return;
        }
        var stack = new DockPanel();
        DockPanel.SetDock(pedalNote, Dock.Top);
        stack.Children.Add(pedalNote);
        stack.Children.Add(pedalList);
        body.Content = stack;
        Fire(RefreshPedalAsync);
    }

    static ToggleButton TabButton(string text, Action action)
    {
        var tab = new ToggleButton { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, FontSize = 12, Padding = new Thickness(6, 5) };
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

    Control SlotRow(PedalSlot slot)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,Auto"), Background = Brushes.Transparent, Tag = slot.Slot };
        row.Children.Add(new TextBlock { Text = slot.Position, FontSize = 12, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        Control name = renaming == slot.Slot ? RenameBox(slot) : new TextBlock { Text = slot.Empty ? MacText.T("vacío") : slot.Name, FontStyle = slot.Empty ? FontStyle.Italic : FontStyle.Normal, Foreground = slot.Empty ? UiTheme.Text3 : UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (name is TextBlock && !slot.Empty) name.DoubleTapped += (_, e) => { e.Handled = true; BeginRename(slot.Slot); };
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        var more = new Button { Content = "⋯", Padding = new Thickness(6, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        Avalonia.Automation.AutomationProperties.SetName(more, $"{MacText.T("Acciones de")} {slot.Position}");
        more.Flyout = SlotMenu(slot);
        Grid.SetColumn(more, 2);
        row.Children.Add(more);
        row.ContextMenu = new ContextMenu { ItemsSource = SlotMenu(slot).Items.Cast<object>().ToList() };
        // Drag a slot onto another to swap them (that is how presets are reordered on the pedal).
        DragDrop.SetAllowDrop(row, true);
        row.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText($"slot:{slot.Slot}"));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        };
        row.AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = DragDropEffects.Move; e.Handled = true; });
        row.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var text = e.DataTransfer.TryGetText();
            if (text?.StartsWith("slot:", StringComparison.Ordinal) == true && int.TryParse(text[5..], out var source) && source != slot.Slot)
            {
                e.Handled = true;
                await Guarded(() => SwapPedalAsync(source, slot.Slot));
            }
        });
        return row;
    }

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
        if (host.Pedal is not { } pedal)
        {
            pedalNote.Text = MacText.T("Sin conexión: conecta la GP-200 para ver sus 256 presets.");
            PedalSlots.Clear();
            pedalList.ItemsSource = null;
            return;
        }
        PedalSlots.Clear();
        PedalSlots.AddRange(await pedal.ReadAllAsync());
        pedalNote.Text = $"{MacText.T("Leídos")} {PedalSlots.Count} · {MacText.T("arrastra uno sobre otro para intercambiarlos")}";
        pedalList.ItemsSource = PedalSlots.ToList();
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
        if (pedalTab.IsChecked != true) Show(true);
        RebuildPedalRows();
    }

    void EndRename()
    {
        renaming = null;
        RebuildPedalRows();
    }

    void RebuildPedalRows()
    {
        var items = pedalList.ItemsSource;
        pedalList.ItemsSource = null;
        pedalList.ItemsSource = items;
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
        box.LostFocus += (_, _) => { if (!done && renaming == slot.Slot) { done = true; EndRename(); } };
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

    async Task ExportAsync(int slot)
    {
        if (RequirePedal() is not { } pedal) return;
        var folder = Path.Combine(Path.GetDirectoryName(host.BackupRoot.TrimEnd(Path.DirectorySeparatorChar)) ?? host.BackupRoot, "GP200 Exportados");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"{BankService.Position(slot)} {Safe(PedalSlots.FirstOrDefault(s => s.Slot == slot)?.Name)}.prst");
        await File.WriteAllBytesAsync(file, await pedal.ReadAsync(slot));
        host.Announce($"{MacText.T("Exportado en")} {file}");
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
