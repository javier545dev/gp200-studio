using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T6, S7: tags in the library panel: chips on rows, "Etiquetas…" in the row menu, the filter next to the search.</summary>
[Collection("UiLanguage")]
public sealed class TagPanelTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-tags-panel-").FullName;
    string IndexPath => Path.Combine(folder, "tags.json");
    public void Dispose()
    {
        MacText.SetLanguage("es", persist: false);
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    sealed class Pedal : IPedalBank
    {
        public string[] Names { get; } = Enumerable.Range(0, 256).Select(i => i < 6 ? $"Preset {i}" : "").ToArray();
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() => Task.FromResult<IReadOnlyList<PedalSlot>>(Names.Select((n, i) => new PedalSlot(i, n, n.Length == 0)).ToList());
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(Array.Empty<byte>());
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(Names[slot].Length == 0);
        public Task RenameAsync(int slot, string name) { Names[slot] = name; return Task.CompletedTask; }
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) { Names[slot] = ""; return Task.CompletedTask; }
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Task.CompletedTask;
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, Names[slot], Names[slot].Length == 0));
    }

    sealed class Host(IPedalBank? pedal, TagStore tags) : ILibraryHost
    {
        public IPedalBank? Pedal { get; set; } = pedal;
        public TagStore Tags { get; } = tags;
        public string BackupRoot => "/tmp/gp200-tag-tests";
        public string AutomaticBackupFolder => "/tmp/gp200-tag-tests/auto";
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public string? Announced { get; private set; }
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(null);
        public void Announce(string message) => Announced = message;
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }

    async Task<(LibraryPanel Panel, Window Window, Host Host, Pedal Pedal, TagStore Store)> Open(bool connected = true, TagStore? store = null)
    {
        MacText.SetLanguage("es", persist: false);
        store ??= new TagStore(IndexPath);
        var pedal = new Pedal();
        var host = new Host(connected ? pedal : null, store);
        var panel = new LibraryPanel(host);
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        return (panel, window, host, pedal, store);
    }

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    static string LabelOf(Button row) => string.Join(" ", row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
    static Button KebabOf(Control scope, string name) =>
        scope.GetLogicalDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
    static Border Slot(Window window, int slot) => window.GetLogicalDescendants().OfType<Border>().Single(b => b.Name == $"Slot{slot}");
    static T Named<T>(Window window, string name) where T : Control => window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);
    static List<Border> Chips(Control row) => row.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "TagChip").ToList();
    static string ChipText(Border chip) => chip.GetVisualDescendants().OfType<TextBlock>().Single().Text ?? "";
    static List<int> Rows(Window window) =>
        window.GetLogicalDescendants().OfType<Border>().Where(b => b.Name?.StartsWith("Slot", StringComparison.Ordinal) == true).Select(b => (int)b.Tag!).ToList();

    /// <summary>The panel's own "Etiquetas…" from the kebab of a slot: returns the tags menu that opens.</summary>
    static HeaderMenu OpenTagsMenu(LibraryPanel panel, Window window, int slot)
    {
        var position = BankService.Position(slot);
        Click(KebabOf(Slot(window, slot), $"Acciones de {position}"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        var entry = menu.Rows.Single(r => LabelOf(r) == "Etiquetas…");
        Click(entry);
        return Assert.IsType<HeaderMenu>(panel.OpenMenu);
    }

    static Button Tag(HeaderMenu menu, string label) => menu.Rows.Single(r => LabelOf(r) == label);

    // ---------- pedal slots ----------

    [AvaloniaFact]
    public async Task The_slot_menu_offers_Etiquetas_and_toggling_a_tag_adds_and_removes_its_chip()
    {
        var (panel, window, host, _, store) = await Open();
        Assert.Empty(Chips(Slot(window, 2)));

        var menu = OpenTagsMenu(panel, window, 2);
        Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorito", "Nueva etiqueta…"], menu.Rows.Select(LabelOf));
        Assert.All(menu.Items.Take(6), i => Assert.False(i.Selected));
        Click(Tag(menu, "Lead"));

        Assert.Equal(["lead"], store.SlotTags(2));
        Assert.Equal("Preset 2", store.TaggedName(2));
        window.UpdateLayout();
        Assert.Equal(["Lead"], Chips(Slot(window, 2)).Select(ChipText));
        Assert.Empty(Chips(Slot(window, 3))); // only that slot
        Assert.Contains("Lead", host.Announced);

        // Again: the chosen tag shows as selected and a second click removes it.
        var again = OpenTagsMenu(panel, window, 2);
        Assert.True(again.Items.Single(i => i.Label == "Lead").Selected);
        Click(Tag(again, "Lead"));
        Assert.Empty(store.SlotTags(2));
        window.UpdateLayout();
        Assert.Empty(Chips(Slot(window, 2)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_renamed_preset_shows_its_tag_dimmed_and_asks_if_it_is_still_the_same_preset()
    {
        var (panel, window, _, pedal, store) = await Open();
        store.ToggleSlot(2, "Preset 2", TagStore.Lead);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var fresh = Assert.Single(Chips(Slot(window, 2)));
        Assert.Equal(1.0, fresh.Opacity);
        Assert.False(fresh.Classes.Contains("stale"));

        pedal.Names[2] = "Something else"; // the pedal's preset changed under the tag
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var chip = Assert.Single(Chips(Slot(window, 2)));
        Assert.Equal("Lead", ChipText(chip)); // still there, not moved to another slot, not dropped
        Assert.True(chip.Classes.Contains("stale"));
        Assert.True(chip.Opacity < 0.7);
        Assert.Contains("¿sigue siendo este preset?", ToolTip.GetTip(chip) as string);
        Assert.Contains("Preset 2", ToolTip.GetTip(chip) as string); // says what it was tagged as
        Assert.Empty(Chips(Slot(window, 3)));

        // The menu offers the two ways out and does not mix new tags into the old ones.
        var menu = OpenTagsMenu(panel, window, 2);
        Assert.Equal(["Sí, sigue siendo este preset", "Quitar las etiquetas de este slot"], menu.Rows.Take(2).Select(LabelOf));
        Assert.All(menu.Items.Where(i => i.Label is "Clean" or "Lead" or "Favorito"), i => Assert.False(i.Enabled));
        Click(menu.Rows[0]);
        Assert.False(store.IsStale(2, "Something else"));
        window.UpdateLayout();
        Assert.False(Assert.Single(Chips(Slot(window, 2))).Classes.Contains("stale"));

        pedal.Names[2] = "Yet another";
        await panel.RefreshPedalAsync();
        var drop = OpenTagsMenu(panel, window, 2);
        Click(drop.Rows[1]);
        Assert.Empty(store.SlotTags(2));
        window.UpdateLayout();
        Assert.Empty(Chips(Slot(window, 2)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Chips_are_shown_in_English_when_the_language_is_English()
    {
        var (panel, window, _, _, store) = await Open();
        store.ToggleSlot(1, "Preset 1", TagStore.Favorite);
        MacText.SetLanguage("en", persist: false);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Equal(["Favorite"], Chips(Slot(window, 1)).Select(ChipText));

        Click(KebabOf(Slot(window, 1), "Actions for 01-B"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Click(menu.Rows.Single(r => LabelOf(r) == "Tags…"));
        var tags = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorite", "New tag…"], tags.Rows.Select(LabelOf));
        tags.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_custom_tag_is_created_from_the_menu_applied_and_offered_afterwards()
    {
        var (panel, window, _, _, store) = await Open();
        panel.AskTagName = () => Task.FromResult<string?>("Ensayo");
        var menu = OpenTagsMenu(panel, window, 1);
        Click(Tag(menu, "Nueva etiqueta…"));
        await Task.Delay(50);
        window.UpdateLayout();

        string id = store.AllTags().Single(t => t.Custom).Id;
        Assert.Equal([id], store.SlotTags(1));
        Assert.Equal(["Ensayo"], Chips(Slot(window, 1)).Select(ChipText));
        // Offered in every menu from now on, at the end of the tags.
        var other = OpenTagsMenu(panel, window, 2);
        Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorito", "Ensayo", "Nueva etiqueta…"], other.Rows.Select(LabelOf));
        other.Close();

        // A refused name (empty) or a cancelled dialog changes nothing.
        panel.AskTagName = () => Task.FromResult<string?>("   ");
        var again = OpenTagsMenu(panel, window, 2);
        Click(Tag(again, "Nueva etiqueta…"));
        await Task.Delay(50);
        Assert.Empty(store.SlotTags(2));
        panel.AskTagName = () => Task.FromResult<string?>(null);
        var cancelled = OpenTagsMenu(panel, window, 2);
        Click(Tag(cancelled, "Nueva etiqueta…"));
        await Task.Delay(50);
        Assert.Empty(store.SlotTags(2));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tags_are_kept_when_the_panel_is_rebuilt_from_the_index_on_disk()
    {
        var (panel, window, _, _, store) = await Open();
        store.ToggleSlot(4, "Preset 4", TagStore.Metal);
        store.ToggleSlot(4, "Preset 4", TagStore.Crunch);
        window.Close();

        var (_, second, _, _, _) = await Open(store: new TagStore(IndexPath));
        Assert.Equal(["Crunch", "Metal"], Chips(Slot(second, 4)).Select(ChipText));
        second.Close();
    }

    // ---------- presets on this Mac (library files) ----------

    static List<LocalPreset> Files() =>
    [
        new("/m/a.prst", ".prst", "Alpha", Draft: false, DateTime.Today, Unsaved: false),
        new("/m/b.prst", ".prst", "Beta", Draft: false, DateTime.Today, Unsaved: false),
        new("/m/c.prst", ".prst", "Gamma", Draft: false, DateTime.Today, Unsaved: false),
    ];

    static List<ListBoxItem> LocalRows(Window window) => window.GetVisualDescendants().OfType<ListBoxItem>().ToList();
    static List<string> Names(Window window) => LocalRows(window).Select(r => r.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("nm")).Text ?? "").ToList();

    async Task<(LibraryPanel Panel, Window Window, TagStore Store)> OpenLocal(bool withKeys = true)
    {
        var (panel, window, _, _, store) = await Open(connected: false);
        if (withKeys) panel.LocalTagKey = id => id as string;
        panel.SetLocal(Files(), current: null);
        panel.ShowSource(pedal: false);
        window.UpdateLayout();
        return (panel, window, store);
    }

    [AvaloniaFact]
    public async Task A_file_row_gets_Etiquetas_in_its_menu_after_the_hosts_actions_and_toggling_shows_a_chip()
    {
        var (panel, window, store) = await OpenLocal();
        var ran = new List<string>();
        panel.LocalMenu = _ => [("Renombrar", () => ran.Add("rename"))];
        window.UpdateLayout();

        var row = LocalRows(window)[1];
        Click(KebabOf(row, "Acciones de Beta"));
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(["Renombrar", "Etiquetas…"], menu.Rows.Select(LabelOf));
        Click(menu.Rows[1]);
        var tags = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Click(Tag(tags, "Ambient"));

        Assert.Equal(["ambient"], store.FileTags("/m/b.prst"));
        Assert.Empty(store.FileTags("/m/a.prst"));
        window.UpdateLayout();
        Assert.Equal([["Ambient"]], LocalRows(window).Select(r => Chips(r).Select(ChipText).ToList()).Where(c => c.Count > 0));
        Assert.Empty(ran);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_file_without_a_tag_key_has_no_Etiquetas_and_the_old_menu_rules_hold()
    {
        var (panel, window, _) = await OpenLocal(withKeys: false);
        panel.LocalMenu = _ => [];
        window.UpdateLayout();
        var row = LocalRows(window)[0];
        Click(KebabOf(row, "Acciones de Alpha"));
        Assert.Null(panel.OpenMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Assert.Null(panel.OpenMenu);
        window.Close();
    }

    // ---------- the filter next to the search: several tags, all of them must match ----------

    [AvaloniaFact]
    public async Task The_filter_lists_the_pedal_rows_that_have_every_chosen_tag()
    {
        var (panel, window, _, _, store) = await Open();
        store.ToggleSlot(0, "Preset 0", TagStore.Clean);
        store.ToggleSlot(0, "Preset 0", TagStore.Favorite);
        store.ToggleSlot(1, "Preset 1", TagStore.Clean);
        store.ToggleSlot(2, "Preset 2", TagStore.Favorite);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));

        panel.ToggleTagFilter(TagStore.Clean);
        window.UpdateLayout();
        Assert.Equal([0, 1], Rows(window));

        panel.ToggleTagFilter(TagStore.Favorite); // AND, not OR
        window.UpdateLayout();
        Assert.Equal([0], Rows(window));

        panel.ToggleTagFilter(TagStore.Clean);
        window.UpdateLayout();
        Assert.Equal([0, 2], Rows(window));

        panel.ClearTagFilter();
        window.UpdateLayout();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        Assert.Empty(panel.TagFilter);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_filter_also_applies_to_files_and_combines_with_the_search_text()
    {
        var (panel, window, store) = await OpenLocal();
        store.ToggleFile("/m/a.prst", TagStore.Metal);
        store.ToggleFile("/m/b.prst", TagStore.Metal);
        store.ToggleFile("/m/b.prst", TagStore.Lead);
        panel.SetLocal(Files().Append(new("/m/d.prst", ".prst", "Delta", false, DateTime.Today, false)).ToList(), current: null);
        window.UpdateLayout();
        Assert.Equal(["Alpha", "Beta", "Gamma", "Delta"], Names(window));

        panel.ToggleTagFilter(TagStore.Metal);
        window.UpdateLayout();
        Assert.Equal(["Alpha", "Beta"], Names(window));
        panel.ToggleTagFilter(TagStore.Lead);
        window.UpdateLayout();
        Assert.Equal(["Beta"], Names(window));

        panel.ClearTagFilter();
        panel.ToggleTagFilter(TagStore.Metal);
        Named<TextBox>(window, "LibrarySearch").Text = "alp";
        window.UpdateLayout();
        Assert.Equal(["Alpha"], Names(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_filter_button_opens_a_multi_select_menu_that_stays_open_between_picks()
    {
        var (panel, window, _, _, store) = await Open();
        store.ToggleSlot(0, "Preset 0", TagStore.Clean);
        store.ToggleSlot(0, "Preset 0", TagStore.Lead);
        store.ToggleSlot(1, "Preset 1", TagStore.Clean);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        var button = Named<Button>(window, "LibraryTagFilter");
        Assert.Equal("Etiquetas", Avalonia.Automation.AutomationProperties.GetName(button));
        Click(button);
        var menu = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorito"], menu.Rows.Select(LabelOf));

        Click(Tag(menu, "Clean"));
        var reopened = Assert.IsType<HeaderMenu>(panel.OpenMenu); // multi-select: it is still there for the next pick
        Assert.True(reopened.Items.Single(i => i.Label == "Clean").Selected);
        Click(Tag(reopened, "Lead"));
        var last = Assert.IsType<HeaderMenu>(panel.OpenMenu);
        Assert.Equal(["clean", "lead"], panel.TagFilter.Order());
        window.UpdateLayout();
        Assert.Equal([0], Rows(window));
        Assert.Equal("Etiquetas · 2", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(window, "LibraryTagFilter")));

        Click(last.Rows.Single(r => LabelOf(r) == "Quitar el filtro"));
        Assert.Empty(panel.TagFilter);
        window.UpdateLayout();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        Assert.Equal("Etiquetas", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(window, "LibraryTagFilter")));
        window.Close();
    }

    // ---------- corrupt index: the panel still opens ----------

    [AvaloniaFact]
    public async Task With_a_corrupt_index_the_panel_builds_its_rows_empty_and_keeps_a_backup()
    {
        File.WriteAllText(IndexPath, "{ truncated");
        var (panel, window, _, _, store) = await Open(store: new TagStore(IndexPath));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], Rows(window));
        Assert.Empty(Chips(Slot(window, 0)));
        Assert.Equal("{ truncated", File.ReadAllText(IndexPath + ".bak"));

        var menu = OpenTagsMenu(panel, window, 0); // and tagging works again
        Click(Tag(menu, "Metal"));
        Assert.Equal(["metal"], new TagStore(IndexPath).SlotTags(0));
        window.Close();
    }
}
