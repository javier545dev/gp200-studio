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
internal sealed class IrAreaWindow : Window
{
    readonly IIrHost host;
    readonly ListBox list = new() { Name = "IrSlots", Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall };
    readonly TextBox name = new() { Name = "IrName", MaxLength = 16 };
    readonly TextBlock status = new() { Name = "IrStatus", TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2 };
    readonly StackPanel actions = new() { Spacing = 8 };
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal IrAreaWindow(IIrHost host)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Banco User IR");
        Width = 720;
        Height = 500;
        MinWidth = 620;
        MinHeight = 400;
        Background = UiTheme.Surface1;
        Foreground = UiTheme.Text;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        actions.Children.Add(new TextBlock { Text = MacText.T("20 slots User IR · 1024 muestras"), FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text });
        actions.Children.Add(Action("IrRead", MacText.T("Leer banco IR"), Refresh, write: false, primary: true));
        actions.Children.Add(new TextBlock { Text = MacText.T("Nombre (ASCII, máximo 16)"), FontSize = 12, Foreground = UiTheme.Text3, Margin = new Thickness(0, 8, 0, 0) });
        actions.Children.Add(name);
        actions.Children.Add(Action("IrRename", MacText.T("Renombrar slot"), Rename, write: true));
        actions.Children.Add(Action("IrImport", MacText.T("Importar WAV al slot…"), Import, write: true));
        actions.Children.Add(Action("IrDelete", MacText.T("Eliminar contenido del slot…"), Delete, write: true));
        actions.Children.Add(new TextBlock
        {
            Text = MacText.T("WAV mono o estéreo · PCM16/24/32 o float32. En estéreo se usa el canal izquierdo. Remuestreo a 44100 Hz y recorte a 1024 muestras. Las operaciones escriben el banco IR del equipo."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = UiTheme.Text3, Margin = new Thickness(0, 6, 0, 0),
        });
        actions.Children.Add(status);

        if (!host.Connected) status.Text = MacText.T("Conecta la GP-200 para usar el banco IR.");

        var grid = new Grid { Margin = new Thickness(18), ColumnDefinitions = new ColumnDefinitions("280,*") };
        grid.Children.Add(list);
        var side = new Border
        {
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), CornerRadius = UiTheme.Radius,
            Padding = new Thickness(14), Margin = new Thickness(14, 0, 0, 0), Child = new ScrollViewer { Content = actions },
        };
        Grid.SetColumn(side, 1);
        grid.Children.Add(side);
        Content = grid;

        list.SelectionChanged += (_, _) => { if (list.SelectedItem is IrSlot slot) name.Text = slot.Name; };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    Button Action(string id, string title, Func<Task> action, bool write, bool primary = false)
    {
        var button = new Button
        {
            Name = id, Content = title, Padding = new Thickness(12, 6), HorizontalAlignment = HorizontalAlignment.Left,
            Background = primary ? UiTheme.Accent : UiTheme.Surface3, Foreground = primary ? UiTheme.AccentInk : UiTheme.Text,
            BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall,
        };
        button.Click += (_, _) => { if (!busy) pending = RunAsync(action, write); };
        return button;
    }

    async Task RunAsync(Func<Task> action, bool write)
    {
        if (!host.Connected) { status.Text = MacText.T("Conecta la GP-200 para usar el banco IR."); return; }
        if (write && host.LiveEditRunning) { status.Text = MacText.T("Espera a que termine la edición en vivo antes de escribir en la pedalera."); return; }
        busy = true;
        actions.IsEnabled = list.IsEnabled = false;
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
        finally { busy = false; actions.IsEnabled = list.IsEnabled = true; }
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
