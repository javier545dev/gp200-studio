using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>One of the 32 global NAM positions as read from the pedal (upstream <c>Mx42NamSlot</c>).</summary>
internal sealed record NamSlotInfo(int Index, string Name, uint Flags, bool Verified = true)
{
    internal bool CanLoad => Verified && Flags == 0;

    internal string Reason => !Verified ? MacText.T("estado no leído")
        : (Flags & 1) != 0 ? MacText.T("seleccionado en un preset")
        : (Flags & 2) != 0 ? MacText.T("todavía cargado")
        : (Flags & 4) != 0 ? MacText.T("GP-200 ocupada")
        : MacText.T("disponible");

    public override string ToString() => $"NAM {Index + 1:00} · {(Name.Length == 0 ? MacText.T("vacío") : Name)} · {Reason}";
}

/// <summary>What the NAM window needs from the app (and tests replace).</summary>
internal interface INamHost
{
    bool Connected { get; }
    /// <summary>True while the editor is sending or committing a live edit.</summary>
    bool LiveEditing { get; }
    /// <summary>The firmware answers the direct NAM32 USB loader.</summary>
    bool HasLoader { get; }
    /// <summary>The firmware has the boot-recovery guard that loading requires.</summary>
    bool HasRecovery { get; }
    /// <summary>Installed names known to the catalog ("NAM 01 · name").</summary>
    IReadOnlyList<string> StoredNames { get; }
    Task<IReadOnlyList<NamSlotInfo>> ReadSlotsAsync();
    /// <summary>Reads only the installed names (firmware without the loader).</summary>
    Task RefreshNamesAsync();
    /// <summary>Throws when the file is not a native A2 Lite model.</summary>
    void CheckModel(string path);
    /// <summary>Backs up the previous slot, uploads and verifies; returns the recovery folder.</summary>
    Task<string> UploadAsync(string path, int slot, string name, IProgress<string> progress);
    Task<string> RenameAsync(int slot, string name, IProgress<string> progress);
    /// <summary>Lets the editor show the new names after a write.</summary>
    Task AfterWriteAsync();
    Task<bool> ConfirmAsync(Window owner, string message);
    Task<string?> PickFileAsync(Window owner);
    /// <summary>The 32 slots already read in this connection and not written since, or null (then arriving reads the pedal).</summary>
    IReadOnlyList<NamSlotInfo>? RememberedSlots => null;
    /// <summary>A complete, verified read of the 32 slots: remembered for this connection.</summary>
    void SlotsRead(IReadOnlyList<NamSlotInfo> slots) { }
    /// <summary>A write (or a failed/partial read) makes what was remembered stale until the next read.</summary>
    void ForgetSlots() { }
}

/// <summary>
/// Loads or renames one of the 32 native A2 Lite NAM positions (port of Goaltoday's <c>Mx42NamWindow</c>). The device
/// work is upstream <c>Mx42NamService</c>: it keeps a recovery copy of the previous record and verifies byte for byte.
/// The 32 slots are a list like the IR bank and the SnapTone slots (studio-ir-snaptone-lists.md S5): the selected row is
/// the upload target, arriving reads them by itself (once per connection) and the header reload reads them again.
/// </summary>
internal sealed class NamWindow : AreaView
{
    internal override bool IsBusy => busy;

