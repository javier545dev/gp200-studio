using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

public sealed class NamAreaTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-nam-").FullName;
    readonly string original = UiText.Language;

    public void Dispose()
    {
        MacText.SetLanguage(original, persist: false);
        Directory.Delete(folder, recursive: true);
    }

    sealed class Host : INamHost
    {
        public bool Connected { get; set; } = true;
        public bool LiveEditing { get; set; }
        public bool HasLoader { get; set; } = true;
        public bool HasRecovery { get; set; } = true;
        public bool ConfirmAnswer { get; set; } = true;
        public string? PickResult { get; set; }
        public Exception? Failure { get; set; }
        public Exception? ModelError { get; set; }
        public int Reads { get; private set; }
        public int NameRefreshes { get; private set; }
        public int AfterWrites { get; private set; }
        public List<string> Calls { get; } = [];
        public List<string> Confirms { get; } = [];
        public List<NamSlotInfo> Slots { get; } = [.. Enumerable.Range(0, 32).Select(i => i switch
        {
            0 => new NamSlotInfo(0, "Clean", 0),
            2 => new NamSlotInfo(2, "Lead", 1),
            _ => new NamSlotInfo(i, "", 0),
        })];

        public IReadOnlyList<string> StoredNames => [.. Enumerable.Range(1, 32).Select(i => $"NAM {i:00} · stored {i}")];
        public Task<IReadOnlyList<NamSlotInfo>> ReadSlotsAsync() { Reads++; return Task.FromResult<IReadOnlyList<NamSlotInfo>>(Slots); }
        public Task RefreshNamesAsync() { NameRefreshes++; return Task.CompletedTask; }
        public void CheckModel(string path) { if (ModelError is not null) throw ModelError; }

        public Task<string> UploadAsync(string path, int slot, string name, IProgress<string> progress)
        {
            if (Failure is not null) throw Failure;
            Calls.Add($"upload {path} {slot} {name}");
            return Task.FromResult("/tmp/nam-backup");
        }

        public Task<string> RenameAsync(int slot, string name, IProgress<string> progress)
        {
            if (Failure is not null) throw Failure;
            Calls.Add($"rename {slot} {name}");
            return Task.FromResult("/tmp/nam-backup");
        }

        public Task AfterWriteAsync() { AfterWrites++; return Task.CompletedTask; }
        public Action? DuringConfirm { get; set; }
        public Task<bool> ConfirmAsync(Window owner, string message) { Confirms.Add(message); DuringConfirm?.Invoke(); return Task.FromResult(ConfirmAnswer); }
        public Task<string?> PickFileAsync(Window owner) => Task.FromResult(PickResult);
    }

    static T Named<T>(Control window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task Click(NamWindow window, string button)
    {
        Named<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
    }

    static string Status(Control window) => Named<TextBlock>(window, "NamStatus").Text ?? "";

    async Task<(NamWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new NamWindow(host);
        window.Show();
        await window.Loaded;
        return (window, host);
    }

    string NamFile(string name = "Clean Amp.nam")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "{}");
        return path;
    }

    async Task Choose(NamWindow window, Host host, string path, int slot)
    {
        host.PickResult = path;
        await Click(window, "NamBrowse");
        Named<ComboBox>(window, "NamDestination").SelectedIndex = slot;
    }

    [AvaloniaFact]
    public async Task Opens_with_the_upstream_controls_and_reads_the_32_slots()
    {
        var (window, host) = await Open();
        Assert.Equal("Cargar NAM", window.Title);
        Assert.Equal(1, host.Reads);
        var destination = Named<ComboBox>(window, "NamDestination");
        Assert.Equal(32, destination.ItemCount);
        Assert.Equal(0, destination.SelectedIndex);
        Assert.Equal("Cargar", Named<Button>(window, "NamLoad").Content);
        Assert.Equal("Renombrar NAM instalado", Named<Button>(window, "NamRename").Content);
        Assert.Equal("Examinar…", Named<Button>(window, "NamBrowse").Content);
        Assert.Equal(16, Named<TextBox>(window, "NamName").MaxLength);
        Assert.Equal("Destino disponible. Elige archivo NAM y nombre para cargar.", Status(window));
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled); // no file yet
    }

    [AvaloniaFact]
    public async Task Without_a_connection_it_reads_nothing_and_writes_nothing()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para leer y cargar modelos NAM.", Status(window));
        // Fable N2: slots that were not read are never listed; the select is disabled and says why.
        var destination = Named<ComboBox>(window, "NamDestination");
        Assert.Equal(0, destination.ItemCount);
        Assert.False(destination.IsEnabled);
        Assert.Equal("Conecta la GP-200 para leer las 32 posiciones", destination.PlaceholderText);
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled);
    }

    [AvaloniaFact]
    public async Task A_write_after_the_cable_is_pulled_is_refused_and_the_fake_stays_untouched()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        host.Connected = false;
        await Click(window, "NamLoad");
        Assert.Equal("Sin conexión con la GP-200: no se escribió nada.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Calls);
        Assert.Equal(1, host.Reads);
    }

    [AvaloniaFact]
    public async Task A_write_during_a_live_edit_is_refused()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        host.LiveEditing = true;
        await Click(window, "NamLoad");
        Assert.Equal("Espera a que termine la edición en vivo: no se escribió nada.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Calls);
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { ConfirmAnswer = false });
        await Choose(window, host, NamFile(), 1);
        await Click(window, "NamLoad");
        Assert.Single(host.Confirms);
        Assert.Empty(host.Calls);
        Assert.Equal(0, host.AfterWrites);
    }

    [AvaloniaFact]
    public async Task Confirmed_load_uploads_the_file_to_the_slot_with_the_name_and_refreshes()
    {
        var (window, host) = await Open();
        string path = NamFile("Clean Amp!.nam");
        await Choose(window, host, path, 1);
        Assert.Equal("Clean Amp_", Named<TextBox>(window, "NamName").Text);
        Assert.Equal(path, Named<TextBox>(window, "NamFile").Text);
        Assert.True(Named<Button>(window, "NamLoad").IsEnabled);

        await Click(window, "NamLoad");
        Assert.Equal(
            "¿Sustituir NAM 02 · ? Los presets que usen esta posición global usarán el nuevo modelo. Se conservará una copia de recuperación del registro anterior. No se seleccionará ni guardará ningún preset.",
            Assert.Single(host.Confirms));
        Assert.Equal([$"upload {path} 1 Clean Amp_"], host.Calls);
        Assert.Equal(3, host.Reads); // open, recheck before writing, reread after
        Assert.Equal(1, host.AfterWrites);
        Assert.Equal(1, Named<ComboBox>(window, "NamDestination").SelectedIndex);
        Assert.Equal("NAM cargado y lectura física íntegra verificada. No se seleccionó ni guardó ningún preset.", Status(window));
    }

    [AvaloniaFact]
    public async Task Confirmed_rename_rewrites_the_selected_slot_with_the_new_name()
    {
        var (window, host) = await Open();
        Named<TextBox>(window, "NamName").Text = "Crunch";
        Assert.True(Named<Button>(window, "NamRename").IsEnabled);
        await Click(window, "NamRename");
        Assert.Equal(
            "¿Renombrar NAM 01 de 'Clean' a 'Crunch'? El editor respaldará y reescribirá el modelo completo y después lo verificará byte a byte.",
            Assert.Single(host.Confirms));
        Assert.Equal(["rename 0 Crunch"], host.Calls);
        Assert.Equal(3, host.Reads); // open, recheck before writing, reread after
        Assert.Equal(1, host.AfterWrites);
        Assert.Equal("NAM renombrado y lectura física íntegra verificada.", Status(window));
    }

    [AvaloniaFact]
    public async Task A_failed_write_is_shown_and_the_window_unlocks()
    {
        var (window, host) = await Open(new Host { Failure = new IOException("NAM USB rejected request: invalid request (2). No automatic retry.") });
        await Choose(window, host, NamFile(), 1);
        await Click(window, "NamLoad");
        Assert.Equal("NAM USB rejected request: invalid request (2). No automatic retry.", Status(window));
        Assert.Equal(0, host.AfterWrites);
        Assert.True(Named<Button>(window, "NamLoad").IsEnabled);
        Assert.True(Named<ComboBox>(window, "NamDestination").IsEnabled);
    }

    [AvaloniaFact]
    public async Task An_invalid_name_is_rejected_before_asking()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        Named<TextBox>(window, "NamName").Text = "Bad/Name";
        await Click(window, "NamLoad");
        Assert.Equal("Nombre NAM: 1–16 letras o números ASCII, espacios, _ o -.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Calls);
    }

    [AvaloniaFact]
    public async Task A_file_that_is_not_nam_is_rejected()
    {
        var (window, host) = await Open();
        host.PickResult = Path.Combine(folder, "model.txt");
        await Click(window, "NamBrowse");
        Assert.Equal("Elige un archivo .nam.", Status(window));
        Assert.Equal("", Named<TextBox>(window, "NamFile").Text ?? "");
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled);
    }

    [AvaloniaFact]
    public async Task A_model_that_is_not_a2_lite_is_rejected_with_the_reason()
    {
        var (window, host) = await Open(new Host { ModelError = new InvalidDataException("NAM layout mismatch.") });
        await Choose(window, host, NamFile(), 1);
        await Click(window, "NamLoad");
        Assert.Equal("El archivo no es un modelo NAM A2 Lite válido: NAM layout mismatch.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Calls);
    }

    [AvaloniaFact]
    public async Task A_slot_in_use_cannot_be_loaded()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 2);
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled);
        Assert.Equal("No se puede cargar este destino: seleccionado en un preset", Status(window));
    }

    [AvaloniaFact]
    public async Task Firmware_without_the_loader_only_refreshes_the_names()
    {
        var (window, host) = await Open(new Host { HasLoader = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal(1, host.NameRefreshes);
        Assert.Equal("Nombres actualizados. La carga directa no está disponible en este firmware.", Status(window));
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled);
        Assert.False(Named<Button>(window, "NamRename").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Text_follows_the_language()
    {
        var (window, _) = await Open(language: "en");
        Assert.Equal("Load NAM", window.Title);
        Assert.Equal("Load", Named<Button>(window, "NamLoad").Content);
        Assert.Equal("Rename installed NAM", Named<Button>(window, "NamRename").Content);
        Assert.Equal("Destination available. Choose a NAM file and name to load.", Status(window));
    }

    [AvaloniaFact]
    public async Task What_changes_while_the_confirmation_is_open_is_checked_again_before_writing()
    {
        // A live edit starts while the dialog is open.
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        host.DuringConfirm = () => host.LiveEditing = true;
        await Click(window, "NamLoad");
        Assert.Equal("Espera a que termine la edición en vivo: no se escribió nada.", Status(window));
        Assert.Empty(host.Calls);

        // The pedal reconnects with a firmware without the recovery guard.
        (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        host.DuringConfirm = () => host.HasRecovery = false;
        await Click(window, "NamLoad");
        Assert.Equal("Este firmware no tiene el cargador NAM con protección de recuperación: no se escribió nada.", Status(window));
        Assert.Empty(host.Calls);

        // A preset starts using the destination meanwhile.
        (window, host) = await Open();
        await Choose(window, host, NamFile(), 1);
        host.DuringConfirm = () => host.Slots[1] = new NamSlotInfo(1, "", 1);
        await Click(window, "NamLoad");
        Assert.Equal("El destino está en uso u ocupado.", Status(window));
        Assert.Empty(host.Calls);
    }

    [AvaloniaFact]
    public async Task Uses_the_area_window_look_with_the_status_in_the_status_bar()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Equal("Cargar NAM", window.Title);
        var bar = Named<Grid>(window, "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "NamStatus");
        Assert.Contains("primary", Named<Button>(window, "NamLoad").Classes);
        Assert.DoesNotContain("primary", Named<Button>(window, "NamRename").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        // No destructive action in this window: loading is the main action, guarded by its own confirmation.
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
    }

    // Fable 2.1 N1, N3-N7: short title and subtitle, NAM icon, no header button, scroll body, captions with the rule
    // as a note, one-line hints, Rename and Load in the footer (amber last), 580×500, tx2 status.
    [AvaloniaFact]
    public async Task Follows_the_review_composition_with_the_actions_in_the_footer()
    {
        var (window, _) = await Open(new Host { Connected = false });
        Assert.Equal("NAM", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("32 posiciones de modelo en la pedalera", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Empty(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>());
        Assert.Equal(580, window.DesignWidth);
        Assert.Equal(500, window.DesignHeight);
        Assert.Equal(500, window.MinHeight);

        var footer = Named<Border>(window, "AreaFooter");
        Assert.True(footer.IsVisible);
        var buttons = footer.GetLogicalDescendants().OfType<Button>().ToList();
        Assert.Equal(["NamRename", "NamLoad"], buttons.Select(b => b.Name));
        Assert.Contains("primary", buttons[1].Classes);
        Assert.DoesNotContain("primary", buttons[0].Classes);
        var scroll = Named<ScrollViewer>(window, "AreaScroll");
        Assert.DoesNotContain(scroll.GetLogicalDescendants().OfType<Button>(), b => b.Name is "NamRename" or "NamLoad");

        var texts = scroll.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Posición", texts);
        Assert.Contains("Nombre", texts);
        Assert.Contains("1–16 caracteres: letras, números, espacios, _ o -", texts);
        Assert.Contains("A2 Lite nativo · 48 kHz · sin conversión CLO.", texts);
        Assert.Contains("Un bloque NAM por preset. No se puede reemplazar un modelo en uso.", texts);
        Assert.DoesNotContain(texts, t => t?.StartsWith("Nombre ·", StringComparison.Ordinal) == true);
        Assert.Same(UiTheme.Text2, Named<TextBlock>(window, "NamStatus").Foreground);
    }

    [AvaloniaFact]
    public async Task The_new_texts_follow_the_english_language()
    {
        var (window, _) = await Open(new Host { Connected = false }, "en");
        Assert.Equal("32 model slots on the pedal", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.Equal("Connect the GP-200 to read the 32 slots", Named<ComboBox>(window, "NamDestination").PlaceholderText);
        var texts = Named<ScrollViewer>(window, "AreaScroll").GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Slot", texts);
        Assert.Contains("Name", texts);
        Assert.Contains("1–16 characters: letters, numbers, spaces, _ or -", texts);
        Assert.Contains("Native A2 Lite · 48 kHz · no CLO conversion.", texts);
        Assert.Contains("One NAM block per preset. A model in use cannot be replaced.", texts);
    }
}
