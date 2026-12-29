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
}

/// <summary>
/// Loads or renames one of the 32 native A2 Lite NAM positions (port of Goaltoday's <c>Mx42NamWindow</c>). The device
/// work is upstream <c>Mx42NamService</c>: it keeps a recovery copy of the previous record and verifies byte for byte.
/// </summary>
internal sealed class NamWindow : Window
{
    readonly INamHost host;
    readonly TextBox file = new() { Name = "NamFile", IsReadOnly = true };
    readonly TextBox name = new() { Name = "NamName", MaxLength = 16 };
    readonly ComboBox destination = new() { Name = "NamDestination", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock status = new() { Name = "NamStatus", TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2 };
    readonly Button browse = new() { Name = "NamBrowse" };
    readonly Button load = new() { Name = "NamLoad" };
    readonly Button rename = new() { Name = "NamRename" };
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the slots read on opening have arrived (tests await it).</summary>
    internal new Task Loaded { get; }
    internal Task Idle() => pending;

    internal NamWindow(INamHost host)
    {
        this.host = host;
        Title = MacText.T("Cargar NAM");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 690;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Surface1;
        Foreground = UiTheme.Text;

        browse.Content = MacText.T("Examinar…");
        load.Content = MacText.T("Cargar");
        rename.Content = MacText.T("Renombrar NAM instalado");
        load.Background = UiTheme.Accent;
        load.Foreground = UiTheme.AccentInk;
        browse.Click += (_, _) => pending = RunBusy(BrowseAsync);
        load.Click += (_, _) => pending = RunBusy(LoadAsync);
        rename.Click += (_, _) => pending = RunBusy(RenameAsync);

        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = MacText.T("Cargar NAM · 32 posiciones"), FontSize = 16, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(Muted(MacText.T("A2 Lite nativo · 48 kHz. Conserva Input/Output y el motor de audio original. Sin conversión CLO.")));

        var fileRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(6, 0, 0, 0);
        fileRow.Children.Add(browse);
        fileRow.Children.Add(file);

        var card = new StackPanel { Spacing = 6 };
        card.Children.Add(fileRow);
        card.Children.Add(Label(MacText.T("Posición NAM destino")));
        card.Children.Add(destination);
        card.Children.Add(Label(MacText.T("Nombre · 1–16 letras, números, espacios, _ o -")));
        card.Children.Add(name);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        load.Margin = rename.Margin = new Thickness(0, 0, 6, 4);
        actions.Children.Add(load);
        actions.Children.Add(rename);
        card.Children.Add(actions);
        panel.Children.Add(new Border
        {
            Child = card, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            CornerRadius = UiTheme.Radius, Padding = new Thickness(12),
        });
        panel.Children.Add(status);
        var limit = Muted(MacText.T("Máximo un bloque NAM seleccionado por preset, también apagado. Puedes elegir entre 32 modelos almacenados. No se puede reemplazar el modelo seleccionado."));
        limit.FontSize = 11;
        panel.Children.Add(limit);
        Content = new ScrollViewer { Content = panel };

        destination.ItemsSource = Unread();
        destination.SelectedIndex = 0;
        destination.SelectionChanged += (_, _) => { UpdateLoad(); ShowAvailability(); };
        file.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) UpdateLoad(); };
        name.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) UpdateLoad(); };
        Closing += (_, e) => { if (busy) e.Cancel = true; };

        UpdateLoad();
        if (!host.Connected)
        {
            status.Text = MacText.T("Conecta la GP-200 para leer y cargar modelos NAM.");
            Loaded = Task.CompletedTask;
        }
        else
        {
            if (host.HasLoader) ShowAvailability();
            else status.Text = MacText.T("Este firmware no tiene cargador NAM32 directo. Los nombres se leen del equipo. No se usa NH04; instala la ampliación de firmware correspondiente para cargar modelos.");
            Loaded = RunBusy(ReadAsync);
        }
        pending = Loaded;
    }

    static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2 };
    static TextBlock Label(string text) => new() { Text = text, Foreground = UiTheme.Text3, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };

    NamSlotInfo[] Unread() =>
        [.. host.StoredNames.Take(32).Select((label, i) => new NamSlotInfo(i, label.Split('·', 2).Last().Trim(), 0, Verified: false))];

    NamSlotInfo? Selected => destination.SelectedItem as NamSlotInfo;

    async Task ReadAsync()
    {
        int selected = Selected?.Index ?? 0;
        if (!host.HasLoader)
        {
            await host.RefreshNamesAsync();
            destination.ItemsSource = Unread();
            destination.SelectedIndex = selected;
            status.Text = MacText.T("Nombres actualizados. La carga directa no está disponible en este firmware.");
            return;
        }
        destination.ItemsSource = (await host.ReadSlotsAsync()).ToArray();
        destination.SelectedIndex = selected;
        UpdateLoad();
        ShowAvailability();
    }

    async Task BrowseAsync()
    {
        if (await host.PickFileAsync(this) is not { } path) return;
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
        if (!await host.ConfirmAsync(this, message)) return;
        await RecheckAsync(slot.Index);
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
        if (!await host.ConfirmAsync(this, message)) return;
        await RecheckAsync(slot.Index);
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
        browse.IsEnabled = load.IsEnabled = rename.IsEnabled = false;
        file.IsEnabled = name.IsEnabled = destination.IsEnabled = false;
        try { await action(); }
        catch (Exception error) { status.Text = error.Message; }
        finally
        {
            busy = false;
            browse.IsEnabled = true;
            file.IsEnabled = name.IsEnabled = destination.IsEnabled = true;
            UpdateLoad();
        }
    }
}
