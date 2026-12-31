using Avalonia;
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
        public Exception? ReadFailure { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        /// <summary>The connection the pedal is in; a new object is a new connection (the pedal may have changed).</summary>
        public object Session { get; set; } = new();
        readonly SessionSlots<NamSlotInfo> remembered = new();
        public IReadOnlyList<NamSlotInfo>? RememberedSlots => remembered.Fresh(Connected ? Session : null);
        public void SlotsRead(IReadOnlyList<NamSlotInfo> slots) => remembered.Store(Connected ? Session : null, slots, 32);
        public void ForgetSlots() => remembered.Forget();
        public void Set(int slot, string name) => Slots[slot] = new NamSlotInfo(slot, name, 0);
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
        public Task<IReadOnlyList<NamSlotInfo>> ReadSlotsAsync()
        {
            Reads++;
            if (ReadFailure is not null) throw ReadFailure;
            return Task.FromResult<IReadOnlyList<NamSlotInfo>>([.. Slots]);
        }
        public Task RefreshNamesAsync() { NameRefreshes++; return Task.CompletedTask; }
        public void CheckModel(string path) { if (ModelError is not null) throw ModelError; }

        public async Task<string> UploadAsync(string path, int slot, string name, IProgress<string> progress)
        {
            if (Failure is not null) throw Failure;
            if (Gate is not null) await Gate.Task;
            Calls.Add($"upload {path} {slot} {name}");
            Slots[slot] = new NamSlotInfo(slot, name, 0);
            return "/tmp/nam-backup";
        }

        public Task<string> RenameAsync(int slot, string name, IProgress<string> progress)
        {
            if (Failure is not null) throw Failure;
            Calls.Add($"rename {slot} {name}");
            Slots[slot] = new NamSlotInfo(slot, name, 0);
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
        await window.Idle(); // arriving reads the slots by itself
        return (window, host);
    }

    /// <summary>The cells of one list row, built by the list's own template (no layout needed).</summary>
    static string[] RowTexts(ListBox list, object item)
    {
        var row = list.ItemTemplate!.Build(item)!;
        return row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
    }

    static ListBox Slots(Control window) => Named<ListBox>(window, "NamSlots");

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
        Slots(window).SelectedIndex = slot;
    }

    [AvaloniaFact]
    public async Task Opens_with_the_upstream_controls_and_reads_the_32_slots()
    {
        var (window, host) = await Open();
        Assert.Equal("Cargar NAM", window.Title);
        Assert.Equal(1, host.Reads);
        var list = Slots(window);
        Assert.Equal(32, list.ItemCount);
        Assert.Equal(0, list.SelectedIndex);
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
        // Fable N2: slots that were not read are never listed; the empty state says so.
        Assert.Equal(0, Slots(window).ItemCount);
        Assert.True(Named<Border>(window, "NamEmpty").IsVisible);
        Assert.False(Named<Button>(window, "NamReadEmpty").IsEnabled);
        Assert.Equal("0 de 32", Named<TextBlock>(window, "NamCount").Text);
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
        Assert.Equal(1, Slots(window).SelectedIndex);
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
        Assert.True(Slots(window).IsEnabled);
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
        Assert.Equal(["NamRead"], Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>().Select(b => b.Name)); // the icon-only reload
        Assert.Equal(860, window.DesignWidth);
        Assert.Equal(500, window.DesignHeight);
        Assert.Equal(760, window.MinWidth);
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
        var empty = Named<Border>(window, "NamEmpty").GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Slots not read", empty);
        Assert.Contains("Read the 32 slots to see the NAM models.", empty);
        Assert.Equal("Select a slot from the list.", Named<TextBlock>(window, "NamTarget").Text);
        var texts = Named<ScrollViewer>(window, "AreaScroll").GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Slot", texts);
        Assert.Contains("Name", texts);
        Assert.Contains("1–16 characters: letters, numbers, spaces, _ or -", texts);
        Assert.Contains("Native A2 Lite · 48 kHz · no CLO conversion.", texts);
        Assert.Contains("One NAM block per preset. A model in use cannot be replaced.", texts);
        Assert.Contains("Choose the slot in the list on the left.", texts);
    }

    [AvaloniaFact]
    public async Task Arriving_connected_reads_the_slots_by_itself_and_lists_them()
    {
        var (window, host) = await Open();
        Assert.Equal(1, host.Reads);
        Assert.Equal(32, Slots(window).ItemCount);
        Assert.False(Named<Border>(window, "NamEmpty").IsVisible);
        Assert.Equal("32 de 32", Named<TextBlock>(window, "NamCount").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_offline_reads_nothing_and_shows_the_unread_state_without_an_error()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal(0, host.NameRefreshes);
        Assert.Equal(UiTheme.Text2, Named<TextBlock>(window, "NamStatus").Foreground);
        Assert.Equal(0, Slots(window).ItemCount);
        Assert.True(Named<Border>(window, "NamEmpty").IsVisible);
        Assert.Equal("Posiciones no leídas", Named<Border>(window, "NamEmpty").GetLogicalDescendants().OfType<TextBlock>().First().Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_again_in_the_same_connection_shows_the_slots_without_reading_again()
    {
        var (first, host) = await Open();
        first.Close();
        host.Set(4, "Changed");
        var (again, _) = await Open(host);
        Assert.Equal(1, host.Reads);
        var list = Slots(again);
        Assert.Equal(32, list.ItemCount);
        Assert.Equal(["05", "vacío"], RowTexts(list, list.Items.Cast<object>().ElementAt(4))); // what this session read, not the pedal's news
        Assert.Equal("Destino disponible. Elige archivo NAM y nombre para cargar.", Status(again));
        again.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_after_the_pedal_changed_reads_again()
    {
        var (first, host) = await Open();
        first.Close();
        host.Session = new object(); // reconnected: another connection
        host.Set(4, "Changed");
        var (again, _) = await Open(host);
        Assert.Equal(2, host.Reads);
        var list = Slots(again);
        Assert.Equal(["05", "Changed"], RowTexts(list, list.Items.Cast<object>().ElementAt(4)));
        again.Close();
    }

    [AvaloniaFact]
    public async Task A_load_leaves_the_new_names_remembered_and_a_failed_one_forgets_them()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile("Lead Amp.nam"), 5);
        await Click(window, "NamLoad");
        window.Close();
        int reads = host.Reads; // open, recheck, verified reread
        var (again, _) = await Open(host);
        Assert.Equal(reads, host.Reads);
        var list = Slots(again);
        Assert.Equal(["06", "Lead Amp"], RowTexts(list, list.Items.Cast<object>().ElementAt(5)));

        host.Failure = new IOException("NAM USB rejected request: invalid request (2). No automatic retry.");
        await Choose(again, host, NamFile(), 6);
        await Click(again, "NamLoad");
        again.Close();
        host.Failure = null;
        var (last, _) = await Open(host);
        Assert.True(host.Reads > reads + 1); // a failed write is never trusted: it read again
        Assert.Equal(host.Reads, reads + 2);
        last.Close();
    }

    [AvaloniaFact]
    public async Task A_rename_leaves_the_new_name_remembered()
    {
        var (window, host) = await Open();
        Named<TextBox>(window, "NamName").Text = "Crunch";
        await Click(window, "NamRename");
        window.Close();
        int reads = host.Reads;
        var (again, _) = await Open(host);
        Assert.Equal(reads, host.Reads);
        var list = Slots(again);
        Assert.Equal(["01", "Crunch"], RowTexts(list, list.Items.Cast<object>().ElementAt(0)));
        again.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_arrival_read_is_shown_and_the_next_visit_tries_again()
    {
        var (window, host) = await Open(new Host { ReadFailure = new IOException("Sin respuesta de la GP-200.") });
        Assert.Equal("Sin respuesta de la GP-200.", Status(window));
        Assert.True(Named<Border>(window, "NamEmpty").IsVisible);
        window.Close();
        host.ReadFailure = null;
        var (again, _) = await Open(host);
        Assert.Equal(2, host.Reads);
        Assert.Equal(32, Slots(again).ItemCount);
        again.Close();
    }

    [AvaloniaFact]
    public async Task A_partial_or_unverified_read_is_not_remembered()
    {
        var host = new Host();
        host.Slots.RemoveAt(31); // 31 of 32 slots
        var (partial, _) = await Open(host);
        Assert.Equal(31, Slots(partial).ItemCount);
        partial.Close();
        var (second, _) = await Open(host);
        Assert.Equal(2, host.Reads);
        second.Close();

        host.Slots.Add(new NamSlotInfo(31, "", 0, Verified: false));
        var (unverified, _) = await Open(host);
        unverified.Close();
        var (third, _) = await Open(host);
        Assert.Equal(4, host.Reads);
        third.Close();
    }

    [AvaloniaFact]
    public async Task The_header_reload_button_is_icon_only_and_reads_the_slots_again()
    {
        var (window, host) = await Open();
        var reload = Named<Button>(Named<Grid>(window, "AreaHeader"), "NamRead");
        Assert.Equal("Recargar", ToolTip.GetTip(reload));
        Assert.Equal("Recargar", Avalonia.Automation.AutomationProperties.GetName(reload));
        Assert.Empty(reload.GetLogicalDescendants().OfType<TextBlock>());
        host.Set(6, "Fresh");
        await Click(window, "NamRead");
        Assert.Equal(2, host.Reads);
        Assert.Equal(["07", "Fresh"], RowTexts(Slots(window), Slots(window).Items.Cast<object>().ElementAt(6)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_reload_button_follows_the_english_language()
    {
        var (window, _) = await Open(language: "en");
        var reload = Named<Button>(window, "NamRead");
        Assert.Equal("Reload", ToolTip.GetTip(reload));
        Assert.Equal("Reload", Avalonia.Automation.AutomationProperties.GetName(reload));
        Assert.Equal("32 of 32", Named<TextBlock>(window, "NamCount").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_rows_show_number_name_and_occupied_or_empty_from_the_inventory()
    {
        var (window, _) = await Open();
        var list = Slots(window);
        var items = list.Items.Cast<object>().ToList();
        Assert.Equal(["01", "Clean"], RowTexts(list, items[0]));
        Assert.Equal(["03", "Lead"], RowTexts(list, items[2])); // in use by a preset, still occupied
        Assert.Equal(["02", "vacío"], RowTexts(list, items[1]));
        Assert.Equal(["32", "vacío"], RowTexts(list, items[31]));
        var cell = Assert.IsType<Grid>(list.ItemTemplate!.Build(items[1])).Children.OfType<TextBlock>().Last();
        Assert.Equal(Avalonia.Media.FontStyle.Italic, cell.FontStyle);
        var name = Assert.IsType<Grid>(list.ItemTemplate!.Build(items[0])).Children.OfType<TextBlock>().Last();
        Assert.Equal(Avalonia.Media.FontStyle.Normal, name.FontStyle);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_rows_say_empty_in_english()
    {
        var (window, _) = await Open(language: "en");
        var list = Slots(window);
        Assert.Equal(["02", "empty"], RowTexts(list, list.Items.Cast<object>().ElementAt(1)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selecting_a_slot_sets_the_target_and_the_actions_follow_it()
    {
        var (window, host) = await Open();
        await Choose(window, host, NamFile(), 0);
        var list = Slots(window);
        var load = Named<Button>(window, "NamLoad");
        var rename = Named<Button>(window, "NamRename");
        var target = Named<TextBlock>(window, "NamTarget");
        Assert.Equal("NAM 01 · Clean · disponible", target.Text); // the read keeps the first slot selected, like the IR list
        Assert.True(load.IsEnabled);
        Named<TextBox>(window, "NamName").Text = "Crunch";
        Assert.True(rename.IsEnabled);

        list.SelectedIndex = 1; // empty: load, nothing to rename
        Assert.Equal("NAM 02 · vacío · disponible", target.Text);
        Assert.True(load.IsEnabled);
        Assert.False(rename.IsEnabled);

        list.SelectedIndex = 2; // in use by a preset
        Assert.Equal("NAM 03 · Lead · seleccionado en un preset", target.Text);
        Assert.False(load.IsEnabled);
        Assert.False(rename.IsEnabled);

        list.SelectedIndex = -1;
        Assert.Equal("Selecciona una posición de la lista.", target.Text);
        Assert.False(load.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_load_goes_to_the_selected_row()
    {
        var (window, host) = await Open();
        string path = NamFile();
        await Choose(window, host, path, 9);
        await Click(window, "NamLoad");
        Assert.Equal([$"upload {path} 9 Clean Amp"], host.Calls);
        Assert.Contains("NAM 10 ·", Assert.Single(host.Confirms));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_the_reload_and_the_actions_wait_while_a_load_runs()
    {
        var host = new Host { Gate = new TaskCompletionSource() };
        var (window, _) = await Open(host);
        await Choose(window, host, NamFile(), 3);
        Named<Button>(window, "NamLoad").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Yield();
        Assert.False(Slots(window).IsEnabled);
        Assert.False(Named<Button>(window, "NamLoad").IsEnabled);
        Assert.False(Named<Button>(window, "NamRead").IsEnabled);
        host.Gate.SetResult();
        await window.Idle();
        Assert.True(Slots(window).IsEnabled);
        Assert.True(Named<Button>(window, "NamRead").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Firmware_without_the_loader_lists_the_stored_names_and_remembers_nothing()
    {
        var host = new Host { HasLoader = false };
        var (window, _) = await Open(host);
        var list = Slots(window);
        Assert.Equal(32, list.ItemCount);
        Assert.Equal(["01", "stored 1"], RowTexts(list, list.Items.Cast<object>().ElementAt(0)));
        window.Close();
        var (again, _) = await Open(host);
        Assert.Equal(2, host.NameRefreshes);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_list_pane_matches_the_ir_one()
    {
        var (window, _) = await Open();
        var pane = Named<Border>(window, "NamSlotsPane");
        Assert.Same(UiTheme.Surface1, pane.Background);
        Assert.Equal(new Thickness(0, 0, 1, 0), pane.BorderThickness);
        Assert.Equal(288, pane.Width);
        Assert.Contains("POSICIONES NAM", pane.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text?.ToUpperInvariant()));
        window.Close();
    }
}
