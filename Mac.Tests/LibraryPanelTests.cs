using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T6 (odd/tasks/ui-redesign.md S8): preset management on the pedal and on this Mac, through fakes.</summary>
[Collection("UiLanguage")]
public sealed class LibraryPanelTests : IDisposable
{
    static readonly List<string> Created = [];
    static string Track(string folder) { lock (Created) Created.Add(folder); return folder; }
    public void Dispose()
    {
        lock (Created)
        {
            foreach (var folder in Created)
                try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Created.Clear();
        }
    }

    static byte[] Bytes() => new EditorWindow([], autoConnect: false).ExportCurrentBytes();

    sealed class FakePedal : IPedalBank
    {
        public List<string> Calls { get; } = [];
        public string[] Names { get; } = Enumerable.Range(0, 256).Select(i => i < 6 ? $"Preset {i}" : "").ToArray();
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() => Task.FromResult<IReadOnlyList<PedalSlot>>(Names.Select((n, i) => new PedalSlot(i, n, n.Length == 0)).ToList());
        public HashSet<int> Occupied { get; } = [];
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(!Occupied.Contains(slot) && Names[slot].Length == 0);
        public Exception? FailWith { get; set; }
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(Bytes());
        public Task RenameAsync(int slot, string name) { Calls.Add($"rename {slot} {name}"); return Task.CompletedTask; }
        public Task CopyAsync(int source, int destination, bool move) { Calls.Add($"{(move ? "move" : "copy")} {source}->{destination}"); return Task.CompletedTask; }
        public Task SwapAsync(int first, int second) { Calls.Add($"swap {first}<->{second}"); return Task.CompletedTask; }
        public Task ClearAsync(int slot) { if (FailWith is not null) throw FailWith; Calls.Add($"clear {slot}"); return Task.CompletedTask; }
        public Task CopyBankAsync(int source, int destination, bool move) { Calls.Add($"{(move ? "movebank" : "copybank")} {source}->{destination}"); return Task.CompletedTask; }
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) { Calls.Add($"replace {first} x{presets.Count}"); return Task.CompletedTask; }
    }

    sealed class Host(IPedalBank? pedal) : ILibraryHost
    {
        public bool ConfirmAnswer { get; set; } = true;
        public int? SlotAnswer { get; set; } = 10;
        public List<string> Confirmations { get; } = [];
        public string? Announced { get; private set; }
        public string BackupRoot { get; } = Track(Directory.CreateTempSubdirectory("gp200-backup-").FullName);
        public IPedalBank? Pedal => pedal;
        public bool Busy { get; set; }
        public bool SupportsBankMove { get; set; } = true;
        public int AfterWrites { get; private set; }
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public Task AfterPedalWriteAsync() { AfterWrites++; return Task.CompletedTask; }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<int?> AskSlotAsync(string title) => Task.FromResult(SlotAnswer);
        public void Announce(string message) => Announced = message;
    }

    [AvaloniaFact]
    public async Task Pedal_operations_call_the_bank_with_the_right_slots_after_confirmation()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var host = new Host(pedal);
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        Assert.Equal(256, panel.PedalSlots.Count);
        Assert.True(panel.PedalSlots[7].Empty);

        await panel.RenamePedalAsync(2, "Nuevo nombre");
        await panel.DuplicatePedalAsync(2);
        await panel.MovePedalAsync(3);
        await panel.SwapPedalAsync(0, 1);
        await panel.ClearPedalAsync(4);
        await panel.CopyBankAsync(0);
        await panel.MoveBankAsync(1);

        Assert.Equal(["rename 2 Nuevo nombre", "copy 2->10", "move 3->10", "swap 0<->1", "clear 4", "copybank 0->8", "movebank 4->8"], pedal.Calls);
        // Exactly one confirmation per destructive or overwriting operation, naming it and the automatic backup folder.
        Assert.Equal(5, host.Confirmations.Count);
        Assert.Contains("Se moverá", host.Confirmations[0]);
        Assert.Contains("Se intercambiarán", host.Confirmations[1]);
        Assert.Contains("Se vaciará", host.Confirmations[2]);
        Assert.Contains("Se copiará el banco", host.Confirmations[3]);
        Assert.Contains("Se moverá el banco", host.Confirmations[4]);
        Assert.All(host.Confirmations, c => Assert.Contains("/tmp/auto-backups", c));
        Assert.Equal(7, host.AfterWrites);
    }

    [AvaloniaFact]
    public async Task Declining_a_confirmation_writes_nothing()
    {
        var pedal = new FakePedal();
        var host = new Host(pedal) { ConfirmAnswer = false };
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.ClearPedalAsync(4);
        await panel.MovePedalAsync(3);
        Assert.Empty(pedal.Calls);
    }

    [AvaloniaFact]
    public async Task Names_longer_than_16_or_not_ascii_are_rejected_before_writing()
    {
        var pedal = new FakePedal();
        var host = new Host(pedal);
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.RenamePedalAsync(2, "Nombre demasiado largo");
        await panel.RenamePedalAsync(2, "Canción");
        Assert.Empty(pedal.Calls);
        Assert.Equal("El nombre debe tener de 1 a 16 caracteres ASCII imprimibles.", host.Announced);
    }

    [AvaloniaFact]
    public async Task Without_the_pedal_its_operations_are_disabled_and_explained()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(null);
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.ClearPedalAsync(4);
        Assert.False(panel.PedalAvailable);
        Assert.Equal("Conecta la GP-200 para leer, reordenar, renombrar o borrar sus presets. Los presets de este Mac siguen disponibles.", host.Announced);
    }

    [AvaloniaFact]
    public async Task Backup_saves_all_256_presets_and_sending_local_presets_fills_consecutive_slots()
    {
        var pedal = new FakePedal();
        var host = new Host(pedal);
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();

        string folder = (await panel.BackupAsync())!;
        Assert.Equal(256, Directory.GetFiles(folder, "*.prst").Length);
        Assert.StartsWith(host.BackupRoot, folder);

        var bytes = Bytes();
        await panel.SendToPedalAsync([bytes, bytes, bytes]);
        Assert.Contains("replace 10 x3", pedal.Calls);
    }

    [AvaloniaFact]
    public async Task Moving_or_copying_onto_the_same_slot_or_bank_is_refused_before_writing()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var host = new Host(pedal) { SlotAnswer = 0 };
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.MovePedalAsync(0);
        await panel.DuplicatePedalAsync(0);
        await panel.SwapPedalAsync(0, 0);
        host.SlotAnswer = 2; // same bank as slot 0
        await panel.MoveBankAsync(0);
        await panel.CopyBankAsync(0);
        Assert.Empty(pedal.Calls);
        Assert.Empty(host.Confirmations);
        Assert.Equal("Elige una posición distinta de la de origen.", host.Announced);
    }

    [AvaloniaFact]
    public void Looking_up_scenes_never_fails_on_an_unreadable_folder()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) return;
        var root = Track(Directory.CreateTempSubdirectory("gp200-scenes-").FullName);
        var locked = Directory.CreateDirectory(Path.Combine(root, "songs", "locked")).FullName;
        var preset = Path.Combine(root, "x.prst");
        File.WriteAllBytes(preset, Bytes());
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Null(SceneSet.ForPresetFile(preset));
        }
        finally { File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    [AvaloniaFact]
    public async Task Duplicating_onto_a_slot_the_pedal_reports_as_used_asks_even_if_the_list_is_stale()
    {
        var pedal = new FakePedal();
        var host = new Host(pedal) { SlotAnswer = 10, ConfirmAnswer = false };
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();   // the list says slot 10 is empty
        pedal.Occupied.Add(10);            // but the pedal has a preset there now
        await panel.DuplicatePedalAsync(2);
        Assert.Single(host.Confirmations);
        Assert.Empty(pedal.Calls);
    }

    [AvaloniaFact]
    public async Task Pedal_writes_wait_for_live_edits_and_bank_moves_need_the_custom_profile()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var host = new Host(pedal) { Busy = true };
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.ClearPedalAsync(4);
        Assert.Equal("Espera a que termine la edición en vivo antes de cambiar presets en el pedal.", host.Announced);
        host.Busy = false;
        host.SupportsBankMove = false;
        await panel.MoveBankAsync(1);
        Assert.Equal("Mover un banco completo solo está disponible con el firmware Custom (perfil MX42).", host.Announced);
        Assert.Empty(pedal.Calls);
    }

    [AvaloniaFact]
    public async Task A_failed_pedal_write_is_reported_and_the_list_refreshed()
    {
        var pedal = new FakePedal { FailWith = new IOException("timeout del pedal") };
        var host = new Host(pedal);
        var panel = new LibraryPanel(host);
        await panel.RefreshPedalAsync();
        await panel.ClearPedalAsync(4);
        Assert.Equal("No se pudo completar: timeout del pedal", host.Announced);
        Assert.Equal(1, host.AfterWrites);
    }

    [AvaloniaFact]
    public async Task Renaming_a_pedal_preset_happens_in_the_list_itself()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var panel = new LibraryPanel(new Host(pedal));
        var window = new Window { Width = 400, Height = 800, Content = panel };
        window.Show();
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        panel.BeginRename(2);
        window.UpdateLayout();
        var box = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "RenameBox");
        Assert.Equal(pedal.Names[2], box.Text);
        Assert.Equal(16, box.MaxLength);
        box.Text = "Lead";
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        await panel.Idle();
        Assert.Equal(["rename 2 Lead"], pedal.Calls);

        panel.BeginRename(3);
        window.UpdateLayout();
        box = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "RenameBox");
        box.Text = "Otro";
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        await panel.Idle();
        window.UpdateLayout();
        Assert.Equal(["rename 2 Lead"], pedal.Calls);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<TextBox>(), t => t.Name == "RenameBox");
        window.Close();
    }

    // ---------- main-fidelity T3 (odd/tasks/main-fidelity.md S5): the artboard's library look ----------

    static (LibraryPanel Panel, Window Window) Shown(Host host)
    {
        var panel = new LibraryPanel(host);
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        return (panel, window);
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static List<string> Texts(Control control) =>
        control.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

    static List<int> Rows(Window window) =>
        window.GetLogicalDescendants().OfType<Border>().Where(b => b.Name?.StartsWith("Slot", StringComparison.Ordinal) == true).Select(b => (int)b.Tag!).ToList();

    [AvaloniaFact]
    public async Task The_header_has_backup_and_collapse_and_the_sources_are_a_segmented_pair()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Contains("PRESETS", Texts(panel));
        Assert.Contains("Respaldo", Texts(Named<Button>(window, "LibraryBackup")));
        bool collapsed = false;
        panel.CollapseRequested += () => collapsed = true;
        Named<Button>(window, "LibraryCollapse").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(collapsed);
        var pedalTab = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourcePedal");
        var macTab = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourceMac");
        Assert.Contains("En la GP-200", Texts(pedalTab));
        Assert.Contains("En este Mac", Texts(macTab));
        Assert.Single(pedalTab.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Single(macTab.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Pedal_presets_are_grouped_by_bank_with_codes_empty_slots_and_the_current_row()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        panel.CurrentSlot = 2;
        window.UpdateLayout();

        var bank1 = Named<Control>(window, "Bank01");
        Assert.Contains("BANCO 01", Texts(bank1));
        Assert.Contains(" · 4 de 4", Texts(bank1));
        Assert.Contains(" · 2 de 4", Texts(Named<Control>(window, "Bank02")));
        Assert.Contains(" · vacío", Texts(Named<Control>(window, "Bank03")));
        Assert.Equal(64, window.GetLogicalDescendants().OfType<Control>().Count(c => c.Name is { } n && n.StartsWith("Bank", StringComparison.Ordinal) && !n.EndsWith("Toggle", StringComparison.Ordinal)));
        // Banks with presets open; empty banks start closed.
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));

        var current = Named<Border>(window, "Slot2");
        Assert.Contains("cur", current.Classes);
        Assert.DoesNotContain("cur", Named<Border>(window, "Slot1").Classes);
        Assert.Contains("01-C", Texts(current));
        var empty = Named<Border>(window, "Slot7").GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == "vacío");
        Assert.Equal(Avalonia.Media.FontStyle.Italic, empty.FontStyle);
        Assert.NotNull(Named<Border>(window, "Slot0").GetLogicalDescendants().OfType<Button>().SingleOrDefault(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Acciones de 01-A"));

        // A bank header collapses and reopens its rows.
        Named<Button>(window, "Bank01Toggle").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.Equal([4, 5, 6, 7], Rows(window));
        Named<Button>(window, "Bank03Toggle").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.Equal([4, 5, 6, 7, 8, 9, 10, 11], Rows(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Search_filters_the_rows_by_name_or_code()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var search = Named<TextBox>(window, "LibrarySearch");
        Assert.Equal("Buscar preset o slot", search.Watermark);

        search.Text = "preset 5";
        window.UpdateLayout();
        Assert.Equal([5], Rows(window));
        search.Text = "01-c";
        window.UpdateLayout();
        Assert.Equal([2], Rows(window));
        search.Text = "";
        window.UpdateLayout();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_notice_card_tells_the_last_read_and_the_connection()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var offline = string.Concat(Texts(Named<Control>(window, "LibraryNotice")));
        Assert.Contains("Última lectura:", offline);
        Assert.Contains("sin conexión", offline);
        window.Close();

        (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var online = string.Concat(Texts(Named<Control>(window, "LibraryNotice")));
        Assert.Contains("Última lectura:", online);
        Assert.Contains("hoy " + DateTime.Now.ToString("HH:mm"), online);
        Assert.Contains("256 presets", online);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Select_mode_checks_rows_and_exports_them_without_writing_to_the_pedal()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var host = new Host(pedal);
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Empty(window.GetLogicalDescendants().OfType<CheckBox>());

        var select = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LibrarySelect");
        Assert.Contains("Seleccionar", Texts(select));
        select.IsChecked = true;
        window.UpdateLayout();
        Assert.Equal(8, window.GetLogicalDescendants().OfType<CheckBox>().Count());
        Named<Border>(window, "Slot1").GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
        Named<Border>(window, "Slot3").GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
        window.UpdateLayout();
        Assert.Contains("2 seleccionados", string.Concat(Texts(Named<Control>(window, "LibraryPickBar"))));

        var files = await panel.ExportSelectedAsync();
        foreach (var file in files) Track(Path.GetDirectoryName(file)!);
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.True(File.Exists(f)));
        Assert.Empty(pedal.Calls);

        select.IsChecked = false;
        window.UpdateLayout();
        Assert.Empty(window.GetLogicalDescendants().OfType<CheckBox>());
        window.Close();
    }

    [AvaloniaFact]
    public void The_library_collapse_button_hides_the_library_column()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.LibraryToggle.IsChecked = true;
        var panel = window.GetLogicalDescendants().OfType<LibraryPanel>().Single();
        panel.RequestCollapse();
        Assert.False(window.LibraryToggle.IsChecked);
        window.Close();
    }
}
