using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>What the User IR bank window needs from the app (and tests replace).</summary>
internal interface IIrHost
{
    bool Connected { get; }
    /// <summary>True while a live preset edit is being sent; IR writes wait for it.</summary>
    bool LiveEditRunning { get; }
    /// <summary>Reads the 20 USER IR catalog records (type 0x1009).</summary>
    Task<IReadOnlyList<WireRecord>> ReadCatalogAsync();
    /// <summary>Sends one IR record (import, rename or delete) through the shared MIDI gate.</summary>
    Task SendAsync(WireRecord record);
    /// <summary>Re-reads the catalog until it shows <paramref name="name"/> in <paramref name="slot"/>; throws otherwise.</summary>
    Task<IrSlot> ConfirmImportAsync(int slot, string name);
    Task<bool> ConfirmAsync(Window owner, string message);
    Task<string?> PickWavAsync(Window owner);
    /// <summary>The freshly read catalog, so the editor shows the new USER IR names.</summary>
    void CatalogRead(IReadOnlyList<IrSlot> slots);
}

/// <summary>
/// Port of Goaltoday's <c>IrWindow</c>: read the 20-slot USER IR bank, rename a slot, import a WAV (resampled to
/// 44100 Hz and cut to 1024 samples by <see cref="IrService"/>) or clear a slot. Every write is confirmed and verified by
/// reading the catalog back.
/// </summary>
internal sealed class IrAreaWindow : AreaView
{
    internal override bool IsBusy => busy;

