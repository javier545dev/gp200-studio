using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S6 / T6 and S5 / T5: the "Historial" rail area. Respaldos lists the full backups (app and
/// agent folders) and their 256 slots, previews a slot as a local document and restores it through the library's own guarded
/// write; Diario lists the agent journal and opens its before/after presets for an A/B in the editor. Everything reads a
/// temp folder through the injectable root (never the user's real folders) and nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class HistoryAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    static readonly List<string> Created = [];

    public void Dispose()
    {
        UiText.Language = original;
        lock (Created)
        {
            foreach (var folder in Created)
                try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Created.Clear();
        }
    }

    // Every other test that reaches the real history host (the rail areas, the shell) reads an empty folder, never ~/Documents.
    [ModuleInitializer]
    internal static void RedirectDefaultRoot() => HistoryStore.DefaultRoot = Directory.CreateTempSubdirectory("gp200-history-default-").FullName;

    // ---------- fixtures ----------

    static byte[] Template()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "tools", "data", "template.prst"))) return File.ReadAllBytes(Path.Combine(dir.FullName, "tools", "data", "template.prst"));
        throw new FileNotFoundException("tools/data/template.prst not found");
    }

    static byte[] Preset(string name)
    {
        var document = new PresetDocument(Template());
        document.SetGeneral(name, document.Volume, document.Tempo);
        return document.ToBytes();
    }

    static byte[] ClearedPreset() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst"));

    sealed class Disk
    {
        public string Root { get; } = Track(Directory.CreateTempSubdirectory("gp200-history-").FullName);
        public string Journal => Path.Combine(Root, "agente", "diario");

        static string Track(string folder) { lock (Created) Created.Add(folder); return folder; }

        /// <summary>A backup folder: <paramref name="relative"/> under the root with one "NNN pos.prst" per preset.</summary>
        public string Backup(string relative, params (int Slot, string Name)[] presets)
        {
            string folder = Path.Combine(Root, relative);
            Directory.CreateDirectory(folder);
            foreach (var (slot, name) in presets) File.WriteAllBytes(Path.Combine(folder, FullBackup.PresetFile(slot)), Preset(name));
            return folder;
        }

        /// <summary>A journal entry folder as the gateway writes it (entrada.json with PascalCase fields).</summary>
        public string Entry(int sequence, string kind, string position, string created, string? tool = null, string status = "aplicado",
            string? approval = "aprobado en el diálogo", string beforeName = "Antes", string newName = "Nuevo", string[]? changes = null,
            byte[]? before = null, byte[]? incoming = null, byte[]? after = null, string? error = null, int slot = 0)
        {
            string folder = Path.Combine(Journal, $"{sequence:D6}-{DateTime.Parse(created).ToUniversalTime():yyyyMMdd-HHmmss}-{kind}-{position}");
            Directory.CreateDirectory(folder);
            var json = new Dictionary<string, object?>
            {
                ["Id"] = Path.GetFileName(folder), ["Kind"] = kind, ["Slot"] = slot, ["Position"] = position, ["BeforeName"] = beforeName, ["NewName"] = newName,
                ["Source"] = tool ?? kind, ["Status"] = status, ["Created"] = created, ["Finished"] = created, ["Error"] = error, ["UndoOf"] = null, ["Undone"] = false,
                ["Tool"] = tool, ["Changes"] = changes, ["Target"] = null, ["NoUndo"] = null, ["Slots"] = null, ["Approval"] = approval,
            };
            File.WriteAllText(Path.Combine(folder, "entrada.json"), JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            if (before is not null) File.WriteAllBytes(Path.Combine(folder, "antes.prst"), before);
            if (incoming is not null) File.WriteAllBytes(Path.Combine(folder, "nuevo.prst"), incoming);
            if (after is not null) File.WriteAllBytes(Path.Combine(folder, "despues.prst"), after);
            return folder;
        }
    }

    // ---------- listing and sorting (S6) ----------

    [Fact]
    public void Backups_of_the_app_and_the_agent_are_listed_newest_first_with_their_preset_count()
    {
        var disk = new Disk();
        disk.Backup("2026-12-29 23-14-20", (0, "A"), (1, "B"), (2, "C"));
        disk.Backup("antes de actualizar/2026-12-29 22-29-23", (0, "A"));
        disk.Backup("agente/2026-12-30 14-07-55", (0, "A"), (1, "B"));
        disk.Backup("2026-12-30 00-31-01", (255, "Last"));
        // Not full backups: wrong folder names, a dated folder without presets, files, the journal and a lone export folder.
        disk.Backup("agente/check-01A", (0, "X"));
        disk.Backup("hwcheck-2026-12-30", (0, "X"));
        Directory.CreateDirectory(Path.Combine(disk.Root, "2026-12-31 10-00-00"));
        File.WriteAllText(Path.Combine(disk.Root, "2026-12-31 11-00-00"), "not a folder");
        Directory.CreateDirectory(disk.Journal);

        var backups = new HistoryStore(disk.Root).Backups();

        Assert.Equal(["2026-12-30 14-07-55", "2026-12-30 00-31-01", "2026-12-29 23-14-20", "2026-12-29 22-29-23"], backups.Select(b => b.Name));
        Assert.Equal([BackupOrigin.Agent, BackupOrigin.App, BackupOrigin.App, BackupOrigin.BeforeFirmware], backups.Select(b => b.Origin));
        Assert.Equal([2, 1, 3, 1], backups.Select(b => b.Presets));
        Assert.Equal(new DateTime(2026, 12, 30, 14, 7, 55), backups[0].When);
        Assert.Equal(Path.Combine(disk.Root, "agente", "2026-12-30 14-07-55"), backups[0].Folder);
    }

    [Fact]
    public void A_missing_root_lists_nothing()
    {
        var store = new HistoryStore(Path.Combine(Directory.CreateTempSubdirectory("gp200-history-none-").FullName, "nope"));
        Assert.Empty(store.Backups());
        Assert.Empty(store.Journal());
    }

    [Fact]
    public void Slot_names_are_read_from_the_prst_files_of_the_backup()
    {
        var disk = new Disk();
        string folder = disk.Backup("2026-12-30 14-07-55", (0, "75 Chocolate"), (5, "Somebody Else"), (255, "Last One"));
        File.WriteAllBytes(Path.Combine(folder, FullBackup.PresetFile(7)), [1, 2, 3]);             // damaged file
        File.WriteAllBytes(Path.Combine(folder, FullBackup.PresetFile(9)), ClearedPreset());        // a cleared slot
        File.WriteAllText(Path.Combine(folder, "manifest.json"), "{}");                              // other files are ignored
        var store = new HistoryStore(disk.Root);
        var backup = Assert.Single(store.Backups());

        var slots = store.Slots(backup);

        Assert.Equal(256, slots.Count);
        Assert.Equal(Enumerable.Range(0, 256), slots.Select(s => s.Slot));
        Assert.Equal("01-A", slots[0].Position);
        Assert.Equal("02-B", slots[5].Position);
        Assert.Equal("64-D", slots[255].Position);
        Assert.Equal(("75 Chocolate", SlotState.Preset), (slots[0].Name, slots[0].State));
        Assert.Equal(("Somebody Else", SlotState.Preset), (slots[5].Name, slots[5].State));
        Assert.Equal("Last One", slots[255].Name);
        Assert.Equal(SlotState.Unreadable, slots[7].State);
        Assert.Equal(SlotState.Empty, slots[9].State);
        Assert.Equal(SlotState.Missing, slots[1].State);
        Assert.Null(slots[1].File);
        Assert.Equal(Path.Combine(folder, FullBackup.PresetFile(5)), slots[5].File);
        Assert.Equal(Preset("Somebody Else"), File.ReadAllBytes(slots[5].File!));
    }

    // ---------- journal parsing (S5) ----------

    [Fact]
    public void Journal_entries_are_parsed_from_entrada_json_newest_first_by_sequence()
    {
        var disk = new Disk();
        byte[] before = Preset("Old"), incoming = Preset("Sent"), after = Preset("Read back");
        disk.Entry(1, "write", "01-A", "2026-12-30T09:08:17-05:00", tool: "edit_preset", beforeName: "Old", newName: "Sent", before: before, incoming: incoming, after: after,
            changes: ["AMP Gain 40 → 55", "DLY Mix 8 → 25"], approval: "aprobado por permiso", slot: 0);
        // The clock went back (daylight saving): the sequence number still orders the entries.
        disk.Entry(3, "write", "04-B", "2026-12-30T08:00:00-05:00", tool: "write_scene", status: "fallo", error: "no se pudo leer", approval: null, slot: 13);
        disk.Entry(2, "undo", "01-A", "2026-12-30T09:30:00-05:00", tool: null, status: "cancelado", approval: "aprobado en el diálogo");
        Directory.CreateDirectory(Path.Combine(disk.Journal, "000004-20261230-100000-write-02-A"));       // no entrada.json
        string broken = Path.Combine(disk.Journal, "000005-20261230-100000-write-02-B");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "entrada.json"), "{ not json");

        var journal = new HistoryStore(disk.Root).Journal();

        Assert.Equal([3, 2, 1], journal.Select(e => e.Sequence));
        var first = journal[2];
        Assert.Equal("edit_preset", first.Tool);
        Assert.Equal(0, first.Slot);
        Assert.Equal("01-A", first.Position);
        Assert.Equal("aplicado", first.Status);
        Assert.Equal("aprobado por permiso", first.Approval);
        Assert.Equal("Old", first.BeforeName);
        Assert.Equal("Sent", first.NewName);
        Assert.Equal(["AMP Gain 40 → 55", "DLY Mix 8 → 25"], first.Changes);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 8, 17, TimeSpan.FromHours(-5)).LocalDateTime, first.When);
        Assert.Equal(Path.Combine(disk.Journal, first.Folder, "antes.prst"), first.BeforeFile);
        Assert.Equal(Path.Combine(disk.Journal, first.Folder, "despues.prst"), first.AfterFile);
        // An undo has no Tool: the kind names it. Empty approval, missing files and missing changes read as null / empty.
        Assert.Equal("undo", journal[1].Tool);
        var failed = journal[0];
        Assert.Equal(("write_scene", "fallo", "no se pudo leer", 13), (failed.Tool, failed.Status, failed.Error, failed.Slot));
        Assert.Null(failed.Approval);
        Assert.Empty(failed.Changes);
        Assert.Null(failed.BeforeFile);
        Assert.Null(failed.AfterFile);
    }

    [Fact]
    public void The_after_side_of_an_entry_is_the_readback_or_else_the_preset_that_was_sent()
    {
        var disk = new Disk();
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "write_preset", before: Preset("A"), incoming: Preset("B"));
        var entry = Assert.Single(new HistoryStore(disk.Root).Journal());
        Assert.Equal(Path.Combine(disk.Journal, entry.Folder, "nuevo.prst"), entry.AfterFile);
    }

    // ---------- the view: Respaldos ----------

    sealed class FakeHost(string root) : IHistoryHost
    {
        public string Root { get; } = root;
        public List<(byte[] Bytes, string Name)> Opened { get; } = [];
        public List<(byte[] A, byte[] B, string Name)> Compared { get; } = [];
        public List<(int Slot, byte[] Bytes)> Restores { get; } = [];
        public void OpenPreset(byte[] bytes, string name) => Opened.Add((bytes, name));
        public void OpenComparison(byte[] before, byte[] after, string name) => Compared.Add((before, after, name));
        public Task RestoreAsync(int slot, byte[] bytes) { Restores.Add((slot, bytes)); return Task.CompletedTask; }
    }

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static HistoryAreaView Show(IHistoryHost host, EditorWindow window)
    {
        var view = new HistoryAreaView(host);
        window.AreaFactoryForTest = key => key == HistoryAreaView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(HistoryAreaView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string[] Texts(object? item) =>
        item is Visual visual ? [.. visual.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")] : [];

    static string Joined(object? item) => string.Join(" | ", Texts(item));

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static void Select(EditorWindow window, Visual root, string list, int index)
    {
        Named<ListBox>(root, list).SelectedIndex = index;
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void The_Respaldos_tab_lists_backups_newest_first_and_shows_the_slots_of_the_selected_one()
    {
        var disk = new Disk();
        disk.Backup("2026-12-29 23-14-20", (0, "Old Chocolate"));
        disk.Backup("agente/2026-12-30 14-07-55", (0, "75 Chocolate"), (1, "75 The Sound"));
        var window = Open();
        var view = Show(new FakeHost(disk.Root), window);

        var tabs = Named<ListBox>(view, "HistoryTabs");
        Assert.Equal(["Respaldos", "Diario"], tabs.Items.OfType<string>());
        Assert.Equal(0, tabs.SelectedIndex);
        var list = Named<ListBox>(view, "BackupList");
        Assert.Equal(2, list.Items.Count);
        Assert.Contains("2026-12-30 14:07:55", Joined(list.Items[0]));
        Assert.Contains("2 presets", Joined(list.Items[0]));
        Assert.Contains("agente", Joined(list.Items[0]));
        Assert.Contains("2026-12-29 23:14:20", Joined(list.Items[1]));
        Assert.Contains("1 preset", Joined(list.Items[1]));
        Assert.False(Named<Button>(view, "SlotOpen").IsEnabled);
        Assert.False(Named<Button>(view, "SlotRestore").IsEnabled);

        Select(window, view, "BackupList", 0);

        var slots = Named<ListBox>(view, "SlotList");
        Assert.Equal(256, slots.Items.Count);
        Assert.Contains("01-A", Joined(slots.Items[0]));
        Assert.Contains("75 Chocolate", Joined(slots.Items[0]));
        Assert.Contains("75 The Sound", Joined(slots.Items[1]));
        Assert.Contains("02-A", Joined(slots.Items[4]));
        Assert.Contains("sin archivo", Joined(slots.Items[4]));
        window.Close();
    }

    [AvaloniaFact]
    public void A_selected_slot_opens_as_a_local_document_without_writing_and_an_absent_slot_cannot()
    {
        var disk = new Disk();
        disk.Backup("2026-12-30 14-07-55", (0, "75 Chocolate"), (5, "Somebody Else"));
        var window = Open();
        var host = new FakeHost(disk.Root);
        var view = Show(host, window);
        Select(window, view, "BackupList", 0);

        Select(window, view, "SlotList", 5);
        Click(Named<Button>(view, "SlotOpen"));

        var (bytes, name) = Assert.Single(host.Opened);
        Assert.Equal(Preset("Somebody Else"), bytes);
        Assert.Contains("Somebody Else", name);
        Assert.Contains("02-B", name);
        Assert.EndsWith(".prst", name);
        Assert.Empty(host.Restores);

        Select(window, view, "SlotList", 1); // no file for 01-B
        Assert.False(Named<Button>(view, "SlotOpen").IsEnabled);
        Assert.False(Named<Button>(view, "SlotRestore").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Restore_hands_the_slot_and_its_bytes_to_the_host_and_never_for_an_unreadable_file()
    {
        var disk = new Disk();
        string folder = disk.Backup("2026-12-30 14-07-55", (0, "75 Chocolate"), (5, "Somebody Else"));
        File.WriteAllBytes(Path.Combine(folder, FullBackup.PresetFile(7)), [9, 9, 9]);
        var window = Open();
        var host = new FakeHost(disk.Root);
        var view = Show(host, window);
        Select(window, view, "BackupList", 0);

        Select(window, view, "SlotList", 5);
        Assert.True(Named<Button>(view, "SlotRestore").IsEnabled);
        Click(Named<Button>(view, "SlotRestore"));

        var (slot, bytes) = Assert.Single(host.Restores);
        Assert.Equal(5, slot);
        Assert.Equal(Preset("Somebody Else"), bytes);

        Select(window, view, "SlotList", 7);
        Assert.False(Named<Button>(view, "SlotRestore").IsEnabled);
        Assert.False(Named<Button>(view, "SlotOpen").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Reload_rereads_the_folders()
    {
        var disk = new Disk();
        var window = Open();
        var view = Show(new FakeHost(disk.Root), window);
        Assert.Empty(Named<ListBox>(view, "BackupList").Items);

        disk.Backup("2026-12-30 14-07-55", (0, "New"));
        Click(Named<Button>(view, "HistoryReload"));

        Assert.Single(Named<ListBox>(view, "BackupList").Items);
        window.Close();
    }

    // ---------- the restore goes through the library's guarded write ----------

    sealed class FakePedal : IPedalBank
    {
        public List<string> Calls { get; } = [];
        public List<(int First, IReadOnlyList<byte[]> Presets)> Replaced { get; } = [];
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() => Task.FromResult<IReadOnlyList<PedalSlot>>(Enumerable.Range(0, 256).Select(i => new PedalSlot(i, "", true)).ToList());
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(Preset("x"));
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(true);
        public Task RenameAsync(int slot, string name) { Calls.Add("rename"); return Task.CompletedTask; }
        public Task CopyAsync(int source, int destination, bool move) { Calls.Add("copy"); return Task.CompletedTask; }
        public Task SwapAsync(int first, int second) { Calls.Add("swap"); return Task.CompletedTask; }
        public Task ClearAsync(int slot) { Calls.Add("clear"); return Task.CompletedTask; }
        public Task CopyBankAsync(int source, int destination, bool move) { Calls.Add("copybank"); return Task.CompletedTask; }
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) { Calls.Add($"replace {first} x{presets.Count}"); Replaced.Add((first, presets)); return Task.CompletedTask; }
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, "", true));
    }

    /// <summary>The library host the window implements, with the same one-shot slot answer the restore relies on.</summary>
    sealed class LibraryHost(IPedalBank? pedal, HistorySlotAnswer answer) : ILibraryHost
    {
        public bool ConfirmAnswer { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public int SlotDialogs { get; private set; }
        public string? Announced { get; private set; }
        public int AfterWrites { get; private set; }
        public IPedalBank? Pedal { get; } = pedal;
        public string BackupRoot { get; } = Directory.CreateTempSubdirectory("gp200-history-lib-").FullName;
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public Task AfterPedalWriteAsync() { AfterWrites++; return Task.CompletedTask; }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<int?> AskSlotAsync(string title)
        {
            if (answer.Take() is int slot) return Task.FromResult<int?>(slot);
            SlotDialogs++;
            return Task.FromResult<int?>(99);
        }
        public void Announce(string message) => Announced = message;
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }

    [AvaloniaFact]
    public async Task Restore_writes_one_preset_to_its_own_slot_through_the_library_after_confirmation()
    {
        MacText.SetLanguage("es", persist: false);
        var answer = new HistorySlotAnswer();
        var pedal = new FakePedal();
        var host = new LibraryHost(pedal, answer);
        var panel = new LibraryPanel(host);
        byte[] bytes = Preset("Somebody Else");

        await HistoryRestore.RunAsync(panel, answer, 5, bytes);

        var (first, presets) = Assert.Single(pedal.Replaced);
        Assert.Equal(5, first);
        Assert.Equal(bytes, Assert.Single(presets));
        Assert.Equal(["replace 5 x1"], pedal.Calls);
        // One confirmation, naming the position and the automatic backup folder (the library's own rules); no slot dialog.
        var confirmation = Assert.Single(host.Confirmations);
        Assert.Contains("02-B", confirmation);
        Assert.Contains("/tmp/auto-backups", confirmation);
        Assert.Equal(0, host.SlotDialogs);
        Assert.Equal(1, host.AfterWrites);
        Assert.Null(answer.Take()); // the one-shot answer was used up
    }

    [AvaloniaFact]
    public async Task Restore_writes_nothing_without_confirmation_or_without_a_pedal()
    {
        MacText.SetLanguage("es", persist: false);
        var answer = new HistorySlotAnswer();
        var pedal = new FakePedal();
        var declined = new LibraryHost(pedal, answer) { ConfirmAnswer = false };

        await HistoryRestore.RunAsync(new LibraryPanel(declined), answer, 5, Preset("x"));

        Assert.Empty(pedal.Calls);
        Assert.Single(declined.Confirmations);
        Assert.Equal(0, declined.AfterWrites);
        Assert.Null(answer.Take()); // not left behind for the next slot question

        var offline = new LibraryHost(null, answer);
        await HistoryRestore.RunAsync(new LibraryPanel(offline), answer, 5, Preset("x"));

        Assert.Empty(offline.Confirmations);
        Assert.Contains("Conecta la GP-200", offline.Announced);
        Assert.Null(answer.Take());
    }

    [AvaloniaFact]
    public async Task The_window_restore_without_a_pedal_changes_nothing_and_says_why()
    {
        var window = Open();
        await window.RestoreHistorySlotAsync(5, Preset("x"));
        Assert.Contains("Conecta la GP-200", window.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_answers_the_library_slot_question_only_while_a_restore_is_offered()
    {
        var window = Open();
        var library = (ILibraryHost)window;
        using (window.HistorySlotAnswerForTest.Offer(12))
            Assert.Equal(12, await library.AskSlotAsync("Enviar a la GP-200 desde…"));
        Assert.Null(window.HistorySlotAnswerForTest.Take());
        window.Close();
    }

    // ---------- the view: Diario ----------

    [AvaloniaFact]
    public void The_Diario_tab_lists_entries_newest_first_with_tool_slot_time_status_and_approval()
    {
        var disk = new Disk();
        disk.Entry(1, "write", "01-A", "2026-12-30T09:08:17-05:00", tool: "edit_preset", before: Preset("Old"), after: Preset("New"), changes: ["AMP Gain 40 → 55"]);
        disk.Entry(2, "write", "04-B", "2026-12-30T14:07:59-05:00", tool: "create_scenes", status: "cancelado", approval: "aprobado por permiso");
        var window = Open();
        var view = Show(new FakeHost(disk.Root), window);

        Select(window, view, "HistoryTabs", 1);

        var list = Named<ListBox>(view, "JournalList");
        Assert.Equal(2, list.Items.Count);
        string first = Joined(list.Items[0]), second = Joined(list.Items[1]);
        Assert.Contains("create_scenes", first);
        Assert.Contains("04-B", first);
        Assert.Contains("cancelado", first);
        Assert.Contains("aprobado por permiso", first);
        Assert.Contains(new DateTimeOffset(2026, 12, 30, 14, 7, 59, TimeSpan.FromHours(-5)).LocalDateTime.ToString("yyyy-MM-dd HH:mm"), first);
        Assert.Contains("edit_preset", second);
        Assert.Contains("aplicado", second);
        Assert.Contains("aprobado en el diálogo", second);
        window.Close();
    }

    [AvaloniaFact]
    public void Selecting_an_entry_shows_its_change_lines_and_its_details()
    {
        var disk = new Disk();
        disk.Entry(1, "write", "01-A", "2026-12-30T09:08:17-05:00", tool: "edit_preset", beforeName: "Old", newName: "New", before: Preset("Old"), after: Preset("New"),
            changes: ["AMP Gain 40 → 55", "DLY Mix 8 → 25"]);
        disk.Entry(2, "write", "02-A", "2026-12-30T10:00:00-05:00", tool: "set_setting");
        var window = Open();
        var view = Show(new FakeHost(disk.Root), window);
        Select(window, view, "HistoryTabs", 1);
        Assert.False(Named<Button>(view, "JournalCompare").IsEnabled);

        Select(window, view, "JournalList", 1);

        Assert.Equal(["AMP Gain 40 → 55", "DLY Mix 8 → 25"], Texts(Named<StackPanel>(view, "JournalChanges")));
        string detail = Joined(Named<Control>(view, "JournalDetail"));
        Assert.Contains("edit_preset", detail);
        Assert.Contains("Old", detail);
        Assert.Contains("New", detail);

        Select(window, view, "JournalList", 0); // no changes recorded
        Assert.Equal(["Sin cambios registrados."], Texts(Named<StackPanel>(view, "JournalChanges")));
        window.Close();
    }

    [AvaloniaFact]
    public void Compare_opens_the_before_and_after_presets_and_only_when_the_entry_has_both()
    {
        var disk = new Disk();
        byte[] before = Preset("Old"), after = Preset("New"), sent = Preset("Sent");
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "edit_preset", before: before, incoming: sent, after: after);
        disk.Entry(2, "write", "01-B", "2026-12-30T09:10:00-05:00", tool: "write_preset", before: before, incoming: sent);   // never read back
        disk.Entry(3, "write", "01-C", "2026-12-30T09:20:00-05:00", tool: "set_setting");                                  // no preset files
        var window = Open();
        var host = new FakeHost(disk.Root);
        var view = Show(host, window);
        Select(window, view, "HistoryTabs", 1);

        Select(window, view, "JournalList", 0);
        Assert.False(Named<Button>(view, "JournalCompare").IsEnabled);
        Assert.False(Named<Button>(view, "JournalOpenBefore").IsEnabled);

        Select(window, view, "JournalList", 2);
        Assert.True(Named<Button>(view, "JournalCompare").IsEnabled);
        Click(Named<Button>(view, "JournalCompare"));
        var (a, b, name) = Assert.Single(host.Compared);
        Assert.Equal(before, a);
        Assert.Equal(after, b);
        Assert.Contains("01-A", name);

        host.Compared.Clear();
        Select(window, view, "JournalList", 1); // falls back to nuevo.prst
        Click(Named<Button>(view, "JournalCompare"));
        Assert.Equal(sent, Assert.Single(host.Compared).B);
        Assert.Empty(host.Restores);
        Assert.Empty(host.Opened);
        window.Close();
    }

    [AvaloniaFact]
    public void Open_before_hands_the_old_preset_to_the_host_as_a_local_document()
    {
        var disk = new Disk();
        byte[] before = Preset("Old");
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "edit_preset", before: before, after: Preset("New"));
        var window = Open();
        var host = new FakeHost(disk.Root);
        var view = Show(host, window);
        Select(window, view, "HistoryTabs", 1);
        Select(window, view, "JournalList", 0);

        Click(Named<Button>(view, "JournalOpenBefore"));

        var (bytes, name) = Assert.Single(host.Opened);
        Assert.Equal(before, bytes);
        Assert.Contains("01-A", name);
        Assert.EndsWith(".prst", name);
        Assert.Empty(host.Compared);
        window.Close();
    }

    // ---------- the editor side: previews and the A/B switch ----------

    static Button AbButton(EditorWindow window, string side) => Named<Button>(window, "AbSwitch" + side);

    static bool AbSwitchShown(EditorWindow window) => Named<StackPanel>(window, "AbSwitch").IsVisible;

    [AvaloniaFact]
    public void The_real_host_opens_a_preview_as_a_local_document_and_returns_to_the_editor()
    {
        var disk = new Disk();
        disk.Backup("2026-12-30 14-07-55", (5, "Somebody Else"));
        var window = Open();
        window.HistoryRootForTest = disk.Root;
        Assert.True(window.NavigateAsync(HistoryAreaView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        var view = Assert.IsType<HistoryAreaView>(window.ActiveArea);
        Select(window, view, "BackupList", 0);
        Select(window, view, "SlotList", 5);
        int before = window.EntryCountForTest;

        Click(Named<Button>(view, "SlotOpen"));
        window.UpdateLayout();

        Assert.Null(window.ActiveArea);
        Assert.Equal(before + 1, window.EntryCountForTest);
        Assert.Equal("Somebody Else", window.CurrentDocument!.Name);
        Assert.Equal(Preset("Somebody Else"), window.ExportCurrentBytes());
        Assert.False(AbSwitchShown(window)); // a preview is not a comparison
        window.Close();
    }

    [AvaloniaFact]
    public void Compare_through_the_real_host_shows_A_and_the_switch_flips_between_before_and_after()
    {
        var disk = new Disk();
        byte[] before = Preset("Old Sound"), after = Preset("New Sound");
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "edit_preset", before: before, after: after);
        var window = Open();
        window.HistoryRootForTest = disk.Root;
        Assert.True(window.NavigateAsync(HistoryAreaView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        var view = Assert.IsType<HistoryAreaView>(window.ActiveArea);
        Select(window, view, "HistoryTabs", 1);
        Select(window, view, "JournalList", 0);
        Assert.False(AbSwitchShown(window));

        Click(Named<Button>(view, "JournalCompare"));
        window.UpdateLayout();

        Assert.Null(window.ActiveArea);
        Assert.Equal("Old Sound", window.CurrentDocument!.Name);
        Assert.True(AbSwitchShown(window));
        Assert.Equal(["A · antes", "B · después"], new[] { Texts(AbButton(window, "A"))[0], Texts(AbButton(window, "B"))[0] });

        Click(AbButton(window, "B"));
        window.UpdateLayout();
        Assert.Equal("New Sound", window.CurrentDocument!.Name);
        Assert.Equal(after, window.ExportCurrentBytes());
        Assert.True(AbButton(window, "B").Classes.Contains("ab-on"));
        Assert.False(AbButton(window, "A").Classes.Contains("ab-on"));

        Click(AbButton(window, "A"));
        window.UpdateLayout();
        Assert.Equal("Old Sound", window.CurrentDocument!.Name);
        Assert.Equal(before, window.ExportCurrentBytes());
        Assert.True(AbButton(window, "A").Classes.Contains("ab-on"));
        // Both sides stay unmodified: nothing to save, nothing was written anywhere.
        Assert.False(window.CurrentDocumentDirtyForTest);

        // Opening any other preset ends the comparison: the switch goes away.
        window.AddImportedBytes(Preset("Other"), "other.prst");
        window.RenderDocumentForTests();
        Assert.False(AbSwitchShown(window));
        window.Close();
    }

    // ---------- ES / EN ----------

    [AvaloniaFact]
    public void The_area_reads_in_english_after_the_switch()
    {
        var disk = new Disk();
        disk.Backup("agente/2026-12-30 14-07-55", (0, "75 Chocolate"));
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "edit_preset", before: Preset("Old"), after: Preset("New"), changes: ["AMP Gain 40 → 55"]);
        var window = Open("en");
        var view = Show(new FakeHost(disk.Root), window);

        Assert.Equal(["Backups", "Journal"], Named<ListBox>(view, "HistoryTabs").Items.OfType<string>());
        Assert.Equal("History", Named<TextBlock>(view, "AreaTitle").Text);
        Assert.Contains("1 preset", Joined(Named<ListBox>(view, "BackupList").Items[0]));
        Select(window, view, "BackupList", 0);
        Assert.Equal("Open in editor", Texts(Named<Button>(view, "SlotOpen"))[0]);
        Assert.Equal("Restore on the GP-200", Texts(Named<Button>(view, "SlotRestore"))[0]);
        Assert.Contains("no file", Joined(Named<ListBox>(view, "SlotList").Items[1]));

        Select(window, view, "HistoryTabs", 1);
        string row = Joined(Named<ListBox>(view, "JournalList").Items[0]);
        Assert.Contains("applied", row);
        Assert.Contains("approved in the dialog", row);
        Select(window, view, "JournalList", 0);
        Assert.Equal("Compare A/B", Texts(Named<Button>(view, "JournalCompare"))[0]);
        Assert.Equal("Open before in the editor", Texts(Named<Button>(view, "JournalOpenBefore"))[0]);
        window.Close();

        // The Spanish originals.
        var spanish = Open("es");
        var again = Show(new FakeHost(disk.Root), spanish);
        Assert.Equal("Historial", Named<TextBlock>(again, "AreaTitle").Text);
        Select(spanish, again, "HistoryTabs", 1);
        Select(spanish, again, "JournalList", 0);
        Assert.Equal("Comparar A/B", Texts(Named<Button>(again, "JournalCompare"))[0]);
        Assert.Equal("Abrir antes en el editor", Texts(Named<Button>(again, "JournalOpenBefore"))[0]);
        spanish.Close();
    }

    [AvaloniaFact]
    public void The_AB_switch_labels_follow_the_language()
    {
        var disk = new Disk();
        disk.Entry(1, "write", "01-A", "2026-12-30T09:00:00-05:00", tool: "edit_preset", before: Preset("Old"), after: Preset("New"));
        var window = Open();
        window.OpenHistoryComparison(Preset("Old"), Preset("New"), "01-A");
        window.UpdateLayout();
        Assert.Equal("A · antes", Texts(AbButton(window, "A"))[0]);

        window.SwitchLanguageForTest();
        window.UpdateLayout();

        Assert.Equal("A · before", Texts(AbButton(window, "A"))[0]);
        Assert.Equal("B · after", Texts(AbButton(window, "B"))[0]);
        Assert.True(AbSwitchShown(window));
        window.Close();
    }
}
