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

    // ---------- Fable review section 4 (odd/tasks/fable-review-main.md L1-L10, checklist 13) ----------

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

        // L2: .btn.sm.ico, 24 high with a 14 px icon and the label centred.
        var backup = Named<Button>(window, "LibraryBackup");
        Assert.Contains("ui", backup.Classes);
        Assert.Equal(24, backup.Bounds.Height);
        Assert.Equal(24, backup.MinHeight);
        Assert.Equal(14, backup.GetLogicalDescendants().OfType<Viewbox>().Single().Width);
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, backup.HorizontalContentAlignment);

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

    public sealed record LocalItem(string DisplayLabel);

    [AvaloniaFact]
    public void L5_L6_the_list_on_this_Mac_uses_the_row_template_and_the_current_row_style()
    {
        MacText.SetLanguage("es", persist: false);
        var (panel, window) = Shown(new Host(null));
        var items = new[] { new LocalItem("01-A   Clean"), new LocalItem("01-B   Lead  •"), new LocalItem("01-C   Crunch") };
        var list = new ListBox { ItemsSource = items, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LocalItem.DisplayLabel)), Margin = new Avalonia.Thickness(6, 0, 6, 8) };
        panel.SetLocalView(list);
        panel.ShowSource(pedal: false);
        list.SelectedIndex = 1;
        window.UpdateLayout();

        // No outer margin; rows 26 px with a 3 px left edge.
        Assert.Equal(0, list.Margin.Left);
        Assert.Equal(0, list.Margin.Right);
        var rows = list.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(26, r.Bounds.Height));
        Assert.All(rows, r => Assert.Equal(new Avalonia.Thickness(3, 0, 0, 0), r.BorderThickness));
        Assert.Equal(rows[0].Bounds.Width, list.Bounds.Width, 0);

        // Slot 11 px --tx3, 30 wide; name 12.5 --tx2 with ellipsis.
        var texts = rows[0].GetVisualDescendants().OfType<TextBlock>().ToList();
        var slot = texts.Single(t => t.Text == "01-A");
        Assert.Equal(11, slot.FontSize);
        Assert.Same(UiTheme.Text3, slot.Foreground);
        Assert.Equal(new GridLength(30), ((Grid)slot.Parent!).ColumnDefinitions[0].Width);
        Assert.Equal(9, slot.Margin.Left);
        var name = texts.Single(t => t.Text == "Clean");
        Assert.Equal(12.5, name.FontSize);
        Assert.Same(UiTheme.Text2, name.Foreground);
        Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, name.TextTrimming);

        // L6: the current row is --s3 with a 3 px amber edge and a bold --tx name; unsaved shows the amber dot.
        var presenter = rows[1].GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        Assert.Same(UiTheme.Surface3, presenter.Background);
        Assert.Same(UiTheme.Accent, presenter.BorderBrush);
        var current = rows[1].GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Lead");
        Assert.Equal(Avalonia.Media.FontWeight.Bold, current.FontWeight);
        Assert.Same(UiTheme.Text, current.Foreground);
        var dot = rows[1].GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single(e => e.IsVisible);
        Assert.Equal(7, dot.Width);
        Assert.Same(UiTheme.Accent, dot.Fill);
        Assert.DoesNotContain(rows[0].GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>(), e => e.IsVisible);
        window.Close();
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
}
