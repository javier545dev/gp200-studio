using Avalonia;
using Avalonia.Controls;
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
internal sealed class IrAreaWindow : AreaWindow
{
    readonly IIrHost host;
    readonly ListBox list = new() { Name = "IrSlots" };
    readonly TextBlock empty = new()
    {
        Name = "IrEmpty", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 12, Foreground = UiTheme.Text3,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18), IsHitTestVisible = false,
    };
    readonly TextBox name = new() { Name = "IrName", MaxLength = 16 };
    readonly TextBlock status = new() { Name = "IrStatus" };
    readonly StackPanel actions = new() { Spacing = 14 };
    readonly Button read;
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal IrAreaWindow(IIrHost host)
        : base(MacText.T("Banco User IR"), MacText.T("20 slots User IR · 1024 muestras"), 760, 540)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Banco User IR"); // window list name; the header shows the short title
        MinWidth = 640;
        MinHeight = 420;

        read = Action("IrRead", MacText.T("Leer banco IR"), Refresh, write: false);
        AddHeaderAction(read);
        SetChip(host.Connected ? MacText.T("Conectada") : MacText.T("Sin conexión"), host.Connected);
        var rename = Action("IrRename", MacText.T("Renombrar slot"), Rename, write: true);
        var import = AreaKit.Primary(Action("IrImport", MacText.T("Importar WAV al slot…"), Import, write: true));
        var delete = AreaKit.Danger(Action("IrDelete", MacText.T("Eliminar contenido del slot…"), Delete, write: true));

        // Left: the bank (what you choose). Right: the selected slot and the WAV import (what you do with it).
        empty.Text = MacText.T("Pulsa «Leer banco IR» para ver los 20 slots del equipo.");
        var bank = new Grid();
        bank.Children.Add(list);
        bank.Children.Add(empty);

        var slotCard = new StackPanel { Spacing = 12 };
        slotCard.Children.Add(AreaKit.Field(MacText.T("Nombre (ASCII, máximo 16)"), name));
        slotCard.Children.Add(AreaKit.Actions(right: true, delete, rename));
        var wav = new StackPanel { Spacing = 12 };
        wav.Children.Add(AreaKit.Hint(MacText.T("WAV mono o estéreo · PCM16/24/32 o float32. En estéreo se usa el canal izquierdo. Remuestreo a 44100 Hz y recorte a 1024 muestras. Las operaciones escriben el banco IR del equipo.")));
        wav.Children.Add(AreaKit.Actions(right: true, import));
        actions.Children.Add(AreaKit.Section(MacText.T("Slot seleccionado"), slotCard));
        actions.Children.Add(AreaKit.Section(MacText.T("Importar WAV"), wav));

        var bankSection = new DockPanel();
        var bankLabel = AreaKit.SectionLabel(MacText.T("Slots IR"));
        bankLabel.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(bankLabel, Dock.Top);
        bankSection.Children.Add(bankLabel);
        bankSection.Children.Add(bank);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("280,16,*") };
        grid.Children.Add(bankSection);
        var side = new ScrollViewer { Content = actions };
        Grid.SetColumn(side, 2);
        grid.Children.Add(side);
        Body = grid;
        UseStatus(status);
        SetStatusHint(MacText.T("Cada escritura se verifica leyendo el banco."));

        if (!host.Connected) status.Text = MacText.T("Conecta la GP-200 para usar el banco IR.");
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is IrSlot slot) name.Text = slot.Name; };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    Button Action(string id, string title, Func<Task> action, bool write)
    {
        var button = new Button { Name = id, Content = title };
        button.Click += (_, _) => { if (!busy) pending = RunAsync(action, write); };
        return button;
    }

    async Task RunAsync(Func<Task> action, bool write)
    {
        if (!host.Connected) { status.Text = MacText.T("Conecta la GP-200 para usar el banco IR."); return; }
        if (write && host.LiveEditRunning) { status.Text = MacText.T("Espera a que termine la edición en vivo antes de escribir en la pedalera."); return; }
        busy = true;
        actions.IsEnabled = list.IsEnabled = read.IsEnabled = false;
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
        finally { busy = false; actions.IsEnabled = list.IsEnabled = read.IsEnabled = true; }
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
        list.SelectedItem = slots.FirstOrDefault(s => s.Index == index);
        host.CatalogRead(slots);
        status.Text = string.Format(MacText.T("Recibidos {0}/20 slots. Estado leído del dispositivo."), slots.Count);
        if (slots.Count != 20) throw new InvalidDataException(MacText.T("Catálogo IR incompleto: no se habilita la selección de slots ausentes."));
    }

    async Task Rename()
    {
        var slot = Selected();
        string requested = RequestedName();
        if (!await host.ConfirmAsync(this, string.Format(MacText.T("¿Renombrar USER IR {0} a «{1}»?"), slot.Index + 1, requested))) return;
        await host.SendAsync(IrService.Rename(slot.Index, requested));
        await Refresh();
        if (list.SelectedItem is not IrSlot actual || IrService.CanonicalName(actual.Name) != requested)
            throw new IOException(MacText.T("El nombre leído no coincide; vuelve a consultar el banco IR."));
        status.Text = MacText.T("Nombre verificado mediante lectura del banco IR.");
    }

    async Task Delete()
    {
        var slot = Selected();
        if (!await host.ConfirmAsync(this, string.Format(MacText.T("Eliminar «{0}» de USER IR {1}?"), slot.Name, slot.Index + 1))) return;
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
        if (await host.PickWavAsync(this) is not { } path) return;
        // Same product policy as upstream: stereo PCM24 uses the left channel instead of the native interleaving.
        var import = IrService.ReadWav(path, slot.Index, requested, useLeftChannelForStereo24: true);
        string question = string.Format(MacText.T("Importar «{0}» en USER IR {1}?\nSe conservarán {2} muestras y se descartarán {3}.\n{4}Se sobrescribirá el contenido del slot."),
            requested, slot.Index + 1, import.RetainedFrames, import.DiscardedFrames, import.SourceChannels == 2 ? MacText.T("Se usará el canal izquierdo.\n") : "");
        if (!await host.ConfirmAsync(this, question)) return;
        await host.SendAsync(import.Record);
        _ = await host.ConfirmImportAsync(slot.Index, requested);
        await Refresh();
        status.Text = MacText.T("El catálogo refleja el IR importado. La comprobación de audio requiere escuchar el equipo; no se dispone de lectura de las muestras IR.");
    }
}
