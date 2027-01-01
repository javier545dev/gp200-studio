using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Gp200.Replica.Concerts;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T3 / S4: the "Conciertos" rail area. List (name, songs, validity error), create, rename, delete with a themed
/// confirmation, and the editor: add songs from the songs files, remove, reorder by dragging and with up/down buttons, slot, notes and
/// section order per song, validation with ConcertFile's texts before saving, "Cargar en la GP-200" through the host seam. Temp
/// repositories and a fake host: nothing opens MIDI and no real dialog is shown (the dialogs are replaced through the view's seams).
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertsAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly List<ConcertRepo> repos = [];

    public void Dispose()
    {
        UiText.Language = original;
        foreach (var repo in repos) repo.Dispose();
    }

    sealed class FakeHost : IConcertsHost
    {
        public string? RepoRoot { get; set; }
        public bool Connected { get; set; }
        public List<string> Loaded { get; } = [];
        public Task LoadConcertAsync(string path) { Loaded.Add(path); return Task.CompletedTask; }
    }

    // A window that holds the view, and the fakes that answer its dialogs.
    sealed class Session(ConcertsAreaView view, Window window, FakeHost host, ConcertRepo repo)
    {
        public ConcertsAreaView View { get; } = view;
        public Window Window { get; } = window;
        public FakeHost Host { get; } = host;
        public ConcertRepo Repo { get; } = repo;
        public List<string> Asked { get; } = [];
        public List<string> Confirmed { get; } = [];
        public string? NextName { get; set; }
        public bool Confirms { get; set; }
        public List<SongPick> NextPicks { get; set; } = [];
    }

    Session Open(Action<ConcertRepo>? seed = null, bool connected = false, string language = "es", bool noRepo = false)
    {
        MacText.SetLanguage(language, persist: false);
        var repo = new ConcertRepo();
        repos.Add(repo);
        seed?.Invoke(repo);
        var host = new FakeHost { RepoRoot = noRepo ? null : repo.Root, Connected = connected };
        var view = new ConcertsAreaView(host);
        var window = view.Show();
        window.UpdateLayout();
        var session = new Session(view, window, host, repo);
        view.AskName = (title, current, validate) =>
        {
            session.Asked.Add($"{title}|{current}");
            return Task.FromResult(session.NextName is { } name && validate(name) is null ? name : null);
        };
        view.Confirm = (title, message, confirm) => { session.Confirmed.Add($"{title}|{message}|{confirm}"); return Task.FromResult(session.Confirms); };
        view.PickSongs = _ => Task.FromResult<IReadOnlyList<SongPick>>(session.NextPicks);
        return session;
    }

    // Controls the view builds are templated on the next layout pass: lay out before every lookup.
    static void Layout(Visual root) => (TopLevel.GetTopLevel(root) as Window)?.UpdateLayout();

    static T Named<T>(Visual root, string name) where T : Control { Layout(root); return root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name); }

    static T? Find<T>(Visual root, string name) where T : Control { Layout(root); return root.GetVisualDescendants().OfType<T>().SingleOrDefault(c => c.Name == name); }

    static IReadOnlyList<T> All<T>(Visual root, string name) where T : Control { Layout(root); return [.. root.GetVisualDescendants().OfType<T>().Where(c => c.Name == name)]; }

    static ListBoxItem ItemOf(Control row) => row.FindAncestorOfType<ListBoxItem>()!;

    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(button); }

    static string Joined(Visual visual) { Layout(visual); return string.Join(" | ", visual.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")); }

    static async Task Settle(Session s, int rounds = 1)
    {
        for (int i = 0; i < rounds; i++) await s.View.IdleForTest;
        s.Window.UpdateLayout();
    }

    static IReadOnlyList<Border> ListRows(Session s) => All<Border>(s.View, "ConcertRow");

    static IReadOnlyList<Border> SongRows(Session s) => All<Border>(s.View, "ConcertSongRow");

    static string[] SongTitles(Session s) => [.. SongRows(s).Select(r => Named<TextBlock>(r, "SongTitle").Text ?? "")];

    static string[] Positions(Session s) => [.. SongRows(s).Select(r => Named<TextBlock>(r, "SongPosition").Text ?? "")];

    static async Task Edit(Session s, string fileName)
    {
        s.View.Reload();
        var row = ListRows(s).Single(r => Path.GetFileName((string)r.Tag!) == fileName);
        ItemOf(row).IsSelected = true;
        s.Window.UpdateLayout();
        Click(Named<Button>(s.View, "ConcertEdit"));
        await Settle(s);
    }

    static async Task New(Session s, string name)
    {
        s.NextName = name;
        Click(Named<Button>(s.View, "ConcertNew"));
        await Settle(s);
    }

    static SongPick Pick(string key, string file = "presets/songs/demo.json") => new(file, key);

    static async Task AddSongs(Session s, params string[] keys)
    {
        s.NextPicks = [.. keys.Select(k => Pick(k))];
        Click(Named<Button>(s.View, "ConcertAddSongs"));
        await Settle(s);
    }

    static void Select(Session s, int index)
    {
        ItemOf(SongRows(s)[index]).IsSelected = true;
        s.Window.UpdateLayout();
    }

    // ---------- sidebar ----------

    [AvaloniaFact]
    public void The_rail_has_a_Conciertos_entry_that_opens_the_area_and_it_is_translated()
    {
        MacText.SetLanguage("es", persist: false);
        using var repo = new ConcertRepo();
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 1300, ConcertsRepoRootForTest = repo.Root };
        window.Show();
        window.UpdateLayout();
        var rail = Named<Control>(window, "AreaRail");
        var entry = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Conciertos");

        Click(entry);
        Assert.True(window.NavigateAsync(ConcertsAreaView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();

        var view = Assert.IsType<ConcertsAreaView>(window.ActiveArea);
        Assert.Equal("Conciertos", Named<TextBlock>(view, "AreaTitle").Text);
        window.Close();

        MacText.SetLanguage("en", persist: false);
        var english = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 1300, ConcertsRepoRootForTest = repo.Root };
        english.Show();
        english.UpdateLayout();
        Assert.Contains(Named<Control>(english, "AreaRail").GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Concerts");   // the label is translated; the automation name stays the key
        english.Close();
    }

    [AvaloniaFact]
    public void The_rail_entry_sits_in_the_top_group_after_Sincronizar_and_before_Perfil()
    {
        MacText.SetLanguage("es", persist: false);
        using var repo = new ConcertRepo();
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 1300, ConcertsRepoRootForTest = repo.Root };
        window.Show();
        window.UpdateLayout();
        var rail = Named<Control>(window, "AreaRail");
        double Top(string name) => rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name)
            .TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        Assert.True(Top("Conciertos") > Top("Sincronizar"));
        Assert.True(Top("Conciertos") < Top("Perfil"));
        window.Close();
    }

    // ---------- list ----------

    [AvaloniaFact]
    public void The_list_shows_name_songs_and_the_validation_error_of_each_concert()
    {
        var s = Open(repo =>
        {
            repo.WriteValid("show.json", "Main show", "01-One", "02-Two", "03-Three");
            repo.Write("bad.json", """{ "name": "Broken", "firstSlot": "20-A", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "Nope" } ] }""");
        });

        var rows = ListRows(s);

        Assert.Equal(2, rows.Count);
        var broken = rows.Single(r => Joined(r).Contains("Broken"));
        var fine = rows.Single(r => Joined(r).Contains("Main show"));
        Assert.Contains("3 canciones", Joined(fine));
        Assert.Contains("show.json", Joined(fine));
        Assert.DoesNotContain(fine.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "ConcertError");
        var error = Named<TextBlock>(broken, "ConcertError");
        Assert.Equal("songs[0]: song \"Nope\" not found in \"presets/songs/demo.json\"", error.Text);
        Assert.Same(UiTheme.Danger, error.Foreground);
        Assert.Contains("1 canción", Joined(broken));
        Assert.False(Named<Control>(s.View, "ConcertsEmpty").IsVisible);
        Assert.Contains("presets/concerts", Named<TextBlock>(s.View, "AreaSubtitle").Text);
    }

    [AvaloniaFact]
    public void An_empty_folder_shows_an_empty_state_and_only_New_is_available()
    {
        var s = Open();
        Assert.True(Named<Control>(s.View, "ConcertsEmpty").IsVisible);
        Assert.Empty(ListRows(s));
        Assert.True(Named<Button>(s.View, "ConcertNew").IsEnabled);
        Assert.False(Named<Button>(s.View, "ConcertEdit").IsEnabled);
        Assert.False(Named<Button>(s.View, "ConcertRename").IsEnabled);
        Assert.False(Named<Button>(s.View, "ConcertDelete").IsEnabled);
        Assert.False(Named<Button>(s.View, "ConcertListLoad").IsEnabled);
    }

    [AvaloniaFact]
    public void Without_a_repository_the_area_explains_it_and_disables_creating()
    {
        var s = Open(noRepo: true);
        var empty = Named<Control>(s.View, "ConcertsEmpty");
        Assert.True(empty.IsVisible);
        Assert.Contains("presets", Joined(empty));
        Assert.False(Named<Button>(s.View, "ConcertNew").IsEnabled);
    }

    [AvaloniaFact]
    public void The_list_buttons_follow_the_selection()
    {
        var s = Open(repo => repo.WriteValid("one.json", "One"));
        Assert.False(Named<Button>(s.View, "ConcertEdit").IsEnabled);
        ItemOf(ListRows(s)[0]).IsSelected = true;
        Assert.True(Named<Button>(s.View, "ConcertEdit").IsEnabled);
        Assert.True(Named<Button>(s.View, "ConcertRename").IsEnabled);
        Assert.True(Named<Button>(s.View, "ConcertDelete").IsEnabled);
        ItemOf(ListRows(s)[0]).IsSelected = false;
        Assert.False(Named<Button>(s.View, "ConcertEdit").IsEnabled);
    }

    // ---------- create ----------

    [AvaloniaFact]
    public async Task Creating_asks_for_a_name_opens_an_empty_editor_and_writes_nothing_until_saved()
    {
        var s = Open();
        await New(s, "Gira 2027");

        Assert.Equal("Gira 2027", Named<TextBox>(s.View, "ConcertName").Text);
        Assert.Empty(SongRows(s));
        Assert.Empty(Directory.GetFiles(s.Repo.Concerts));
        Assert.Contains("Nuevo concierto|", s.Asked.Single());
        Assert.Equal("songs has 0 entries (1..100 allowed)", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Cancelling_the_name_dialog_creates_nothing()
    {
        var s = Open();
        s.NextName = null;
        Click(Named<Button>(s.View, "ConcertNew"));
        await Settle(s);
        Assert.Null(Find<TextBox>(s.View, "ConcertName"));
        Assert.Empty(Directory.GetFiles(s.Repo.Concerts));
    }

    [AvaloniaFact]
    public async Task The_name_check_refuses_an_empty_a_too_long_and_a_taken_name()
    {
        var s = Open(repo => repo.WriteValid("tour.json", "Tour"));
        Func<string, string?>? check = null;
        s.View.AskName = (_, _, validate) => { check = validate; return Task.FromResult<string?>(null); };
        Click(Named<Button>(s.View, "ConcertNew"));
        await Settle(s);

        Assert.NotNull(check);
        Assert.Equal("name must be 1-64 characters", check!("   "));
        Assert.Equal("name must be 1-64 characters", check(new string('x', 65)));
        Assert.Contains("tour.json", check("TOUR"));
        Assert.Null(check("Tour 2"));
    }

    [AvaloniaFact]
    public async Task A_new_concert_with_added_songs_saves_to_presets_concerts_and_appears_in_the_list()
    {
        var s = Open();
        await New(s, "Gira 2027");
        await AddSongs(s, "01-One", "02-Two");
        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "20-A";
        Assert.Equal("Concierto válido: 2 canciones.", Named<TextBlock>(s.View, "ConcertValidation").Text);

        var save = Named<Button>(s.View, "ConcertSave");
        Assert.True(save.IsEnabled);
        Click(save);
        await Settle(s);

        string path = Path.Combine(s.Repo.Concerts, "gira-2027.json");
        Assert.True(File.Exists(path));
        var plan = Gp200.Ai.Concert.ConcertFile.Load(path, s.Repo.Root);
        Assert.Equal(["20-A", "20-B"], plan.Songs.Select(x => x.Position));
        Assert.Contains("gira-2027.json", Named<TextBlock>(s.View, "AreaStatus").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);   // nothing changed since saving

        Click(Named<Button>(s.View, "ConcertBack"));
        await Settle(s);
        Assert.Contains("Gira 2027", Joined(Assert.Single(ListRows(s))));
    }

    // ---------- rename and delete ----------

    [AvaloniaFact]
    public async Task Renaming_asks_for_the_new_name_and_moves_the_file()
    {
        var s = Open(repo => repo.WriteValid("old.json", "Old name"));
        s.View.Reload();
        ItemOf(ListRows(s)[0]).IsSelected = true;
        s.NextName = "Fresh name";

        Click(Named<Button>(s.View, "ConcertRename"));
        await Settle(s);

        Assert.Equal("Renombrar concierto|Old name", s.Asked.Single());
        Assert.False(File.Exists(Path.Combine(s.Repo.Concerts, "old.json")));
        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "fresh-name.json")));
        var row = Assert.Single(ListRows(s));
        Assert.Contains("Fresh name", Joined(row));
        Assert.Equal(Path.Combine(s.Repo.Concerts, "fresh-name.json"), (string)row.Tag!);
        Assert.True(ItemOf(row).IsSelected);
    }

    [AvaloniaFact]
    public async Task Renaming_to_a_taken_name_changes_nothing_and_says_why()
    {
        var s = Open(repo => { repo.WriteValid("a.json", "A"); repo.WriteValid("b.json", "B"); });
        s.View.Reload();
        ItemOf(ListRows(s).Single(r => Named<TextBlock>(r, "ConcertItemName").Text == "A")).IsSelected = true;
        // the dialog's own check already refuses a taken name; a racing file is caught by the store
        s.View.AskName = (_, _, _) => Task.FromResult<string?>("B");

        Click(Named<Button>(s.View, "ConcertRename"));
        await Settle(s);

        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "a.json")));
        Assert.Contains("b.json", Named<TextBlock>(s.View, "AreaStatus").Text);
        Assert.Equal(2, ListRows(s).Count);
    }

    [AvaloniaFact]
    public async Task Deleting_asks_for_a_themed_confirmation_and_only_a_yes_removes_the_file()
    {
        var s = Open(repo => { repo.WriteValid("keep.json", "Keep me"); repo.WriteValid("drop.json", "Drop me"); });
        s.View.Reload();
        void SelectDrop() => ItemOf(ListRows(s).Single(r => Joined(r).Contains("Drop me"))).IsSelected = true;
        SelectDrop();

        s.Confirms = false;
        Click(Named<Button>(s.View, "ConcertDelete"));
        await Settle(s);
        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "drop.json")));
        var asked = Assert.Single(s.Confirmed);
        Assert.Contains("Drop me", asked);
        Assert.EndsWith("|Eliminar", asked);

        s.Confirms = true;
        Click(Named<Button>(s.View, "ConcertDelete"));
        await Settle(s);
        Assert.False(File.Exists(Path.Combine(s.Repo.Concerts, "drop.json")));
        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "keep.json")));
        Assert.Contains("Keep me", Joined(Assert.Single(ListRows(s))));
    }

    // ---------- editor: songs ----------

    [AvaloniaFact]
    public async Task The_editor_lists_the_songs_with_their_positions_and_automatic_slots_follow_firstSlot()
    {
        var s = Open(repo => repo.Write("set.json", """
            { "name": "Set", "firstSlot": "20-A", "songs": [
              { "songsFile": "presets/songs/demo.json", "song": "01-One" },
              { "songsFile": "presets/songs/demo.json", "song": "02-Two", "slot": "30-C" },
              { "songsFile": "presets/songs/other.json", "song": "10-Four" } ] }
            """));
        await Edit(s, "set.json");

        Assert.Equal("Set", Named<TextBox>(s.View, "ConcertName").Text);
        Assert.Equal("20-A", Named<TextBox>(s.View, "ConcertFirstSlot").Text);
        Assert.Equal(["One", "Two", "Four"], SongTitles(s));
        Assert.Equal(["20-A", "30-C", "20-B"], Positions(s));
        Assert.Equal("Concierto válido: 3 canciones.", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.Null(Find<TextBox>(SongRows(s)[0], "SongSlot"));   // the slot box lives in the detail pane, not in the rows
    }

    [AvaloniaFact]
    public async Task Clearing_firstSlot_makes_the_automatic_slots_an_error_shown_with_ConcertFiles_text()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set"));
        await Edit(s, "set.json");
        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "";

        var validation = Named<TextBlock>(s.View, "ConcertValidation");
        Assert.Equal("songs[0]: no slot and the concert has no firstSlot", validation.Text);
        Assert.Same(UiTheme.Danger, validation.Foreground);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);
        Assert.Equal(["?", "?"], Positions(s));
    }

    [AvaloniaFact]
    public async Task Editing_a_songs_slot_updates_its_position_and_a_repeated_slot_is_an_error()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");
        Select(s, 1);

        var slot = Named<TextBox>(s.View, "SongSlot");
        Assert.Equal("", slot.Text);
        Assert.Equal("Automática: 20-B", slot.Watermark);
        slot.Text = "40-D";
        Assert.Equal(["20-A", "40-D", "20-B"], Positions(s));
        Assert.Equal("Concierto válido: 3 canciones.", Named<TextBlock>(s.View, "ConcertValidation").Text);

        slot.Text = "20-A";
        Assert.Equal("songs[1]: slot 20-A is already used by songs[0]", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);

        slot.Text = "nonsense";
        Assert.Equal("songs[1]: slot must be \"01-A\"..\"64-D\" or a whole number 0..255", Named<TextBlock>(s.View, "ConcertValidation").Text);
    }

    [AvaloniaFact]
    public async Task Notes_are_limited_to_500_characters_and_saved()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        var notes = Named<TextBox>(s.View, "SongNotes");
        Assert.Equal(500, notes.MaxLength);
        notes.Text = "Count in\nstart dry";
        Assert.Equal($"{"Count in\nstart dry".Length} / 500", Named<TextBlock>(s.View, "SongNotesCount").Text);

        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);

        Assert.Equal("Count in\nstart dry", (string?)s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["songs"]![0]!["notes"]);
    }

    [AvaloniaFact]
    public async Task Adding_songs_from_the_library_appends_them_in_order_and_selects_the_first_new_one()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        s.NextPicks = [Pick("10-Four", "presets/songs/other.json"), Pick("03-Three")];
        Click(Named<Button>(s.View, "ConcertAddSongs"));
        await Settle(s);

        Assert.Equal(["One", "Four", "Three"], SongTitles(s));
        Assert.Equal(["20-A", "20-B", "20-C"], Positions(s));
        Assert.Equal("Four", Named<TextBlock>(s.View, "SongDetailTitle").Text);
        Assert.Contains("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);
    }

    [AvaloniaFact]
    public async Task Adding_nothing_changes_nothing()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        s.NextPicks = [];
        Click(Named<Button>(s.View, "ConcertAddSongs"));
        await Settle(s);
        Assert.Single(SongRows(s));
        Assert.DoesNotContain("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);
    }

    [AvaloniaFact]
    public async Task Removing_a_song_drops_it_and_the_automatic_slots_close_the_gap()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");

        Click(Named<Button>(SongRows(s)[0], "SongRemove"));
        await Settle(s);

        Assert.Equal(["Two", "Three"], SongTitles(s));
        Assert.Equal(["20-A", "20-B"], Positions(s));
        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);
        Assert.Equal(2, s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["songs"]!.AsArray().Count);
    }

    [AvaloniaFact]
    public async Task Removing_the_last_song_leaves_an_invalid_empty_concert_that_cannot_be_saved()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        Click(Named<Button>(SongRows(s)[0], "SongRemove"));
        await Settle(s);
        Assert.Empty(SongRows(s));
        Assert.Equal("songs has 0 entries (1..100 allowed)", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);
        Assert.False(await s.View.SaveAsync());
        Assert.Equal(1, s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["songs"]!.AsArray().Count);
    }

    // ---------- editor: reordering ----------

    [AvaloniaFact]
    public async Task The_up_and_down_buttons_reorder_and_keep_the_moved_song_selected()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");

        Click(Named<Button>(SongRows(s)[2], "SongUp"));
        await Settle(s);
        Assert.Equal(["One", "Three", "Two"], SongTitles(s));
        Assert.True(ItemOf(SongRows(s)[1]).IsSelected);

        Click(Named<Button>(SongRows(s)[0], "SongDown"));
        await Settle(s);
        Assert.Equal(["Three", "One", "Two"], SongTitles(s));
        Assert.True(ItemOf(SongRows(s)[1]).IsSelected);

        Assert.False(Named<Button>(SongRows(s)[0], "SongUp").IsEnabled);
        Assert.False(Named<Button>(SongRows(s)[2], "SongDown").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Alt_up_and_alt_down_move_the_selected_song_from_the_keyboard()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");
        Select(s, 0);
        var list = Named<ListBox>(s.View, "ConcertSongs");

        void Press(Key key, KeyModifiers modifiers) => list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = list });
        Press(Key.Down, KeyModifiers.Alt);
        Press(Key.Down, KeyModifiers.Alt);
        Assert.Equal(["Two", "Three", "One"], SongTitles(s));
        Press(Key.Down, KeyModifiers.Alt);   // already last: nothing
        Press(Key.Up, KeyModifiers.Alt);
        Assert.Equal(["Two", "One", "Three"], SongTitles(s));
        Press(Key.Up, KeyModifiers.None);    // a plain arrow only moves the selection
        Assert.Equal(["Two", "One", "Three"], SongTitles(s));
    }

    [AvaloniaFact]
    public async Task Dropping_a_song_on_another_row_moves_it_there()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");

        Assert.Equal("concert-song:0", s.View.DragPayload(0));
        Assert.True(s.View.DropSong(2, "concert-song:0"));
        Assert.Equal(["Two", "Three", "One"], SongTitles(s));
        Assert.True(s.View.DropSong(0, "concert-song:2"));
        Assert.Equal(["One", "Two", "Three"], SongTitles(s));

        Assert.False(s.View.DropSong(1, "concert-song:1"));   // onto itself
        Assert.False(s.View.DropSong(1, "slot:3"));            // not ours (a pedal slot dragged from the library)
        Assert.False(s.View.DropSong(1, "concert-song:9"));
        Assert.False(s.View.DropSong(7, "concert-song:0"));
        Assert.Equal(["One", "Two", "Three"], SongTitles(s));
    }

    [AvaloniaFact]
    public async Task Rows_accept_drops_and_show_the_grab_cursor()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two"));
        await Edit(s, "set.json");
        Assert.All(SongRows(s), row =>
        {
            Assert.True(DragDrop.GetAllowDrop(row));
            Assert.True(DragCursor.IsApplied(row));
        });
    }

    [AvaloniaFact]
    public async Task Pressing_a_row_and_moving_past_the_threshold_starts_the_drag_of_that_song()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "02-Two", "03-Three"));
        await Edit(s, "set.json");
        var started = new List<int>();
        s.View.BeginDrag = (_, index) => { started.Add(index); return Task.CompletedTask; };
        var row = SongRows(s)[1];
        var title = Named<TextBlock>(row, "SongTitle");
        var at = title.TranslatePoint(new Point(4, 4), s.Window)!.Value;

        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseMove(at + new Vector(1, 1), RawInputModifiers.LeftMouseButton);     // below the threshold: still a click
        Assert.Empty(started);
        s.Window.MouseMove(at + new Vector(0, ConcertsAreaView.DragThreshold + 6), RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(at + new Vector(0, ConcertsAreaView.DragThreshold + 6), MouseButton.Left);

        Assert.Equal([1], started);
    }

    // ---------- editor: sections ----------

    [AvaloniaFact]
    public async Task A_song_without_sections_shows_its_default_scenes_and_offers_nothing_to_reset()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "03-Three"));
        await Edit(s, "set.json");
        Select(s, 0);

        var rows = All<Border>(s.View, "SectionRow");
        Assert.Equal(["Verse", "Chorus", "C"], rows.Select(r => Named<TextBox>(r, "SectionLabel").Text));
        Assert.Equal(["A", "B", "C"], rows.Select(r => Named<ComboBox>(r, "SectionScene").SelectedItem as string));
        Assert.Contains("por defecto", Joined(Named<Control>(s.View, "SectionsNote")));
        Assert.False(Named<Button>(s.View, "SectionsReset").IsEnabled);

        Select(s, 1);
        var base3 = Assert.Single(All<Border>(s.View, "SectionRow"));
        Assert.Equal("BASE", Named<ComboBox>(base3, "SectionScene").SelectedItem as string);
    }

    [AvaloniaFact]
    public async Task Editing_sections_builds_the_concerts_own_order_from_that_songs_scenes_only()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        Select(s, 0);

        var first = All<Border>(s.View, "SectionRow")[0];
        var scenes = Named<ComboBox>(first, "SectionScene");
        Assert.Equal(["BASE", "A", "B", "C"], scenes.Items.OfType<string>());   // BASE plus the song's own scenes, never a scene it lacks
        scenes.SelectedItem = "BASE";
        Named<TextBox>(All<Border>(s.View, "SectionRow")[0], "SectionLabel").Text = "Intro";
        Assert.True(Named<Button>(s.View, "SectionsReset").IsEnabled);
        Assert.DoesNotContain("por defecto", Joined(Named<Control>(s.View, "SectionsNote")));

        Click(Named<Button>(All<Border>(s.View, "SectionRow")[2], "SectionUp"));
        Click(Named<Button>(All<Border>(s.View, "SectionRow")[0], "SectionRemove"));
        Click(Named<Button>(s.View, "SectionAdd"));
        var rows = All<Border>(s.View, "SectionRow");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["C", "B", "BASE"], rows.Select(r => Named<ComboBox>(r, "SectionScene").SelectedItem as string));   // the added row takes the first scene not used yet

        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);
        var sections = s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["songs"]![0]!["sections"]!.AsArray();
        Assert.Equal(3, sections.Count);
        Assert.Equal(["C", "B", "BASE"], sections.Select(x => (string?)x!["scene"]));
    }

    [AvaloniaFact]
    public async Task Sections_can_be_reordered_and_the_reset_returns_to_the_songs_own_scenes()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        Select(s, 0);

        Click(Named<Button>(All<Border>(s.View, "SectionRow")[0], "SectionDown"));
        Assert.Equal(["Chorus", "Verse", "C"], All<Border>(s.View, "SectionRow").Select(r => Named<TextBox>(r, "SectionLabel").Text));
        Assert.Equal(["B", "A", "C"], All<Border>(s.View, "SectionRow").Select(r => Named<ComboBox>(r, "SectionScene").SelectedItem as string));

        Click(Named<Button>(s.View, "SectionsReset"));
        Assert.Equal(["A", "B", "C"], All<Border>(s.View, "SectionRow").Select(r => Named<ComboBox>(r, "SectionScene").SelectedItem as string));
        Assert.False(Named<Button>(s.View, "SectionsReset").IsEnabled);
        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);
        Assert.False(s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["songs"]![0]!.AsObject().ContainsKey("sections"));
    }

    [AvaloniaFact]
    public async Task An_empty_section_label_is_reported_with_ConcertFiles_text()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "02-Two"));
        await Edit(s, "set.json");
        Select(s, 0);
        Named<TextBox>(All<Border>(s.View, "SectionRow")[0], "SectionLabel").Text = "  ";
        Assert.Equal("songs[0]: sections[0]: label must be 1-40 characters", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.False(Named<Button>(s.View, "ConcertSave").IsEnabled);
    }

    [AvaloniaFact]
    public async Task A_song_that_is_gone_from_its_file_is_flagged_and_validation_says_so()
    {
        var s = Open(repo => repo.Write("gone.json", """{ "name": "Gone", "firstSlot": "01-A", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "Vanished" } ] }"""));
        await Edit(s, "gone.json");
        Assert.Equal("songs[0]: song \"Vanished\" not found in \"presets/songs/demo.json\"", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Assert.Equal(["Vanished"], SongTitles(s));
        Assert.Contains("no encontrada", Joined(SongRows(s)[0]));
        Select(s, 0);
        Assert.Contains("no está", Joined(Named<Control>(s.View, "SongDetail")));
    }

    // ---------- editor: name, leaving, saving ----------

    [AvaloniaFact]
    public async Task Changing_the_name_in_the_editor_marks_unsaved_and_saving_moves_the_file()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        Assert.DoesNotContain("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);
        Named<TextBox>(s.View, "ConcertName").Text = "Set renamed";
        Assert.Contains("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);

        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);

        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "set-renamed.json")));
        Assert.False(File.Exists(Path.Combine(s.Repo.Concerts, "set.json")));
        Assert.DoesNotContain("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);
    }

    [AvaloniaFact]
    public async Task Saving_over_another_concerts_file_is_refused_and_leaves_both_untouched()
    {
        var s = Open(repo => { repo.WriteValid("set.json", "Set", "01-One"); repo.WriteValid("taken.json", "Taken", "02-Two"); });
        string takenBefore = File.ReadAllText(Path.Combine(s.Repo.Concerts, "taken.json"));
        await Edit(s, "set.json");
        Named<TextBox>(s.View, "ConcertName").Text = "Taken";

        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);

        Assert.Equal(takenBefore, File.ReadAllText(Path.Combine(s.Repo.Concerts, "taken.json")));
        Assert.True(File.Exists(Path.Combine(s.Repo.Concerts, "set.json")));
        Assert.Contains("taken.json", Named<TextBlock>(s.View, "AreaStatus").Text);
        Assert.Contains("(sin guardar)", Named<TextBlock>(s.View, "AreaSubtitle").Text);
    }

    [AvaloniaFact]
    public async Task Leaving_with_unsaved_changes_asks_and_a_no_keeps_the_editor()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        Assert.True(await s.View.CanLeaveAsync());   // nothing changed: no question
        Assert.Empty(s.Confirmed);

        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "30-A";
        s.Confirms = false;
        Assert.False(await s.View.CanLeaveAsync());
        Assert.Contains("Set", Assert.Single(s.Confirmed));
        s.Confirms = true;
        Assert.True(await s.View.CanLeaveAsync());

        // the same question guards "back to the list"
        s.Confirmed.Clear();
        s.Confirms = false;
        Click(Named<Button>(s.View, "ConcertBack"));
        await Settle(s);
        Assert.NotNull(Find<TextBox>(s.View, "ConcertName"));
        s.Confirms = true;
        Click(Named<Button>(s.View, "ConcertBack"));
        await Settle(s);
        Assert.Null(Find<TextBox>(s.View, "ConcertName"));
        Assert.Equal("presets/concerts", Named<TextBlock>(s.View, "AreaSubtitle").Text!.Split(" · ")[0]);
        Assert.Equal("20-A", (string?)s.Repo.Read(Path.Combine(s.Repo.Concerts, "set.json"))["firstSlot"]);   // discarded
    }

    // ---------- load into the pedal ----------

    [AvaloniaFact]
    public async Task Load_is_disabled_offline_with_a_hint_and_calls_the_host_when_connected()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"));
        await Edit(s, "set.json");
        var load = Named<Button>(s.View, "ConcertLoad");
        Assert.False(load.IsEnabled);
        Assert.Contains("Conecta la GP-200", Named<TextBlock>(s.View, "ConcertLoadHint").Text);
        Assert.Contains("Conecta la GP-200", ToolTip.GetTip(load) as string);

        s.Host.Connected = true;
        s.View.RefreshConnection();
        Assert.True(load.IsEnabled);
        Assert.Equal("", Named<TextBlock>(s.View, "ConcertLoadHint").Text);

        Click(load);
        await Settle(s);

        Assert.Equal([Path.Combine(s.Repo.Concerts, "set.json")], s.Host.Loaded);
    }

    [AvaloniaFact]
    public async Task Load_needs_the_saved_valid_concert_and_says_what_is_missing()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One"), connected: true);
        await Edit(s, "set.json");
        var load = Named<Button>(s.View, "ConcertLoad");
        Assert.True(load.IsEnabled);

        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "30-A";   // edited, not saved: the pedal would get the old file
        Assert.False(load.IsEnabled);
        Assert.Contains("Guarda", Named<TextBlock>(s.View, "ConcertLoadHint").Text);

        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "nonsense";
        Assert.False(load.IsEnabled);
        Assert.Contains("no es válido", Named<TextBlock>(s.View, "ConcertLoadHint").Text);

        Named<TextBox>(s.View, "ConcertFirstSlot").Text = "30-A";
        Click(Named<Button>(s.View, "ConcertSave"));
        await Settle(s);
        Assert.True(load.IsEnabled);
        Assert.Empty(s.Host.Loaded);
    }

    [AvaloniaFact]
    public async Task The_list_can_load_the_selected_valid_concert_when_connected()
    {
        var s = Open(repo =>
        {
            repo.WriteValid("good.json", "Good");
            repo.Write("bad.json", """{ "name": "Bad", "songs": [] }""");
        }, connected: true);
        s.View.Reload();
        var load = Named<Button>(s.View, "ConcertListLoad");
        Assert.False(load.IsEnabled);   // nothing selected

        ItemOf(ListRows(s).Single(r => Joined(r).Contains("Bad"))).IsSelected = true;
        Assert.False(load.IsEnabled);   // invalid
        ItemOf(ListRows(s).Single(r => Joined(r).Contains("Good"))).IsSelected = true;
        Assert.True(load.IsEnabled);
        Click(load);
        await Settle(s);
        Assert.Equal([Path.Combine(s.Repo.Concerts, "good.json")], s.Host.Loaded);

        s.Host.Connected = false;
        s.View.RefreshConnection();
        Assert.False(load.IsEnabled);
    }

    [AvaloniaFact]
    public async Task A_failing_host_load_is_reported_in_the_status_and_does_not_crash()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set"), connected: true);
        s.View.Host = new ThrowingHost(s.Host);
        await Edit(s, "set.json");
        Click(Named<Button>(s.View, "ConcertLoad"));
        await Settle(s);
        Assert.Contains("boom", Named<TextBlock>(s.View, "AreaStatus").Text);
    }

    sealed class ThrowingHost(FakeHost inner) : IConcertsHost
    {
        public string? RepoRoot => inner.RepoRoot;
        public bool Connected => inner.Connected;
        public Task LoadConcertAsync(string path) => throw new InvalidOperationException("boom");
    }

    // ---------- the area reads only the repository ----------

    [AvaloniaFact]
    public void Reload_picks_up_a_concert_added_from_outside()
    {
        var s = Open();
        Assert.Empty(ListRows(s));
        s.Repo.WriteValid("late.json", "Late");
        Click(Named<Button>(s.View, "ConcertsReload"));
        Assert.Contains("Late", Joined(Assert.Single(ListRows(s))));
    }

    // ---------- language ----------

    [AvaloniaFact]
    public async Task The_whole_area_is_translated_to_English()
    {
        var s = Open(repo => repo.WriteValid("set.json", "Set", "01-One", "03-Three"), language: "en");

        Assert.Equal("Concerts", Named<TextBlock>(s.View, "AreaTitle").Text);
        Assert.Contains("2 songs", Joined(Assert.Single(ListRows(s))));
        string[] names = ["ConcertNew", "ConcertEdit", "ConcertRename", "ConcertDelete", "ConcertListLoad"];
        Assert.Equal(["New concert", "Edit", "Rename", "Delete", "Load into the GP-200"], names.Select(n => Joined(Named<Button>(s.View, n))));

        await Edit(s, "set.json");
        Assert.Equal("Valid concert: 2 songs.", Named<TextBlock>(s.View, "ConcertValidation").Text);
        Select(s, 0);
        Assert.Contains("Add songs", Joined(Named<Button>(s.View, "ConcertAddSongs")));
        Assert.Contains("Save", Joined(Named<Button>(s.View, "ConcertSave")));
        Assert.Contains("Load into the GP-200", Joined(Named<Button>(s.View, "ConcertLoad")));
        Assert.Equal("Connect the GP-200 to load the concert.", Named<TextBlock>(s.View, "ConcertLoadHint").Text);
        Assert.Equal("Automatic: 20-A", Named<TextBox>(s.View, "SongSlot").Watermark);
        Assert.Contains("(default)", Joined(Named<Control>(s.View, "SectionsNote")));
        var detail = Joined(Named<Control>(s.View, "SongDetail"));
        Assert.Contains("Notes", detail);
        Assert.Contains("SCENES", detail);
        var everything = Joined(s.View);
        foreach (var spanish in new[] { "canciones", "Guardar", "Cargar", "Notas", "Secciones", "Nuevo", "Volver", "Quitar", "Subir" })
            Assert.DoesNotContain(spanish, everything);
        Assert.Equal("Move song up", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(SongRows(s)[1], "SongUp")));
    }

    [Fact]
    public void Every_Concerts_string_has_a_different_English_text()
    {
        foreach (var (spanish, english) in MacText.ConcertsCatalogForTest)
        {
            Assert.False(string.IsNullOrWhiteSpace(english), spanish);
            Assert.NotEqual(spanish, english);
        }
        Assert.NotEmpty(MacText.ConcertsCatalogForTest);
    }

    // ---------- dialogs ----------

    [AvaloniaFact]
    public async Task The_name_dialog_blocks_an_invalid_name_and_returns_a_valid_one()
    {
        MacText.SetLanguage("es", persist: false);
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertNameDialog("Renombrar concierto", "Uno", name => name.Trim() == "Dos" ? "ya existe" : null);
        var shown = dialog.ShowDialog(owner);

        Assert.Equal("Uno", dialog.NameBox.Text);
        Assert.True(dialog.OkButton.IsEnabled);
        dialog.NameBox.Text = "Dos";
        Assert.False(dialog.OkButton.IsEnabled);
        Assert.Equal("ya existe", dialog.ErrorText.Text);
        dialog.NameBox.Text = "  ";
        Assert.False(dialog.OkButton.IsEnabled);
        dialog.NameBox.Text = "Tres";
        Assert.True(dialog.OkButton.IsEnabled);
        Assert.Equal("4 / 64", dialog.CountText.Text);
        Click(dialog.OkButton);
        await shown;
        Assert.Equal("Tres", dialog.Result);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task The_confirm_dialog_is_true_only_for_its_confirm_button()
    {
        MacText.SetLanguage("es", persist: false);
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();

        var no = new ConcertConfirmDialog("Eliminar concierto", "¿Eliminar \u00abX\u00bb?", "Eliminar");
        var shownNo = no.ShowDialog(owner);
        Assert.Contains("danger", no.OkButton.Classes);
        Assert.Equal("Eliminar", no.OkButton.Content);
        Click(no.CancelButton);
        await shownNo;
        Assert.False(no.Confirmed);

        var yes = new ConcertConfirmDialog("Eliminar concierto", "¿Eliminar?", "Eliminar");
        var shownYes = yes.ShowDialog(owner);
        Click(yes.OkButton);
        await shownYes;
        Assert.True(yes.Confirmed);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task The_song_picker_lists_the_files_and_returns_the_chosen_songs_in_list_order()
    {
        MacText.SetLanguage("es", persist: false);
        using var repo = new ConcertRepo();
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertSongPicker(new ConcertCatalog(repo.Root));
        var shown = dialog.ShowDialog(owner);

        Assert.Equal(["demo.json", "other.json"], dialog.FileBox.Items.OfType<string>().Select(f => f.Split(" \u00b7 ")[0]));
        Assert.False(dialog.OkButton.IsEnabled);
        var items = dialog.SongList.Items.OfType<ListBoxItem>().ToList();
        Assert.Equal(["01-One", "02-Two", "03-Three"], items.Select(i => ((CatalogSong)i.Tag!).File));
        foreach (var item in items.Where(i => ((CatalogSong)i.Tag!).File is "03-Three" or "01-One")) item.IsSelected = true;
        Assert.True(dialog.OkButton.IsEnabled);
        Click(dialog.OkButton);
        await shown;

        Assert.Equal(["01-One", "03-Three"], dialog.Result.Select(p => p.Song));
        Assert.All(dialog.Result, p => Assert.Equal("presets/songs/demo.json", p.SongsFile));
        owner.Close();
    }

    [AvaloniaFact]
    public async Task The_song_picker_follows_the_selected_file_and_cancel_returns_nothing()
    {
        MacText.SetLanguage("es", persist: false);
        using var repo = new ConcertRepo();
        var owner = new Window { Width = 400, Height = 300 };
        owner.Show();
        var dialog = new ConcertSongPicker(new ConcertCatalog(repo.Root));
        var shown = dialog.ShowDialog(owner);

        dialog.FileBox.SelectedIndex = 1;
        var four = Assert.Single(dialog.SongList.Items.OfType<ListBoxItem>());
        Assert.Equal("10-Four", ((CatalogSong)four.Tag!).File);
        four.IsSelected = true;
        Click(dialog.CancelButton);
        await shown;

        Assert.Empty(dialog.Result);
        owner.Close();
    }
}