    readonly IIrHost host;
    readonly ListBox list = new()
    {
        Name = "IrSlots", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
        ItemTemplate = new FuncDataTemplate<IrSlot>((slot, _) => SlotRow(slot)),
    };
    readonly Border empty = new() { Name = "IrEmpty", Padding = new Thickness(16) };
    readonly TextBlock count = new() { Name = "IrCount", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock noSelection = new()
    {
        Name = "IrNoSelection", FontSize = 11.5, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
    };
    readonly StackPanel detail;
    readonly TextBlock slotLabel = AreaKit.SectionLabel("");
    readonly TextBox name = new() { Name = "IrName", MaxLength = 16 };
    readonly TextBlock status = new() { Name = "IrStatus" };
    readonly Button read, emptyRead, rename, import, delete;
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal IrAreaWindow(IIrHost host)
        : base("IR", MacText.T("20 slots de usuario · 1024 muestras"), 760, 540, Icons.Ir)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Banco User IR"); // window list name; the header shows the short title
        MinWidth = 640;
        MinHeight = 420;

        read = Action(AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer banco"), "IrRead"), Refresh, write: false);
        emptyRead = AreaKit.Primary(Action(AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer banco"), "IrReadEmpty"), Refresh, write: false));
        AddHeaderAction(read);
        SetConnection(host.Connected);
        rename = Action(new Button { Name = "IrRename", Content = MacText.T("Renombrar") }, Rename, write: true);
        import = AreaKit.Primary(Action(new Button { Name = "IrImport", Content = MacText.T("Importar WAV…") }, Import, write: true));
        delete = AreaKit.DangerText(Action(new Button { Name = "IrDelete", Content = MacText.T("Eliminar contenido del slot…") }, Delete, write: true));
        delete.HorizontalAlignment = HorizontalAlignment.Left;

        // Left pane (.lib): the bank. Cap and count on top, then the rows, or the empty state before reading.
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var bankLabel = AreaKit.SectionLabel(MacText.T("Slots IR"));
        bankLabel.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(bankLabel);
        Grid.SetColumn(count, 1);
        top.Children.Add(count);
        var topRow = new Border { Child = top, Height = 36, Padding = new Thickness(12, 0) };
        empty.Child = AreaKit.Empty(Icons.Ir, MacText.T("Banco no leído"), MacText.T("Lee el banco para ver los 20 slots."), emptyRead);
        var rows = new Grid();
        rows.Children.Add(list);
        rows.Children.Add(empty);
        var paneContent = new DockPanel();
        DockPanel.SetDock(topRow, Dock.Top);
        paneContent.Children.Add(topRow);
        paneContent.Children.Add(rows);
        var library = new Border
        {
            Name = "IrLibrary", Child = paneContent, Width = 288, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0),
        };

        // Right pane: the selected slot (name + Rename on one row), the WAV import, then Clear alone under the cards.
        var nameRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        nameRow.Children.Add(name);
        Grid.SetColumn(rename, 2);
        nameRow.Children.Add(rename);
        var slotSection = new StackPanel { Spacing = 6 };
        slotSection.Children.Add(slotLabel);
        slotSection.Children.Add(AreaKit.Panel(AreaKit.Field(MacText.T("Nombre"), nameRow, MacText.T("1–16 caracteres: letras, números, espacios, _ o -"))));
        var wav = new StackPanel { Spacing = 12 };
        wav.Children.Add(AreaKit.Hint(MacText.T("WAV mono o estéreo · PCM16/24/32 o float32. En estéreo se usa el canal izquierdo. Remuestreo a 44100 Hz y recorte a 1024 muestras. Las operaciones escriben el banco IR del equipo.")));
        wav.Children.Add(AreaKit.Actions(right: true, import));
        detail = AreaKit.Stack(slotSection, AreaKit.Section(MacText.T("Importar WAV"), wav), delete);
        detail.Name = "IrDetail";
        noSelection.Text = MacText.T("Selecciona un slot.");
        var side = new Grid();
        side.Children.Add(new ScrollViewer { Content = detail, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        side.Children.Add(noSelection);
        var sidePane = new Border { Child = side, Padding = new Thickness(16) };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("288,*") };
        grid.Children.Add(library);
        Grid.SetColumn(sidePane, 1);
        grid.Children.Add(sidePane);
        FullBleed();
        Body = grid;
        UseStatus(status);
        SetStatusHint(MacText.T("Cada escritura se verifica leyendo el banco."));

        if (!host.Connected) status.Text = MacText.T("Conecta la GP-200 para usar el banco IR.");
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is IrSlot slot) name.Text = slot.Name; Enable(); };
        ShowCount(0);
        Enable();
    }

    /// <summary>A bank row: slot number in tx3 (26 wide), then the name, or italic tx3 "vacío" for an empty slot.</summary>
    static Control SlotRow(IrSlot slot)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
        row.Children.Add(new TextBlock { Text = $"{slot.Index + 1:00}", Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        var label = slot.State == 1 || slot.Name.Length == 0
            ? AreaKit.EmptyCell()
            : new TextBlock { Text = slot.Name, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    void ShowCount(int slots) => count.Text = string.Format(MacText.T("{0} de 20"), slots);

    /// <summary>Write buttons need a selected slot and the pedal; the cards show only for a selected slot.</summary>
    void Enable()
    {
        bool selected = list.SelectedItem is IrSlot;
        rename.IsEnabled = import.IsEnabled = delete.IsEnabled = !busy && host.Connected && selected;
        read.IsEnabled = list.IsEnabled = !busy;
        emptyRead.IsEnabled = !busy && host.Connected;
        detail.IsVisible = selected;
        noSelection.IsVisible = !selected;
        // The cap names the slot it edits: same word in both languages, like the pedal's own "SLOT" label.
        if (list.SelectedItem is IrSlot slot) slotLabel.Text = $"SLOT {slot.Index + 1:00}";
    }

    Button Action(Button button, Func<Task> action, bool write)
    {
        button.Click += (_, _) => { if (!busy) pending = RunAsync(action, write); };
        return button;
    }

    async Task RunAsync(Func<Task> action, bool write)
    {
        if (!host.Connected) { status.Text = MacText.T("Conecta la GP-200 para usar el banco IR."); return; }
        if (write && host.LiveEditRunning) { status.Text = MacText.T("Espera a que termine la edición en vivo antes de escribir en la pedalera."); return; }
        busy = true;
        Enable();
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
        finally { busy = false; Enable(); }
    }

    IrSlot Selected() => list.SelectedItem as IrSlot ?? throw new InvalidOperationException(MacText.T("Lee el banco y selecciona un slot IR."));

    /// <summary>The name as the device stores it; same rule as <see cref="IrService"/> (1-16 printable ASCII).</summary>
    string RequestedName()
    {
        string requested = IrService.CanonicalName(name.Text ?? "");
        if (requested.Length is < 1 or > 16 || requested.Any(c => c < 32 || c > 126))
            throw new ArgumentException(MacText.T("Nombre de 1 a 16 caracteres ASCII imprimibles."));
        name.Text = requested;
        return requested;
    }

    async Task Refresh()
    {
        int index = (list.SelectedItem as IrSlot)?.Index ?? 0;
        var slots = IrService.Catalog(await host.ReadCatalogAsync());
        list.ItemsSource = slots;
        empty.IsVisible = slots.Count == 0;
        ShowCount(slots.Count);
        list.SelectedItem = slots.FirstOrDefault(s => s.Index == index);
        host.CatalogRead(slots);
        status.Text = string.Format(MacText.T("Recibidos {0}/20 slots. Estado leído del dispositivo."), slots.Count);
        if (slots.Count != 20) throw new InvalidDataException(MacText.T("Catálogo IR incompleto: no se habilita la selección de slots ausentes."));
    }

    async Task Rename()
    {
        var slot = Selected();
        string requested = RequestedName();
        if (!await host.ConfirmAsync(OwnerWindow, string.Format(MacText.T("¿Renombrar USER IR {0} a «{1}»?"), slot.Index + 1, requested))) return;
        await host.SendAsync(IrService.Rename(slot.Index, requested));
        await Refresh();
        if (list.SelectedItem is not IrSlot actual || IrService.CanonicalName(actual.Name) != requested)
            throw new IOException(MacText.T("El nombre leído no coincide; vuelve a consultar el banco IR."));
        status.Text = MacText.T("Nombre verificado mediante lectura del banco IR.");
    }

    async Task Delete()
    {
        var slot = Selected();
        if (!await host.ConfirmAsync(OwnerWindow, string.Format(MacText.T("Eliminar «{0}» de USER IR {1}?"), slot.Name, slot.Index + 1))) return;
        await host.SendAsync(IrService.Delete(slot.Index));
        await Refresh();
        if (list.SelectedItem is not IrSlot actual || actual.State != 1)
            throw new IOException(MacText.T("El catálogo no confirma que el slot IR esté vacío."));
        status.Text = MacText.T("Slot IR vacío confirmado mediante lectura del catálogo.");
    }

    async Task Import()
    {
        var slot = Selected();
        string requested = RequestedName();
        if (await host.PickWavAsync(OwnerWindow) is not { } path) return;
        // Same product policy as upstream: stereo PCM24 uses the left channel instead of the native interleaving.
        var import = IrService.ReadWav(path, slot.Index, requested, useLeftChannelForStereo24: true);
        string question = string.Format(MacText.T("Importar «{0}» en USER IR {1}?\nSe conservarán {2} muestras y se descartarán {3}.\n{4}Se sobrescribirá el contenido del slot."),
            requested, slot.Index + 1, import.RetainedFrames, import.DiscardedFrames, import.SourceChannels == 2 ? MacText.T("Se usará el canal izquierdo.\n") : "");
        if (!await host.ConfirmAsync(OwnerWindow, question)) return;
        await host.SendAsync(import.Record);
        _ = await host.ConfirmImportAsync(slot.Index, requested);
        await Refresh();
        status.Text = MacText.T("El catálogo refleja el IR importado. La comprobación de audio requiere escuchar el equipo; no se dispone de lectura de las muestras IR.");
    }
}