    readonly INamHost host;
    readonly TextBox file = new() { Name = "NamFile", IsReadOnly = true };
    readonly TextBox name = new() { Name = "NamName", MaxLength = 16 };
    readonly ListBox list = AreaKit.SlotList<NamSlotInfo>("NamSlots", SlotRow);
    readonly Border empty = new() { Name = "NamEmpty", Padding = new Thickness(16) };
    readonly TextBlock count = new() { Name = "NamCount", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock target = new() { Name = "NamTarget", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Button read = AreaKit.ReloadButton("NamRead"); // the header reload: icon only
    readonly Button emptyRead = AreaKit.Primary(AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer posiciones"), "NamReadEmpty"));
    readonly TextBlock status = AreaControls.Status("NamStatus");
    readonly Button browse = new() { Name = "NamBrowse" };
    readonly Button load = AreaKit.Primary(new Button { Name = "NamLoad" });
    readonly Button rename = new() { Name = "NamRename" };
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action (the arrival read included) has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal NamWindow(INamHost host)
        : base("NAM", MacText.T("32 posiciones de modelo en la pedalera"), 860, 500)
    {
        this.host = host;
        Title = MacText.T("Cargar NAM"); // window list name; the header shows the short title
        MinWidth = 760;
        MinHeight = 500;

        browse.Content = MacText.T("Examinar…");
        load.Content = MacText.T("Cargar");
        rename.Content = MacText.T("Renombrar NAM instalado");
        browse.Click += (_, _) => pending = RunBusy(BrowseAsync);
        load.Click += (_, _) => pending = RunBusy(LoadAsync);
        rename.Click += (_, _) => pending = RunBusy(RenameAsync);
        file.Watermark = MacText.T("Ningún archivo elegido. Pulsa Examinar… para elegir un .nam.");
        target.Text = MacText.T("Selecciona una posición de la lista.");
        // Fable N2: slots that were not read are never listed; until then the empty state says so.
        read.Click += (_, _) => pending = RunBusy(Reload);
        emptyRead.Click += (_, _) => pending = RunBusy(Reload);
        emptyRead.IsEnabled = host.Connected;
        AddHeaderAction(read);
        empty.Child = AreaKit.Empty(Icons.Nam, MacText.T("Posiciones no leídas"), MacText.T("Lee las 32 posiciones para ver los modelos NAM."), emptyRead);

        // What you choose: the model file.
        var fileRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(browse, 1);
        fileRow.Children.Add(file);
        fileRow.Children.Add(browse);
        var model = new StackPanel { Spacing = 10 };
        model.Children.Add(AreaKit.Field(MacText.T("Archivo"), fileRow));
        model.Children.Add(AreaKit.Hint(MacText.T("A2 Lite nativo · 48 kHz · sin conversión CLO.")));

        // Where it goes and under which name; the actions live in the footer.
        var where = new StackPanel { Spacing = 12 };
        where.Children.Add(AreaKit.Field(MacText.T("Posición"), target, MacText.T("Elige la posición en la lista de la izquierda.")));
        where.Children.Add(AreaKit.Field(MacText.T("Nombre"), name, MacText.T("1–16 caracteres: letras, números, espacios, _ o -")));
        where.Children.Add(AreaKit.Hint(MacText.T("Un bloque NAM por preset. No se puede reemplazar un modelo en uso.")));

        // Split like the IR and SnapTone areas: the slot list on the left, the loader (model, destination) scrolling on the right.
        var scroll = ScrollBody(AreaKit.Stack(AreaKit.Section(MacText.T("Modelo"), model), AreaKit.Section(MacText.T("Destino"), where)));
        Body = null;
        FullBleed();
        scroll.Margin = new Thickness(16, 16, 0, 16);
        var pane = AreaKit.SlotPane("NamSlotsPane", MacText.T("Posiciones NAM"), count, list, empty);
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("288,*") };
        split.Children.Add(pane);
        Grid.SetColumn(scroll, 1);
        split.Children.Add(scroll);
        Body = split;
        SetFooter(rename, load);
        UseStatus(status);

        list.SelectionChanged += (_, _) => { ShowTarget(); UpdateLoad(); ShowAvailability(); };
        file.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) UpdateLoad(); };
        name.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) UpdateLoad(); };

        ShowCount(0);
        UpdateLoad();
        if (!host.Connected) status.Text = MacText.T("Conecta la GP-200 para leer y cargar modelos NAM.");
        else if (host.HasLoader) ShowAvailability();
        else status.Text = MacText.T("Este firmware no tiene cargador NAM32 directo. Los nombres se leen del equipo. No se usa NH04; instala la ampliación de firmware correspondiente para cargar modelos.");
        // Arriving reads the slots by itself (S5); offline keeps the unread state and its note.
        Opened += (_, _) => { if (host.Connected) pending = RunBusy(Arrive); };
    }

    /// <summary>A slot row: its number in tx3, then the name, or italic tx3 "vacío" for an empty position.</summary>
    static Control SlotRow(NamSlotInfo slot) => AreaKit.SlotRow($"{slot.Index + 1:00}", slot.Name, slot.Name.Length == 0);

    NamSlotInfo[] Unread() =>
        [.. host.StoredNames.Take(32).Select((label, i) => new NamSlotInfo(i, label.Split('·', 2).Last().Trim(), 0, Verified: false))];

    NamSlotInfo? Selected => list.SelectedItem as NamSlotInfo;

    void ShowCount(int slots) => count.Text = string.Format(MacText.T("{0} de 32"), slots);

    void ShowTarget() => target.Text = list.SelectedItem is NamSlotInfo slot ? slot.ToString() : MacText.T("Selecciona una posición de la lista.");

    /// <summary>Shows the slots in the list, keeping the selected one (or the first).</summary>
    void Show(IReadOnlyList<NamSlotInfo> slots)
    {
        int selected = Selected?.Index ?? 0;
        list.ItemsSource = slots;
        empty.IsVisible = slots.Count == 0;
        ShowCount(slots.Count);
        list.SelectedItem = slots.FirstOrDefault(s => s.Index == selected);
        ShowTarget();
        UpdateLoad();
    }

    /// <summary>On arrival: the slots this connection already read and nobody wrote since, else a fresh read.</summary>
    async Task Arrive()
    {
        if (host.HasLoader && host.RememberedSlots is { } remembered)
        {
            Show(remembered);
            ShowAvailability();
        }
        else await ReadAsync();
    }

    /// <summary>The header and empty-state reload: needs the pedal.</summary>
    async Task Reload()
    {
        if (!host.Connected) { status.Text = MacText.T("Conecta la GP-200 para leer y cargar modelos NAM."); return; }
        await ReadAsync();
    }

    /// <summary>
    /// Reads the slots. Only a complete, verified read (32 slots, all verified) is remembered for this connection;
    /// a failed or partial one forgets what was remembered.
    /// </summary>
    async Task ReadAsync()
    {
        if (!host.HasLoader)
        {
            host.ForgetSlots();
            await host.RefreshNamesAsync();
            Show(Unread());
            status.Text = MacText.T("Nombres actualizados. La carga directa no está disponible en este firmware.");
            return;
        }
        IReadOnlyList<NamSlotInfo> slots;
        try { slots = await host.ReadSlotsAsync(); }
        catch { host.ForgetSlots(); throw; }
        Show(slots);
        if (slots.Count == 32 && slots.All(s => s.Verified)) host.SlotsRead(slots);
        else host.ForgetSlots();
        ShowAvailability();
    }

    async Task BrowseAsync()
    {
        if (await host.PickFileAsync(OwnerWindow) is not { } path) return;
        if (!string.Equals(Path.GetExtension(path), ".nam", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(MacText.T("Elige un archivo .nam."));
        file.Text = path;
        name.Text = new string(Path.GetFileNameWithoutExtension(path)
            .Select(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-' ? c : '_').Take(16).ToArray()).Trim();
    }

    /// <summary>Same rule as upstream <c>Mx42NamCodec.Name</c>, with a translated message.</summary>
    static void CheckName(string text)
    {
        if (text.Length is < 1 or > 16 || !text.Any(c => c != ' ') ||
            text.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (' ' or '_' or '-')))
            throw new InvalidOperationException(MacText.T("Nombre NAM: 1–16 letras o números ASCII, espacios, _ o -."));
    }

    /// <summary>Connection and live-edit guards every pedal write goes through first.</summary>
    void CheckCanWrite()
    {
        if (!host.Connected) throw new InvalidOperationException(MacText.T("Sin conexión con la GP-200: no se escribió nada."));
        if (host.LiveEditing) throw new InvalidOperationException(MacText.T("Espera a que termine la edición en vivo: no se escribió nada."));
    }

    /// <summary>
    /// The confirmation dialog can stay open a long time: everything that allowed the write (no live edit, loader with
    /// recovery guard, a destination nobody uses) is checked again right before writing, with a fresh slot read.
    /// </summary>
    async Task RecheckAsync(int index)
    {
        CheckCanWrite();
        if (!host.HasLoader || !host.HasRecovery)
            throw new InvalidOperationException(MacText.T("Este firmware no tiene el cargador NAM con protección de recuperación: no se escribió nada."));
        var fresh = (await host.ReadSlotsAsync()).FirstOrDefault(s => s.Index == index);
        if (fresh is not { CanLoad: true }) throw new InvalidOperationException(MacText.T("El destino está en uso u ocupado."));
    }

    async Task LoadAsync()
    {
        CheckCanWrite();
        if (Selected is not { } slot) throw new InvalidOperationException(MacText.T("Lee y elige un destino."));
        if (!slot.CanLoad) throw new InvalidOperationException(MacText.T("El destino está en uso u ocupado."));
        if (!File.Exists(file.Text)) throw new InvalidOperationException(MacText.T("Elige un archivo .nam."));
        try { host.CheckModel(file.Text!); }
        catch (Exception error) when (error is InvalidDataException or IOException or FormatException or System.Text.Json.JsonException)
        {
            throw new InvalidOperationException(MacText.T("El archivo no es un modelo NAM A2 Lite válido: ") + error.Message, error);
        }
        string newName = name.Text ?? "";
        CheckName(newName);
        string message = MacText.T("¿Sustituir") + $" NAM {slot.Index + 1:00} · {slot.Name}? " +
            MacText.T("Los presets que usen esta posición global usarán el nuevo modelo. Se conservará una copia de recuperación del registro anterior. No se seleccionará ni guardará ningún preset.");
        if (!await host.ConfirmAsync(OwnerWindow, message)) return;
        await RecheckAsync(slot.Index);
        host.ForgetSlots(); // the write changes the slots: what was remembered is stale until the next read
        await host.UploadAsync(file.Text!, slot.Index, newName, new Progress<string>(x => status.Text = x));
        await ReadAsync();
        await host.AfterWriteAsync();
        status.Text = MacText.T("NAM cargado y lectura física íntegra verificada. No se seleccionó ni guardó ningún preset.");
    }

    async Task RenameAsync()
    {
        CheckCanWrite();
        if (Selected is not { CanLoad: true } slot || slot.Name.Length == 0)
            throw new InvalidOperationException(MacText.T("Selecciona un NAM instalado que no esté en uso."));
        string newName = name.Text ?? "";
        CheckName(newName);
        if (slot.Name == newName) return;
        string message = MacText.T("¿Renombrar") + $" NAM {slot.Index + 1:00} " + MacText.T("de") + $" '{slot.Name}' " + MacText.T("a") + $" '{newName}'? " +
            MacText.T("El editor respaldará y reescribirá el modelo completo y después lo verificará byte a byte.");
        if (!await host.ConfirmAsync(OwnerWindow, message)) return;
        await RecheckAsync(slot.Index);
        host.ForgetSlots();
        await host.RenameAsync(slot.Index, newName, new Progress<string>(x => status.Text = x));
        await ReadAsync();
        await host.AfterWriteAsync();
        status.Text = MacText.T("NAM renombrado y lectura física íntegra verificada.");
    }

    void UpdateLoad()
    {
        var slot = Selected;
        bool available = !busy && host.HasLoader && host.HasRecovery && slot is { CanLoad: true } && (name.Text ?? "").Trim().Length > 0;
        load.IsEnabled = available && File.Exists(file.Text);
        rename.IsEnabled = available && slot!.Name.Length > 0 && slot.Name != name.Text;
    }

    void ShowAvailability()
    {
        if (!host.Connected) return;
        if (!host.HasLoader) status.Text = MacText.T("El firmware instalado no tiene cargador NAM USB nativo.");
        else if (!host.HasRecovery) status.Text = MacText.T("Instala el firmware R2 correspondiente con protección de recuperación al arrancar para habilitar Cargar. Puedes consultar el estado de las posiciones.");
        else if (Selected is { } slot) status.Text = slot.CanLoad
            ? MacText.T("Destino disponible. Elige archivo NAM y nombre para cargar.")
            : MacText.T("No se puede cargar este destino: ") + slot.Reason;
    }

    async Task RunBusy(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        browse.IsEnabled = load.IsEnabled = rename.IsEnabled = read.IsEnabled = emptyRead.IsEnabled = false;
        file.IsEnabled = name.IsEnabled = list.IsEnabled = false;
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
        finally
        {
            busy = false;
            browse.IsEnabled = read.IsEnabled = true;
            emptyRead.IsEnabled = host.Connected;
            file.IsEnabled = name.IsEnabled = list.IsEnabled = true;
            UpdateLoad();
        }
    }
}
