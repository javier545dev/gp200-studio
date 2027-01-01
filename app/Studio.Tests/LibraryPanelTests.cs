using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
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
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, Names[slot], Names[slot].Length == 0));
    }

    sealed class Host(IPedalBank? pedal) : ILibraryHost
    {
        public bool ConfirmAnswer { get; set; } = true;
        public int? SlotAnswer { get; set; } = 10;
        public List<string> Confirmations { get; } = [];
        public string? Announced { get; private set; }
        public string BackupRoot { get; } = Track(Directory.CreateTempSubdirectory("gp200-backup-").FullName);
        public IPedalBank? Pedal { get; set; } = pedal;
        public bool Busy { get; set; }
        public bool SupportsBankMove { get; set; } = true;
        public int AfterWrites { get; private set; }
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public Task AfterPedalWriteAsync() { AfterWrites++; return Task.CompletedTask; }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<int?> AskSlotAsync(string title) => Task.FromResult(SlotAnswer);
        public void Announce(string message) => Announced = message;
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(choices.Count > 0 ? choices[0].Folder : null);
        public List<string> Songs { get; } = [];
        public Task LoadSongAsync() { Songs.Add("song"); return Task.CompletedTask; }
        public Task LoadSetlistAsync() { Songs.Add("setlist"); return Task.CompletedTask; }
        public List<int> Leveled { get; } = [];
        public Task LevelBankAsync(int firstSlot) { Leveled.Add(firstSlot); return Task.CompletedTask; }
    }

    // ---------- odd/tasks/roadmap-songs-live.md T15, S11: "Cargar canción…" and "Cargar setlist…" ----------

    [AvaloniaFact]
    public void The_pedal_list_offers_load_song_and_load_setlist_which_are_disabled_offline_with_a_hint()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.ShowSource(pedal: true);
        window.UpdateLayout();

        var song = Named<Button>(window, "LibraryLoadSong");
        var setlist = Named<Button>(window, "LibraryLoadSetlist");
        Assert.Equal(["Cargar canción…", "Cargar setlist…"], new[] { song, setlist }.Select(SceneBarTests.TextOf));
        Assert.All(new[] { song, setlist }, b =>
        {
            Assert.True(b.IsVisible);
            Assert.False(b.IsEnabled);
            Assert.Equal("Conecta la GP-200 para cargar canciones.", ToolTip.GetTip(b));
            Assert.True(ToolTip.GetShowOnDisabled(b));
        });
        window.Close();
    }

    [AvaloniaFact]
    public void Connected_the_entries_call_the_host_and_on_this_Mac_they_are_hidden()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        window.UpdateLayout();
        var song = Named<Button>(window, "LibraryLoadSong");
        var setlist = Named<Button>(window, "LibraryLoadSetlist");
        Assert.True(song.IsEnabled && setlist.IsEnabled);

        ClickButton(song);
        ClickButton(setlist);
        Assert.Equal(["song", "setlist"], host.Songs);

        panel.ShowSource(pedal: false);
        Assert.False(Named<Border>(window, "LibrarySongActions").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_entries_follow_the_language_and_the_connection()
    {
        var host = new Host(null);
        MacText.SetLanguage("en", persist: false);
        try
        {
            var (panel, window) = Shown(host);
            panel.ShowSource(pedal: true);
            Assert.Equal("Load song…", SceneBarTests.TextOf(Named<Button>(window, "LibraryLoadSong")));
            Assert.Equal("Load setlist…", SceneBarTests.TextOf(Named<Button>(window, "LibraryLoadSetlist")));
            Assert.Equal("Connect the GP-200 to load songs.", ToolTip.GetTip(Named<Button>(window, "LibraryLoadSong")));

            host.Pedal = new FakePedal();
            panel.ShowSource(pedal: true);
            Assert.True(Named<Button>(window, "LibraryLoadSong").IsEnabled);
            window.Close();
        }
        finally { MacText.SetLanguage("es", persist: false); }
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
        // Respaldo is no longer here: its two actions live in the header "…" menu (studio-custom-dropdowns.md S5).
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Control>(), c => c.Name is "LibraryBackup" or "LibraryBackupHost");
        Assert.DoesNotContain("Respaldo", Texts(panel));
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
        // Artboard .selbar for the pedal source: one action and its note.
        Assert.Equal("Exportar .prst", Texts(Named<Button>(window, "LibrarySelExport")).Single());
        Assert.False(Named<Button>(window, "LibrarySelSend").IsVisible);
        Assert.Equal("Se guardan como archivos .prst en este Mac.", Named<TextBlock>(window, "LibrarySelNote").Text);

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
        var column = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LibraryColumn");
        Assert.True(column.IsVisible);
        var panel = window.GetLogicalDescendants().OfType<LibraryPanel>().Single();
        panel.RequestCollapse();
        Assert.False(column.IsVisible);
        window.Close();
    }

    // ---------- Fable review section 4 (odd/tasks/fable-review-main.md L1-L10, checklist 13) ----------

    // User 2026-12-31: "el boton de respaldo ponle un dropdown como el que tiene el menu de 3 puntos".
    [AvaloniaFact]
    public void The_presets_header_has_the_title_and_the_collapse_button_only()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        window.UpdateLayout();
        var collapse = Named<Button>(window, "LibraryCollapse");
        var header = Assert.IsType<Grid>(collapse.Parent);
        Assert.Equal(["PRESETS"], Texts(header));
        Assert.Equal(2, header.ColumnDefinitions.Count);
        Assert.Equal(2, header.Children.Count);
        Assert.Equal(1, Grid.GetColumn(collapse));
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Respaldo");
        window.Close();
    }

    [AvaloniaFact]
    public async Task L1_L2_L9_L10_buttons_are_factory_buttons_with_vector_icons()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        // L1: 24x24, 1 px --line2 border on --s2, radius 6, icon in a 14x14 box, no text glyph.
        var hide = Named<Button>(window, "LibraryCollapse");
        Assert.Contains("ui", hide.Classes);
        Assert.Equal(24, hide.Bounds.Width);
        Assert.Equal(24, hide.Bounds.Height);
        Assert.Equal(new Avalonia.Thickness(1), hide.BorderThickness);
        Assert.Equal(new Avalonia.CornerRadius(6), hide.CornerRadius);
        Assert.Same(UiTheme.Surface2, hide.Background);
        Assert.Same(UiTheme.Line2, hide.BorderBrush);
        var hideIcon = hide.GetLogicalDescendants().OfType<Viewbox>().Single();
        Assert.Equal(14, hideIcon.Width);
        Assert.Equal(14, hideIcon.Height);
        Assert.Empty(hide.GetLogicalDescendants().OfType<TextBlock>());

        // L10: Seleccionar is .btn.sm at 26 px.
        var select = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LibrarySelect");
        Assert.Contains("ui", select.Classes);
        Assert.Equal(26, select.Bounds.Height);
        Assert.Equal(26, select.MinHeight);

        // L9: the kebab is 26x22 with three drawn dots, never the "⋯" glyph.
        var kebab = Named<Border>(window, "Slot0").GetLogicalDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Acciones de 01-A");
        Assert.Equal(26, kebab.Bounds.Width);
        Assert.Equal(22, kebab.Bounds.Height);
        Assert.Single(kebab.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "⋯");
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Content is string);

        // L8: the bank chevron is a 10x10 vector.
        var chevron = Named<Button>(window, "Bank01Toggle").GetLogicalDescendants().OfType<Viewbox>().Single();
        Assert.Equal(10, chevron.Width);
        Assert.Equal(10, chevron.Height);
        window.Close();
    }

    [AvaloniaFact]
    public async Task L3_without_the_pedal_the_GP200_source_stays_selected_with_the_last_read_list()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(null);
        var (panel, window) = Shown(host);
        window.UpdateLayout();
        // Never read: "En la GP-200" is the source, the list is empty and the note says "nunca".
        Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourcePedal").IsChecked);
        Assert.True(Named<Control>(window, "LibraryNotice").IsVisible);
        Assert.Contains("nunca", Texts(Named<Control>(window, "LibraryNotice")));
        Assert.Empty(Rows(window));

        host.Pedal = new FakePedal();
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));

        // Disconnected: the source does not change and the list read last time stays, its actions greyed.
        host.Pedal = null;
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourcePedal").IsChecked);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        var note = Named<Panel>(window, "LibraryNotice");
        Assert.Contains("sin conexión", Texts(note));
        Assert.Contains("hoy " + DateTime.Now.ToString("HH:mm"), string.Concat(Texts(note)));
        Assert.NotNull(note.Children.OfType<Avalonia.Controls.Shapes.Rectangle>().Single().StrokeDashArray);
        Assert.False(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LibrarySelect").IsEnabled);
        Assert.All(Named<Border>(window, "Slot0").GetLogicalDescendants().OfType<Button>(), b => Assert.False(b.IsEnabled));
        // L4: the second line of the note is 10.5/13.
        var second = note.GetLogicalDescendants().OfType<TextBlock>().Last();
        Assert.Equal(10.5, second.FontSize);
        Assert.Equal(13, second.LineHeight);
        window.Close();

        // The shell builds a new panel (language change...): same source, same cached list.
        (panel, window) = Shown(host);
        window.UpdateLayout();
        Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourcePedal").IsChecked);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        // Only the user changes the source, and that choice is kept too.
        panel.ShowSource(pedal: false);
        window.Close();
        (_, window) = Shown(host);
        Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "SourceMac").IsChecked);
        window.Close();
    }

    // ---------- "En este Mac" as artboard 04 (src=mac): notice, groups, rows with kind / name / date / menu, select bar ----------

    static readonly DateTime Today = DateTime.Today;

    static List<LocalPreset> LocalSeed() =>
    [
        new("f1", ".prst", "75 Chocolate", Draft: false, Today.AddDays(-40), Unsaved: false),
        new("f2", ".prst", "75 The Sound", Draft: false, Today.AddDays(-40), Unsaved: true),
        new("f3", ".prst", "Robbers ambient", Draft: false, Today.AddDays(-47), Unsaved: false),
        new("f4", ".prst", "Sex directo", Draft: false, Today.AddDays(-54), Unsaved: false),
        new("d1", "IA", "Somebody Else", Draft: true, Today.AddHours(9), Unsaved: false),
        new("d2", "IA", "Funk limpio", Draft: true, Today.AddDays(-1).AddHours(9), Unsaved: false),
        new("d3", "IA", "Girls brillante", Draft: true, Today.AddDays(-1).AddHours(8), Unsaved: false),
    ];

    static List<ListBoxItem> LocalRows(Window window) => window.GetVisualDescendants().OfType<ListBoxItem>().ToList();

    static List<string> RowTexts(Control row) => row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text ?? "").ToList();

    [AvaloniaFact]
    public void The_list_on_this_Mac_has_the_notice_the_two_groups_and_rows_with_kind_name_date_and_menu()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.SetLocal(LocalSeed(), current: "f2");
        panel.LocalMenu = _ => [("Renombrar", () => { })];
        panel.ShowSource(pedal: false);
        window.UpdateLayout();

        // .srcnote (not dashed, no dot): "<b>7 en este Mac</b>: archivos .prst y borradores de IA. No necesitan conexión."
        var notice = Named<Panel>(window, "LibraryNotice");
        Assert.True(notice.IsVisible);
        Assert.Null(notice.Children.OfType<Avalonia.Controls.Shapes.Rectangle>().Single().StrokeDashArray);
        Assert.Empty(notice.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>());
        var note = notice.GetLogicalDescendants().OfType<TextBlock>().Single();
        var runs = note.Inlines!.OfType<Avalonia.Controls.Documents.Run>().ToList();
        Assert.Equal("7 en este Mac", runs[0].Text);
        Assert.Same(UiTheme.Text, runs[0].Foreground);
        Assert.Equal(Avalonia.Media.FontWeight.SemiBold, runs[0].FontWeight);
        Assert.Equal(": archivos .prst y borradores de IA. No necesitan conexión.", runs[1].Text);
        Assert.Equal(11, note.FontSize);
        Assert.Equal(Avalonia.Media.TextWrapping.Wrap, note.TextWrapping);

        // Seleccionar works without the pedal on this source.
        Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LibrarySelect").IsEnabled);

        // .bank.grp-h.cap: "ARCHIVOS .PRST · 4" and "BORRADORES DE IA · 3", 24 high, margin-top 3, text at 12 px from the left.
        var files = Named<Border>(window, "LocalGroupFiles");
        var drafts = Named<Border>(window, "LocalGroupDrafts");
        Assert.Equal(["ARCHIVOS .PRST · 4"], Texts(files));
        Assert.Equal(["BORRADORES DE IA · 3"], Texts(drafts));
        Assert.Equal(24, files.Bounds.Height);
        Assert.Equal(3, files.Margin.Top);
        Assert.Equal(12, files.Padding.Left);
        var cap = files.GetLogicalDescendants().OfType<TextBlock>().Single();
        Assert.Equal(10.5, cap.FontSize);
        Assert.Equal(Avalonia.Media.FontWeight.Bold, cap.FontWeight);
        Assert.Equal(0.9, cap.LetterSpacing);

        // .row: 26 px, 3 px left edge, edge to edge.
        var rows = LocalRows(window);
        Assert.Equal(7, rows.Count);
        Assert.All(rows, r => Assert.Equal(26, r.Bounds.Height));
        Assert.All(rows, r => Assert.Equal(new Avalonia.Thickness(3, 0, 0, 0), r.BorderThickness));
        Assert.Equal(288 - 1, rows[0].Bounds.Width, 1.5);
        Assert.Equal([".prst", "75 Chocolate", LibraryPanel.DateLabel(Today.AddDays(-40), Today)], RowTexts(rows[0]));
        Assert.Equal(["IA", "Somebody Else", "hoy"], RowTexts(rows[4]));
        Assert.Equal(["IA", "Funk limpio", "ayer"], RowTexts(rows[5]));

        // .sl 11 px --tx3 in 30 px after 9 px; .nm2 12.5 with ellipsis; .dt 10.5 --tx3 at the right; kebab 26x22, enabled offline.
        var texts = rows[0].GetVisualDescendants().OfType<TextBlock>().ToList();
        var kind = texts.Single(t => t.Text == ".prst");
        Assert.Equal(11, kind.FontSize);
        Assert.Same(UiTheme.Text3, kind.Foreground);
        Assert.Equal(9, kind.Margin.Left);
        Assert.Equal(new GridLength(30), ((Grid)kind.Parent!).ColumnDefinitions[Grid.GetColumn(kind)].Width);
        var name = texts.Single(t => t.Text == "75 Chocolate");
        Assert.Equal(12.5, name.FontSize);
        Assert.Same(UiTheme.Text2, name.Foreground);
        Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, name.TextTrimming);
        Assert.Equal(8, name.Margin.Left);
        var date = texts.Single(t => t.Classes.Contains("dt"));
        Assert.Equal(10.5, date.FontSize);
        Assert.Same(UiTheme.Text3, date.Foreground);
        Assert.True(date.Bounds.X > name.Bounds.X);
        var kebab = rows[0].GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal("Acciones de 75 Chocolate", Avalonia.Automation.AutomationProperties.GetName(kebab));
        Assert.Equal(26, kebab.Bounds.Width);
        Assert.Equal(22, kebab.Bounds.Height);
        Assert.True(kebab.IsEnabled);
        Assert.Single(kebab.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        var kebabRight = kebab.TranslatePoint(new Avalonia.Point(kebab.Bounds.Width, 0), rows[0])!.Value.X;
        Assert.Equal(rows[0].Bounds.Width - 6, kebabRight, 0.5);
        Assert.Empty(window.GetLogicalDescendants().OfType<CheckBox>());

        // The open preset: --s3 with the amber edge and a bold --tx name; the amber dot when it has unsaved edits.
        var presenter = rows[1].GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        Assert.Same(UiTheme.Surface3, presenter.Background);
        Assert.Same(UiTheme.Accent, presenter.BorderBrush);
        var current = rows[1].GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "75 The Sound");
        Assert.Equal(Avalonia.Media.FontWeight.Bold, current.FontWeight);
        Assert.Same(UiTheme.Text, current.Foreground);
        var dot = rows[1].GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single(e => e.IsVisible);
        Assert.Equal(7, dot.Width);
        Assert.Same(UiTheme.Accent, dot.Fill);
        Assert.DoesNotContain(rows[0].GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>(), e => e.IsVisible);

        // A click on a row opens it (also across the two groups) and only that row stays current.
        var opened = new List<object>();
        panel.LocalOpened += opened.Add;
        var lists = window.GetVisualDescendants().OfType<ListBox>().ToList();
        Assert.Equal(2, lists.Count);
        lists[1].SelectedIndex = 1;
        window.UpdateLayout();
        Assert.Equal(["d2"], opened);
        Assert.Null(lists[0].SelectedItem);

        // Search filters by name; a group without matches disappears and the count follows.
        Named<TextBox>(window, "LibrarySearch").Text = "funk";
        window.UpdateLayout();
        Assert.Single(LocalRows(window));
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "LocalGroupFiles");
        Assert.Equal(["BORRADORES DE IA · 1"], Texts(Named<Border>(window, "LocalGroupDrafts")));
        Named<TextBox>(window, "LibrarySearch").Text = "zzz";
        window.UpdateLayout();
        Assert.Empty(LocalRows(window));
        Assert.Contains("Nada coincide con la búsqueda.", Texts(window.Content as Control ?? throw new InvalidOperationException()));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Select_mode_on_this_Mac_checks_rows_and_the_bottom_bar_sends_to_consecutive_slots_or_exports()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(null);
        var (panel, window) = Shown(host);
        var bytes = Bytes();
        panel.SetLocal(LocalSeed(), current: "f1");
        panel.LocalBytes = keys => keys.Select(_ => bytes).ToList();
        var exported = new List<object>();
        panel.LocalExport = keys => { exported.AddRange(keys); return Task.CompletedTask; };
        panel.ShowSource(pedal: false);
        window.UpdateLayout();
        var bar = Named<Border>(window, "LibraryPickBar");
        Assert.False(bar.IsVisible);

        var select = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LibrarySelect");
        select.IsChecked = true;
        window.UpdateLayout();
        var rows = LocalRows(window);
        var checks = rows.Select(r => r.GetVisualDescendants().OfType<CheckBox>().Single()).ToList();
        Assert.Equal(7, checks.Count);
        // input[type=checkbox]: 14x14 at 9 px from the left.
        var box = checks[0].GetVisualDescendants().OfType<Border>().First(b => b.Name == "NormalRectangle");
        Assert.Equal(14, box.Bounds.Width);
        Assert.Equal(14, box.Bounds.Height);
        Assert.Equal(9, box.TranslatePoint(default, rows[0])!.Value.X - 3, 0.5);

        // .selbar at the bottom: top border --line2 on --s2, "N seleccionados" + Listo, the two actions and the note.
        Assert.True(bar.IsVisible);
        Assert.Same(UiTheme.Surface2, bar.Background);
        Assert.Equal(new Avalonia.Thickness(0, 1, 0, 0), bar.BorderThickness);
        Assert.Equal(900, bar.TranslatePoint(new Avalonia.Point(0, bar.Bounds.Height), window)!.Value.Y, 0.5);
        var send = Named<Button>(window, "LibrarySelSend");
        var export = Named<Button>(window, "LibrarySelExport");
        var noteText = Named<TextBlock>(window, "LibrarySelNote");
        Assert.Equal("Enviar a slots consecutivos…", Texts(send).Single());
        Assert.Equal("Exportar…", Texts(export).Single());
        Assert.Equal(24, send.Bounds.Height);
        // One line with a 6 px gap when they fit (268 px with the app font); they wrap, never clip, with a wider font.
        Assert.IsType<WrapPanel>(send.Parent);
        Assert.Same(send.Parent, export.Parent);
        Assert.Equal(6, send.Margin.Right);
        Assert.True(export.Bounds.Right <= bar.Bounds.Width - 18, $"Exportar… stays inside the bar: {export.Bounds}");
        Assert.Contains("0 seleccionados", Texts(bar));
        Assert.False(send.IsEnabled);
        Assert.False(export.IsEnabled);

        checks[0].IsChecked = true;
        window.UpdateLayout();
        Assert.Contains("1 seleccionado", Texts(bar));
        checks[1].IsChecked = true;
        checks[4].IsChecked = true;
        window.UpdateLayout();
        Assert.Contains("3 seleccionados", Texts(bar));
        Assert.Contains("sel", rows[4].Classes);
        Assert.DoesNotContain("sel", rows[2].Classes);
        // Offline: exporting works, sending needs the pedal.
        Assert.False(send.IsEnabled);
        Assert.True(export.IsEnabled);
        Assert.Equal("Sin conexión: enviar a la GP-200 no está disponible.", noteText.Text);

        var pedal = new FakePedal();
        host.Pedal = pedal;
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.True(send.IsEnabled);
        Assert.Equal("Ocupan slots seguidos desde el que elijas.", noteText.Text);
        await panel.SendSelectedLocalAsync();
        Assert.Equal(["replace 10 x3"], pedal.Calls);
        await panel.ExportSelectedLocalAsync();
        Assert.Equal(["f1", "f2", "d1"], exported);

        // Listo leaves select mode.
        Named<Button>(window, "LibrarySelDone").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.False(select.IsChecked);
        Assert.False(bar.IsVisible);
        Assert.Empty(window.GetVisualDescendants().OfType<CheckBox>());
        window.Close();
    }

    [AvaloniaFact]
    public void Dates_of_the_list_on_this_Mac_read_hoy_ayer_or_day_and_month()
    {
        MacText.SetLanguage("es", persist: false);
        var today = new DateTime(2026, 1, 5, 12, 0, 0);
        Assert.Equal("hoy", LibraryPanel.DateLabel(new DateTime(2026, 1, 5, 0, 10, 0), today));
        Assert.Equal("ayer", LibraryPanel.DateLabel(new DateTime(2026, 1, 4, 23, 50, 0), today));
        Assert.Equal("28 dic", LibraryPanel.DateLabel(new DateTime(2025, 12, 28), today));
        Assert.Equal("", LibraryPanel.DateLabel(null, today));
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("today", LibraryPanel.DateLabel(today, today));
        Assert.Equal("28 Dec", LibraryPanel.DateLabel(new DateTime(2025, 12, 28), today));
        MacText.SetLanguage("es", persist: false);
    }

    [AvaloniaFact]
    public async Task L6_the_current_pedal_row_is_s3_with_an_amber_edge_and_a_bold_name()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        panel.CurrentSlot = 2;
        window.UpdateLayout();
        var row = Named<Border>(window, "Slot2");
        Assert.Same(UiTheme.Surface3, row.Background);
        Assert.Same(UiTheme.Accent, row.BorderBrush);
        Assert.Equal(new Avalonia.Thickness(3, 0, 0, 0), row.BorderThickness);
        Assert.Equal(26, row.Bounds.Height);
        var name = row.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == "Preset 2");
        Assert.Equal(Avalonia.Media.FontWeight.Bold, name.FontWeight);
        window.Close();
    }

    // ---------- odd/tasks/studio-custom-dropdowns.md S2/S4: every menu of the panel is a HeaderMenu ----------

    static string LabelOf(Button row) => string.Join(" ", row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));

    static void ClickButton(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static Button KebabOf(Control scope, string name) =>
        scope.GetLogicalDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "the action did not run");
    }

    static readonly string[] SlotMenuLabels =
        ["Renombrar", "Duplicar en…", "Mover a…", "Intercambiar con…", "Exportar .prst", "Eliminar (vaciar slot)", "Etiquetas…", "Copiar banco a…", "Mover banco a…", "Nivelar volumen…"];

    static int SeparatorBefore(HeaderMenu menu)
    {
        var stack = Assert.IsType<StackPanel>(menu.Frame.Child);
        return stack.Children.Select((c, i) => (c, i)).Single(x => x.c is Border { Name: "HeaderMenuSeparator" }).i;
    }

    [AvaloniaFact]
    public async Task The_slot_kebab_opens_a_HeaderMenu_with_the_slot_actions_in_order_and_an_action_fires()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var (panel, window) = Shown(new Host(pedal));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var kebab = KebabOf(Named<Border>(window, "Slot2"), "Acciones de 01-C");
        Assert.Null(kebab.Flyout);
        Assert.Null(panel.OpenMenu);

        ClickButton(kebab);

        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.True(menu.IsOpen);
        Assert.Same(kebab, menu.Anchor);
        Assert.Equal(SlotMenuLabels, menu.Rows.Select(LabelOf));
        Assert.All(menu.Items, i => Assert.True(i.Enabled));
        Assert.Equal(7, SeparatorBefore(menu)); // one rule between the slot actions and the bank ones
        // Clicking the kebab again closes it (the toggle of the other custom dropdowns).
        ClickButton(kebab);
        Assert.False(menu.IsOpen);
        Assert.Null(panel.OpenMenu);

        ClickButton(kebab);
        var again = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        ClickButton(again.Rows[5]); // Eliminar (vaciar slot)
        Assert.False(again.IsOpen);
        await Until(() => pedal.Calls.Count > 0);
        Assert.Equal(["clear 2"], pedal.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_disabled_item_of_the_slot_menu_stays_disabled_and_does_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var (panel, window) = Shown(new Host(pedal) { SupportsBankMove = false });
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        ClickButton(KebabOf(Named<Border>(window, "Slot2"), "Acciones de 01-C"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(SlotMenuLabels, menu.Rows.Select(LabelOf));
        Assert.False(menu.Rows[8].IsEnabled);
        Assert.False(menu.Items[8].Enabled);
        Assert.All(menu.Rows.Take(8), r => Assert.True(r.IsEnabled));
        ClickButton(menu.Rows[8]);
        await Task.Delay(50);
        Assert.True(menu.IsOpen); // a disabled row neither closes the menu nor runs
        Assert.Empty(pedal.Calls);
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_bank_kebab_opens_a_HeaderMenu_with_copy_and_move_and_copy_fires()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var (panel, window) = Shown(new Host(pedal));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        var kebab = KebabOf(Named<Control>(window, "Bank01"), "Acciones del banco 01");
        ClickButton(kebab);
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Same(kebab, menu.Anchor);
        Assert.Equal(["Copiar banco a…", "Mover banco a…", "Nivelar volumen…"], menu.Rows.Select(LabelOf));
        Assert.All(menu.Rows, r => Assert.True(r.IsEnabled));
        ClickButton(menu.Rows[0]);
        await Until(() => pedal.Calls.Count > 0);
        Assert.Equal(["copybank 0->8"], pedal.Calls);
        window.Close();
    }

    // ---------- odd/tasks/live-studio-ideas.md T2, S1: "Nivelar volumen…" in the bank menu ----------

    [AvaloniaFact]
    public async Task The_bank_menu_levels_the_volume_of_that_bank_through_the_host()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        // Bank 01 (slots 0-3): its menu, and the slot menu of a slot in it, carry the entry; both hand over the bank's FIRST slot.
        ClickButton(KebabOf(Named<Control>(window, "Bank01"), "Acciones del banco 01"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        var level = menu.Items.Single(i => i.Label == "Nivelar volumen…");
        Assert.True(level.Enabled);
        Assert.Equal("Iguala el volumen de los 4 presets del banco (escuchar, ajustar y escribir solo los cambios).", level.Tooltip);
        ClickButton(menu.Rows[2]);
        await Until(() => host.Leveled.Count == 1);
        Assert.Equal([0], host.Leveled);

        ClickButton(KebabOf(Named<Border>(window, "Slot2"), "Acciones de 01-C"));
        var slotMenu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        ClickButton(slotMenu.Rows[9]);
        await Until(() => host.Leveled.Count == 2);
        Assert.Equal([0, 0], host.Leveled);
        window.Close();
    }

    [AvaloniaFact]
    public void Offline_the_bank_kebab_is_disabled_so_the_leveler_cannot_be_opened()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(null);
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        window.UpdateLayout();

        Assert.All(window.GetLogicalDescendants().OfType<Button>().Where(b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Acciones del banco", StringComparison.Ordinal) == true), b => Assert.False(b.IsEnabled));
        Assert.Empty(host.Leveled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Bank_move_is_disabled_in_the_bank_menu_without_the_custom_profile()
    {
        MacText.SetLanguage("es", persist: false);
        var pedal = new FakePedal();
        var (panel, window) = Shown(new Host(pedal) { SupportsBankMove = false });
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        ClickButton(KebabOf(Named<Control>(window, "Bank01"), "Acciones del banco 01"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.True(menu.Rows[0].IsEnabled);
        Assert.False(menu.Rows[1].IsEnabled);
        ClickButton(menu.Rows[1]);
        Assert.Empty(pedal.Calls);
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Right_clicking_a_pedal_row_opens_the_slot_menu_at_the_pointer_and_a_rebuild_closes_it()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(new FakePedal()));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        Named<Border>(window, "Slot2").RaiseEvent(new ContextRequestedEventArgs());
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(Avalonia.Controls.PlacementMode.Pointer, menu.Popup.Placement);
        Assert.Equal(SlotMenuLabels, menu.Rows.Select(LabelOf));

        // The rows are rebuilt on every refresh: the menu of a row that no longer exists closes with it.
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.False(menu.IsOpen);
        Assert.Null(panel.OpenMenu);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_the_pedal_the_kebab_is_disabled_and_right_click_opens_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var slot = window.GetLogicalDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "Slot2");
        if (slot is not null)
        {
            Assert.False(KebabOf(slot, "Acciones de 01-C").IsEnabled);
            slot.RaiseEvent(new ContextRequestedEventArgs());
        }
        Assert.Null(panel.OpenMenu);
        window.Close();
    }

    [AvaloniaFact]
    public void The_kebab_of_a_row_on_this_Mac_opens_a_HeaderMenu_with_the_hosts_actions_and_right_click_does_too()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.SetLocal(LocalSeed(), current: "f2");
        var ran = new List<string>();
        panel.LocalMenu = _ => [("Renombrar", () => ran.Add("rename")), ("Eliminar", () => ran.Add("delete"))];
        panel.ShowSource(pedal: false);
        window.UpdateLayout();

        var rows = LocalRows(window);
        var kebab = KebabOf(rows[0], "Acciones de 75 Chocolate");
        ClickButton(kebab);
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Same(kebab, menu.Anchor);
        Assert.Equal(["Renombrar", "Eliminar"], menu.Rows.Select(LabelOf));
        ClickButton(menu.Rows[1]);
        Assert.Equal(["delete"], ran);
        Assert.False(menu.IsOpen);

        rows[0].RaiseEvent(new ContextRequestedEventArgs());
        var byRightClick = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(Avalonia.Controls.PlacementMode.Pointer, byRightClick.Popup.Placement);
        Assert.Equal(["Renombrar", "Eliminar"], byRightClick.Rows.Select(LabelOf));
        ClickButton(byRightClick.Rows[0]);
        Assert.Equal(["delete", "rename"], ran);
        window.Close();
    }

    [AvaloniaFact]
    public void A_row_on_this_Mac_without_host_actions_opens_no_menu()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        panel.SetLocal(LocalSeed(), current: "f2");
        panel.LocalMenu = _ => [];
        panel.ShowSource(pedal: false);
        window.UpdateLayout();
        var rows = LocalRows(window);
        ClickButton(KebabOf(rows[0], "Acciones de 75 Chocolate"));
        rows[0].RaiseEvent(new ContextRequestedEventArgs());
        Assert.Null(panel.OpenMenu);
        window.Close();
    }
}
