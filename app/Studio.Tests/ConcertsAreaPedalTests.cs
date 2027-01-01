using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T8, S7: pedal presets in the "Conciertos" area. "Añadir preset de la GP-200" (connected: pick from the pedal's slot names;
/// offline: type a position), rows that read "45-B «Name» → 20-B" or "en su sitio", a warning when the source cannot be read, and the A-H/BASE section
/// editor for those rows. The draft keeps the entry as { pedalSlot, slot, notes, sections } and ConcertFile validates it. Temp repositories and a fake
/// host: nothing opens MIDI and no dialog is shown (the picker is replaced through the view's seam, and tested on its own).
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertsAreaPedalTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly List<ConcertRepo> repos = [];

    public void Dispose()
    {
        UiText.Language = original;
        foreach (var repo in repos) repo.Dispose();
    }

    const int Source = 177, Other = 40; // 45-B and 11-A

    /// <summary>The pedal's 256 slots: 45-B holds "Mi Preset", 11-A "Otro", the rest are empty.</summary>
    static IReadOnlyList<PedalSlot> Pedal() =>
        [.. Enumerable.Range(0, 256).Select(slot => slot switch
        {
            Source => new PedalSlot(slot, "Mi Preset", false),
            Other => new PedalSlot(slot, "Otro", false),
            _ => new PedalSlot(slot, "", true),
        })];

    sealed class FakeHost : IConcertsHost
    {
        public string? RepoRoot { get; set; }
        public bool Connected { get; set; }
        public IReadOnlyList<PedalSlot>? Slots { get; set; } = Pedal();
        public int Reads { get; private set; }
        public List<string> Loaded { get; } = [];
        public Task LoadConcertAsync(string path) { Loaded.Add(path); return Task.CompletedTask; }
        public Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync() { Reads++; return Task.FromResult(Connected ? Slots : null); }
    }

    sealed class Session(ConcertsAreaView view, Window window, FakeHost host, ConcertRepo repo)
    {
        public ConcertsAreaView View { get; } = view;
        public Window Window { get; } = window;
        public FakeHost Host { get; } = host;
        public ConcertRepo Repo { get; } = repo;
        public string? NextName { get; set; }
        public List<int> NextPedal { get; set; } = [];
        /// <summary>What the picker was offered: the pedal's slots, or null when it had to ask for a typed position.</summary>
        public List<IReadOnlyList<PedalSlot>?> Offered { get; } = [];
    }

    Session Open(Action<ConcertRepo>? seed = null, bool connected = true, string language = "es", IReadOnlyList<PedalSlot>? slots = null, bool readable = true)
    {
        MacText.SetLanguage(language, persist: false);
        var repo = new ConcertRepo();
        repos.Add(repo);
        seed?.Invoke(repo);
        var host = new FakeHost { RepoRoot = repo.Root, Connected = connected, Slots = readable ? slots ?? Pedal() : null };
        var view = new ConcertsAreaView(host);
        var window = view.Show();
        window.UpdateLayout();
        var session = new Session(view, window, host, repo);
        view.AskName = (_, _, validate) => Task.FromResult(session.NextName is { } name && validate(name) is null ? name : null);
        view.Confirm = (_, _, _) => Task.FromResult(false);
        view.PickSongs = _ => Task.FromResult<IReadOnlyList<SongPick>>([]);
        view.PickPedal = offered => { session.Offered.Add(offered); return Task.FromResult<IReadOnlyList<int>>(session.NextPedal); };
        return session;
    }

    static void Layout(Avalonia.Visual root) => (TopLevel.GetTopLevel(root) as Window)?.UpdateLayout();

    static T Named<T>(Avalonia.Visual root, string name) where T : Control { Layout(root); return root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name); }

    static IReadOnlyList<T> All<T>(Avalonia.Visual root, string name) where T : Control { Layout(root); return [.. root.GetVisualDescendants().OfType<T>().Where(c => c.Name == name)]; }

    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(button); }

    static string Joined(Avalonia.Visual visual) { Layout(visual); return string.Join(" | ", visual.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")); }

    static async Task Settle(Session s)
    {
        await s.View.IdleForTest;
        s.Window.UpdateLayout();
    }

    static IReadOnlyList<Border> SongRows(Session s) => All<Border>(s.View, "ConcertSongRow");

    static string[] Titles(Session s) => [.. SongRows(s).Select(r => Named<TextBlock>(r, "SongTitle").Text ?? "")];

    static ListBoxItem ItemOf(Control row) => row.FindAncestorOfType<ListBoxItem>()!;

    static void Select(Session s, int index)
    {
        ItemOf(SongRows(s)[index]).IsSelected = true;
        s.Window.UpdateLayout();
    }

    static async Task New(Session s, string name, string firstSlot = "20-A")
    {
        s.NextName = name;
        Click(Named<Button>(s.View, "ConcertNew"));
        await Settle(s);
        Named<TextBox>(s.View, "ConcertFirstSlot").Text = firstSlot;
    }

    static async Task AddPedal(Session s, params int[] slots)
    {
        s.NextPedal = [.. slots];
        Click(Named<Button>(s.View, "ConcertAddPedal"));
        await Settle(s);
    }

    static async Task Edit(Session s, string fileName)
    {
        s.View.Reload();
        var row = All<Border>(s.View, "ConcertRow").Single(r => Path.GetFileName((string)r.Tag!) == fileName);
        ItemOf(row).IsSelected = true;
        s.Window.UpdateLayout();
        Click(Named<Button>(s.View, "ConcertEdit"));
        await Settle(s);
    }

    // ---------- the draft ----------

    [Fact]
    public void A_pedal_entry_round_trips_through_the_draft_as_pedalSlot_slot_notes_and_sections()
    {
        var json = JsonNode.Parse("""
            { "name": "Mixed", "songs": [
              { "pedalSlot": "45-B", "slot": "20-B", "notes": "n", "sections": [ { "label": "Intro", "scene": "a" } ] },
              { "songsFile": "presets/songs/demo.json", "song": "01-One" } ] }
            """);

        var draft = ConcertDraft.FromJson(json, null);

        Assert.True(draft.Songs[0].IsPedal);
        Assert.Equal("45-B", draft.Songs[0].PedalSlot);
        Assert.False(draft.Songs[1].IsPedal);
        Assert.Null(draft.Songs[1].PedalSlot);
        Assert.False(draft.Dirty);
        var saved = draft.ToJson();
        var entry = saved["songs"]![0]!.AsObject();
        Assert.Equal(["pedalSlot", "slot", "notes", "sections"], entry.Select(p => p.Key));
        Assert.Equal("A", (string?)entry["sections"]![0]!["scene"]);
        Assert.Equal(["songsFile", "song"], saved["songs"]![1]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void A_typed_pedal_position_is_written_canonically_and_a_bad_one_is_reported_by_ConcertFile()
    {
        var draft = ConcertDraft.Empty("Typed");
        draft.Songs.Add(new DraftSong("", "") { PedalSlot = "45b", Slot = "20-a" });
        draft.Songs.Add(new DraftSong("", "") { PedalSlot = "177", Slot = "21-A" });
        draft.Songs.Add(new DraftSong("", "") { PedalSlot = "99-Z", Slot = "22-A" });

        var canonical = draft.ToJson();
        Assert.Equal(["45-B", "45-B", "99-Z"], canonical["songs"]!.AsArray().Select(x => (string?)x!["pedalSlot"]));
        Assert.True(draft.Dirty);

        using var repo = new ConcertRepo();
        var store = new ConcertStore(repo.Root);
        var bad = Assert.Throws<ConcertException>(() => store.Validate(draft));
        Assert.StartsWith("songs[2]: pedalSlot", bad.Message);
        draft.Songs.RemoveAt(2);
        var plan = store.Validate(draft);
        Assert.All(plan.Songs, song => Assert.True(song.IsPedal));
        Assert.Equal([177, 177], plan.Songs.Select(s => s.SourceSlot));
        Assert.Equal([76, 80], plan.Songs.Select(s => s.Slot));
    }

    [Fact]
    public void A_draft_with_a_pedal_entry_saves_and_reads_back_as_the_same_file()
    {
        using var repo = new ConcertRepo();
        var store = new ConcertStore(repo.Root);
        var draft = ConcertDraft.Empty("Pedal set");
        draft.Songs.Add(new DraftSong("", "") { PedalSlot = "45-B", Slot = "45-B", Notes = "in place" });
        draft.Songs.Add(new DraftSong("presets/songs/demo.json", "01-One") { Slot = "20-A" });

        string path = store.Save(draft);
        var back = store.Read(path);

        Assert.False(back.Dirty);
        Assert.Equal([true, false], back.Songs.Select(s => s.IsPedal));
        Assert.Equal(("45-B", "45-B", "in place"), (back.Songs[0].PedalSlot, back.Songs[0].Slot, back.Songs[0].Notes));
        Assert.True(store.Validate(back).Songs[0].InPlace);
    }

    // ---------- adding from the pedal ----------

    [AvaloniaFact]
    public async Task Connected_the_button_offers_the_pedals_slot_names_and_the_row_reads_source_name_and_target()
    {
        var s = Open();
        await New(s, "Show");

        await AddPedal(s, Source, Other);

        var offered = Assert.Single(s.Offered);
        Assert.Equal("Mi Preset", offered![Source].Name);
        Assert.Equal(["45-B «Mi Preset» → 20-A", "11-A «Otro» → 20-B"], Titles(s));
        Assert.Equal(["20-A", "20-B"], SongRows(s).Select(r => Named<TextBlock>(r, "SongPosition").Text));
        Assert.Contains("Concierto válido: 2 canciones.", Named<TextBlock>(s.View, "ConcertValidation").Text);
    }

    [AvaloniaFact]
    public async Task A_slot_equal_to_the_source_reads_en_su_sitio()
    {
        var s = Open();
        await New(s, "Show");
        await AddPedal(s, Source);

        Select(s, 0);
        Named<TextBox>(s.View, "SongSlot").Text = "45-B";

        Assert.Equal(["45-B «Mi Preset» · en su sitio"], Titles(s));
        Assert.Equal("Concierto válido: 1 canción.", Named<TextBlock>(s.View, "ConcertValidation").Text);
    }

    [AvaloniaFact]
    public async Task Offline_the_picker_asks_for_a_typed_position_and_the_row_has_no_name_and_says_it_is_unchecked()
    {
        var s = Open(connected: false);
        await New(s, "Show");

        await AddPedal(s, Source);

        Assert.Null(Assert.Single(s.Offered));
        Assert.Equal(["45-B → 20-A"], Titles(s));
        Assert.Equal(0, s.Host.Reads);
        var state = Named<TextBlock>(SongRows(s)[0], "PedalState");
        Assert.Contains("sin comprobar", state.Text);
    }

    [AvaloniaFact]
    public async Task A_source_the_pedal_cannot_show_is_warned_on_its_row()
    {
        var empty = Open(slots: [.. Pedal().Select(p => p.Slot == Source ? new PedalSlot(Source, "", true) : p)]);
        await New(empty, "Show");
        await AddPedal(empty, Source);
        Assert.Equal(["45-B → 20-A"], Titles(empty));
        Assert.Equal("45-B está vacía en la GP-200: no hay nada que usar.", Named<TextBlock>(SongRows(empty)[0], "PedalState").Text);

        var unreadable = Open(readable: false);
        await New(unreadable, "Show");
        await AddPedal(unreadable, Source);
        Assert.Equal("No se pudo leer 45-B en la GP-200 ahora.", Named<TextBlock>(SongRows(unreadable)[0], "PedalState").Text);
        Assert.Equal(["45-B → 20-A"], Titles(unreadable));
    }

    [AvaloniaFact]
    public async Task A_concert_file_with_pedal_entries_opens_and_reads_the_names_once_the_pedal_is_connected()
    {
        var s = Open(repo => repo.Write("mixed.json", """
            { "name": "Mixed", "firstSlot": "20-A", "songs": [
              { "pedalSlot": "45-B" },
              { "songsFile": "presets/songs/demo.json", "song": "01-One" } ] }
            """), connected: false);
        await Edit(s, "mixed.json");
        Assert.Equal(["45-B → 20-A", "One"], Titles(s));
        Assert.Equal(0, s.Host.Reads);

        s.Host.Connected = true;
        s.View.RefreshConnection();
        await Settle(s);
        s.View.RefreshConnection(); // it does not read again for the same connection
        await Settle(s);

        Assert.Equal("45-B «Mi Preset» → 20-A", Titles(s)[0]);
        Assert.Equal(1, s.Host.Reads);
    }

    // ---------- the selected pedal row ----------

    [AvaloniaFact]
    public async Task The_detail_of_a_pedal_row_edits_its_source_slot_notes_and_offers_A_to_H_and_BASE_for_sections()
    {
        var s = Open();
        await New(s, "Show");
        await AddPedal(s, Source);
        Select(s, 0);

        Assert.Equal("45-B", Named<TextBox>(s.View, "PedalSource").Text);
        Assert.Contains("45-B «Mi Preset»", Joined(Named<Control>(s.View, "SongDetail")));
        Assert.Empty(All<Border>(s.View, "SectionRow"));
        Assert.Contains("Sin secciones", Joined(Named<Control>(s.View, "SectionsNote")));
        Assert.False(Named<Button>(s.View, "SectionsReset").IsEnabled);

        Click(Named<Button>(s.View, "SectionAdd"));
        var row = Assert.Single(All<Border>(s.View, "SectionRow"));
        var scene = Named<ComboBox>(row, "SectionScene");
        Assert.Equal(["BASE", "A", "B", "C", "D", "E", "F", "G", "H"], scene.Items.OfType<string>());
        scene.SelectedItem = "C";
        Named<TextBox>(row, "SectionLabel").Text = "Solo";
        Click(Named<Button>(s.View, "SectionAdd"));
        Assert.Equal(["C", "BASE"], All<Border>(s.View, "SectionRow").Select(r => Named<ComboBox>(r, "SectionScene").SelectedItem as string));
        Assert.True(Named<Button>(s.View, "SectionsReset").IsEnabled);

        Named<TextBox>(s.View, "SongNotes").Text = "stage text";
        Named<TextBox>(s.View, "PedalSource").Text = "11-A";
        Assert.Equal("11-A «Otro» → 20-A", Titles(s)[0]);

        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);
        var file = s.Repo.Read(Path.Combine(s.Repo.Concerts, "show.json"));
        var entry = file["songs"]![0]!.AsObject();
        Assert.Equal("11-A", (string?)entry["pedalSlot"]);
        Assert.Equal("stage text", (string?)entry["notes"]);
        Assert.Equal(["C", "BASE"], entry["sections"]!.AsArray().Select(x => (string?)x!["scene"]));
        Assert.False(entry.ContainsKey("songsFile"));

        Click(Named<Button>(s.View, "SectionsReset"));
        Assert.Empty(All<Border>(s.View, "SectionRow"));
    }

    [AvaloniaFact]
    public async Task A_pedal_row_is_moved_removed_and_validated_like_any_other_row()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");

        await AddPedal(s, Source, Other);
        Assert.Equal(["One", "45-B «Mi Preset» → 20-B", "11-A «Otro» → 20-C"], Titles(s));
        Click(Named<Button>(SongRows(s)[1], "SongUp"));
        Assert.Equal(["45-B «Mi Preset» → 20-A", "One", "11-A «Otro» → 20-C"], Titles(s));
        Click(Named<Button>(SongRows(s)[0], "SongRemove"));
        Assert.Equal(["One", "11-A «Otro» → 20-B"], Titles(s));

        // The same target twice is ConcertFile's own refusal.
        Select(s, 1);
        Named<TextBox>(s.View, "SongSlot").Text = "20-A";
        Assert.Contains("slot 20-A is already used by songs[0]", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);
    }

    // ---------- language ----------

    [AvaloniaFact]
    public async Task The_pedal_controls_are_translated_to_English()
    {
        var s = Open(language: "en");
        await New(s, "Show");
        await AddPedal(s, Source);
        Select(s, 0);

        Assert.Contains("Add a GP-200 preset", Joined(Named<Button>(s.View, "ConcertAddPedal")));
        Assert.Equal(["45-B «Mi Preset» → 20-A"], Titles(s));
        Assert.Contains("No sections", Joined(Named<Control>(s.View, "SectionsNote")));
        var everything = Joined(s.View);
        foreach (var spanish in new[] { "Añadir", "Sin secciones", "en su sitio", "Preset de la GP-200" })
            Assert.DoesNotContain(spanish, everything);

        var empty = Open(language: "en", slots: [.. Pedal().Select(p => p.Slot == Source ? new PedalSlot(Source, "", true) : p)]);
        await New(empty, "Show");
        await AddPedal(empty, Source);
        Assert.Equal("45-B is empty on the GP-200: there is nothing to use.", Named<TextBlock>(SongRows(empty)[0], "PedalState").Text);
    }

    // ---------- the picker dialog ----------

    [AvaloniaFact]
    public async Task The_pedal_picker_lists_the_slots_with_a_preset_and_returns_the_chosen_ones_in_list_order()
    {
        MacText.SetLanguage("es", persist: false);
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertPedalPicker(Pedal());
        var shown = dialog.ShowDialog(owner);

        var items = dialog.PedalList!.Items.OfType<ListBoxItem>().ToList();
        Assert.Equal([Other, Source], items.Select(i => (int)i.Tag!)); // only slots that hold a preset, by position
        Assert.Equal(["11-A", "45-B"], items.Select(i => ((TextBlock)((Grid)i.Content!).Children[0]).Text));
        Assert.False(dialog.OkButton.IsEnabled);
        items[1].IsSelected = true;
        items[0].IsSelected = true;
        Assert.True(dialog.OkButton.IsEnabled);
        Click(dialog.OkButton);
        await shown;

        Assert.Equal([Other, Source], dialog.Result);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_pedal_the_picker_takes_a_typed_position_and_refuses_a_bad_one()
    {
        MacText.SetLanguage("es", persist: false);
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertPedalPicker(null);
        var shown = dialog.ShowDialog(owner);

        Assert.Null(dialog.PedalList);
        Assert.False(dialog.OkButton.IsEnabled);
        dialog.PositionBox!.Text = "99-A";
        Assert.False(dialog.OkButton.IsEnabled);
        Assert.Contains("outside", dialog.ErrorText.Text);
        dialog.PositionBox.Text = "45b";
        Assert.True(dialog.OkButton.IsEnabled);
        Assert.Equal("", dialog.ErrorText.Text);
        Click(dialog.OkButton);
        await shown;

        Assert.Equal([Source], dialog.Result);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task Cancelling_the_pedal_picker_returns_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertPedalPicker(Pedal());
        var shown = dialog.ShowDialog(owner);

        dialog.PedalList!.Items.OfType<ListBoxItem>().First().IsSelected = true;
        Click(dialog.CancelButton);
        await shown;

        Assert.Empty(dialog.Result);
        owner.Close();
    }
}
