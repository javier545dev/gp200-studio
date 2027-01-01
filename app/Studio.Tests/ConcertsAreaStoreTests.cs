using System.Text.Json.Nodes;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T3 / S4: the UI-free half of the "Conciertos" area (Studio/Concerts): listing the concert files with their
/// validity, validating with ConcertFile (same texts), saving without ever overwriting another concert, rename, delete, reordering and
/// the song library. Temp repositories only; no MIDI.
/// </summary>
public sealed class ConcertsAreaStoreTests
{
    const string Demo = "presets/songs/demo.json";

    static DraftSong Song(string key, string? slot = null) => new(Demo, key) { Slot = slot ?? "" };

    // ---------- listing (S4: list concerts with name, songs and the validity error) ----------

    [Fact]
    public void The_repository_example_concert_lists_as_valid_with_its_five_songs()
    {
        string? root = ConcertRepo.RealRoot();
        Assert.NotNull(root);
        var example = new ConcertStore(root!).List().Single(c => Path.GetFileName(c.Path) == "example.json");
        Assert.Equal("The 1975 example set", example.Name);
        Assert.Equal(5, example.Songs);
        Assert.Null(example.Error);
    }

    [Fact]
    public void The_list_gives_name_song_count_and_the_validation_error_of_each_file()
    {
        using var repo = new ConcertRepo();
        repo.WriteValid("b-valid.json", "Bravo", "01-One", "02-Two", "03-Three");
        repo.Write("a-missing.json", """{ "name": "Alpha", "firstSlot": "20-A", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "Nope" } ] }""");
        repo.Write("c-broken.json", "{ not json");
        repo.Write("d-shape.json", """[1, 2]""");
        File.WriteAllText(Path.Combine(repo.Concerts, "notes.txt"), "not a concert");

        var list = new ConcertStore(repo.Root).List();

        Assert.Equal(["Alpha", "Bravo", "c-broken", "d-shape"], list.Select(c => c.Name));
        var alpha = list[0];
        Assert.Equal(1, alpha.Songs);
        Assert.Equal("songs[0]: song \"Nope\" not found in \"presets/songs/demo.json\"", alpha.Error);
        Assert.Equal(3, list[1].Songs);
        Assert.Null(list[1].Error);
        Assert.StartsWith("the file is not valid JSON", list[2].Error);
        Assert.Equal("expected a JSON object", list[3].Error);
        Assert.All(list, c => Assert.Equal(Path.Combine(repo.Concerts, Path.GetFileName(c.Path)), c.Path));
    }

    [Fact]
    public void A_missing_concerts_folder_is_an_empty_list_and_is_created_only_by_saving()
    {
        using var repo = new ConcertRepo();
        Directory.Delete(repo.Concerts);
        var store = new ConcertStore(repo.Root);
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(repo.Concerts));

        var draft = ConcertDraft.Empty("First");
        draft.FirstSlot = "01-A";
        draft.Songs.Add(Song("01-One"));
        string path = store.Save(draft);

        Assert.True(File.Exists(path));
        Assert.Single(store.List());
    }

    // ---------- validation with ConcertFile (same texts) ----------

    [Fact]
    public void Validation_reports_the_exact_ConcertFile_errors()
    {
        using var repo = new ConcertRepo();
        var store = new ConcertStore(repo.Root);

        var none = ConcertDraft.Empty("Empty");
        Assert.Equal("songs has 0 entries (1..100 allowed)", Assert.Throws<ConcertException>(() => store.Validate(none)).Message);

        var noSlot = ConcertDraft.Empty("No slot");
        noSlot.Songs.Add(Song("01-One"));
        Assert.Equal("songs[0]: no slot and the concert has no firstSlot", Assert.Throws<ConcertException>(() => store.Validate(noSlot)).Message);

        var twice = ConcertDraft.Empty("Twice");
        twice.Songs.Add(Song("01-One", "20-A"));
        twice.Songs.Add(Song("02-Two", "20-A"));
        Assert.Equal("songs[1]: slot 20-A is already used by songs[0]", Assert.Throws<ConcertException>(() => store.Validate(twice)).Message);

        var badSlot = ConcertDraft.Empty("Bad slot");
        badSlot.Songs.Add(Song("01-One", "99-Z"));
        Assert.Equal("songs[0]: slot must be \"01-A\"..\"64-D\" or a whole number 0..255", Assert.Throws<ConcertException>(() => store.Validate(badSlot)).Message);

        var badScene = ConcertDraft.Empty("Bad scene");
        badScene.Songs.Add(new DraftSong(Demo, "02-Two") { Slot = "01-A", Sections = [new DraftSection("Solo", "C")] });
        Assert.Equal("songs[0]: sections[0]: scene C is not in song \"02-Two\" (scenes: BASE, A)", Assert.Throws<ConcertException>(() => store.Validate(badScene)).Message);

        var longName = ConcertDraft.Empty(new string('x', 65));
        longName.Songs.Add(Song("01-One", "01-A"));
        Assert.Equal("name must be 1-64 characters", Assert.Throws<ConcertException>(() => store.Validate(longName)).Message);

        var outside = ConcertDraft.Empty("Outside");
        outside.Songs.Add(new DraftSong("presets/songs/../x.json", "01-One") { Slot = "01-A" });
        Assert.StartsWith("songs[0]: songsFile \"presets/songs/../x.json\" must be a .json file inside presets/songs/", Assert.Throws<ConcertException>(() => store.Validate(outside)).Message);
    }

    [Fact]
    public void A_valid_draft_resolves_automatic_slots_from_firstSlot_and_default_sections()
    {
        using var repo = new ConcertRepo();
        var draft = ConcertDraft.Empty("Plan");
        draft.FirstSlot = "20-A";
        draft.Songs.Add(Song("01-One"));
        draft.Songs.Add(Song("02-Two", "30-C"));
        draft.Songs.Add(Song("03-Three"));

        var plan = new ConcertStore(repo.Root).Validate(draft);

        Assert.Equal(["20-A", "30-C", "20-B"], plan.Songs.Select(s => s.Position));
        Assert.Equal(["A", "B", "C"], plan.Songs[0].Sections.Select(s => s.Scene));
        Assert.Equal(["Verse", "Chorus", "C"], plan.Songs[0].Sections.Select(s => s.Label));
        Assert.Equal("BASE", Assert.Single(plan.Songs[2].Sections).Scene);
    }

    // ---------- save (never overwrites another concert) ----------

    [Fact]
    public void Saving_a_new_concert_writes_presets_concerts_slug_json_that_ConcertFile_reads_back()
    {
        using var repo = new ConcertRepo();
        var store = new ConcertStore(repo.Root);
        var draft = ConcertDraft.Empty("  Ñandú Tour: Sala 1  ");
        draft.FirstSlot = "20a";
        draft.Songs.Add(new DraftSong(Demo, "01-One") { Notes = "Count in", Sections = [new DraftSection(" Intro ", "base"), new DraftSection("Go", "a")] });
        draft.Songs.Add(new DraftSong(Demo, "02-Two") { Slot = "81" });

        string path = store.Save(draft);

        Assert.Equal(Path.Combine(repo.Concerts, "nandu-tour-sala-1.json"), path);
        var json = repo.Read(path);
        Assert.Equal("Ñandú Tour: Sala 1", (string?)json["name"]);
        Assert.Equal("20-A", (string?)json["firstSlot"]);                       // canonical position, not what was typed
        var songs = json["songs"]!.AsArray();
        Assert.Equal("21-B", (string?)songs[1]!["slot"]);                       // 81 -> "21-B"
        Assert.False(songs[0]!.AsObject().ContainsKey("slot"));                 // automatic stays automatic
        Assert.Equal("Count in", (string?)songs[0]!["notes"]);
        Assert.Equal(["BASE", "A"], songs[0]!["sections"]!.AsArray().Select(s => (string?)s!["scene"]));
        Assert.Equal("Intro", (string?)songs[0]!["sections"]![0]!["label"]);
        Assert.False(songs[1]!.AsObject().ContainsKey("sections"));             // default sections are not copied into the file
        Assert.EndsWith("\n", File.ReadAllText(path));
        var plan = ConcertFile.Load(path, repo.Root);
        Assert.Equal(["20-A", "21-B"], plan.Songs.Select(s => s.Position));
        Assert.Empty(Directory.GetFiles(repo.Concerts, "*.tmp*"));
    }

    [Fact]
    public void Saving_refuses_an_invalid_draft_and_writes_nothing()
    {
        using var repo = new ConcertRepo();
        var store = new ConcertStore(repo.Root);
        var draft = ConcertDraft.Empty("Broken");
        draft.Songs.Add(Song("01-One"));   // no slot and no firstSlot

        var error = Assert.Throws<ConcertException>(() => store.Save(draft));

        Assert.Equal("songs[0]: no slot and the concert has no firstSlot", error.Message);
        Assert.Empty(Directory.GetFiles(repo.Concerts));
    }

    [Fact]
    public void A_new_concert_never_overwrites_another_concerts_file()
    {
        using var repo = new ConcertRepo();
        string existing = repo.WriteValid("tour.json", "Tour", "03-Three");
        string before = File.ReadAllText(existing);
        var store = new ConcertStore(repo.Root);
        var draft = ConcertDraft.Empty("TOUR");   // same slug, different concert
        draft.FirstSlot = "01-A";
        draft.Songs.Add(Song("01-One"));

        var error = Assert.Throws<ConcertStoreException>(() => store.Save(draft));

        Assert.Contains("tour.json", error.Message);
        Assert.Equal(before, File.ReadAllText(existing));
        Assert.Single(Directory.GetFiles(repo.Concerts));
    }

    [Fact]
    public void Editing_a_concert_saves_in_place_and_a_new_name_moves_the_file_unless_it_is_taken()
    {
        using var repo = new ConcertRepo();
        string path = repo.WriteValid("set.json", "Set list", "01-One");
        string other = repo.WriteValid("taken.json", "Taken", "02-Two");
        var store = new ConcertStore(repo.Root);

        var draft = store.Read(path);
        draft.Songs.Add(Song("03-Three"));
        Assert.Equal(path, store.Save(draft));   // file name is not the name: "set.json" stays
        Assert.Equal(2, repo.Read(path)["songs"]!.AsArray().Count);

        draft.Name = "Taken";
        Assert.Throws<ConcertStoreException>(() => store.Save(draft));
        Assert.True(File.Exists(path));
        Assert.Contains("Taken", File.ReadAllText(other));

        draft.Name = "Renamed set";
        string moved = store.Save(draft);
        Assert.Equal(Path.Combine(repo.Concerts, "renamed-set.json"), moved);
        Assert.False(File.Exists(path));
        Assert.Equal("Renamed set", (string?)repo.Read(moved)["name"]);
    }

    [Fact]
    public void Reading_keeps_what_the_file_says_even_when_it_does_not_validate()
    {
        using var repo = new ConcertRepo();
        string path = repo.Write("half.json", """
            { "name": "Half", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "Gone", "slot": "02-B", "notes": "n",
              "sections": [ { "label": "L", "scene": "A" } ] } ] }
            """);

        var draft = new ConcertStore(repo.Root).Read(path);

        Assert.Equal("Half", draft.Name);
        var song = Assert.Single(draft.Songs);
        Assert.Equal(("Gone", "02-B", "n"), (song.Song, song.Slot, song.Notes));
        Assert.Equal("L", Assert.Single(song.Sections!).Label);
    }

    // ---------- rename and delete ----------

    [Fact]
    public void Rename_changes_the_name_and_moves_the_file_keeping_the_rest_of_the_content()
    {
        using var repo = new ConcertRepo();
        string path = repo.WriteValid("old.json", "Old name", "01-One", "02-Two");
        var store = new ConcertStore(repo.Root);

        string moved = store.Rename(path, "New name");

        Assert.Equal(Path.Combine(repo.Concerts, "new-name.json"), moved);
        Assert.False(File.Exists(path));
        var json = repo.Read(moved);
        Assert.Equal("New name", (string?)json["name"]);
        Assert.Equal("20-A", (string?)json["firstSlot"]);
        Assert.Equal(2, json["songs"]!.AsArray().Count);
    }

    [Fact]
    public void Rename_refuses_a_taken_file_and_a_name_outside_1_to_64_characters()
    {
        using var repo = new ConcertRepo();
        string a = repo.WriteValid("a.json", "A");
        string b = repo.WriteValid("b-two.json", "B two");
        string before = File.ReadAllText(a);
        var store = new ConcertStore(repo.Root);

        Assert.Throws<ConcertStoreException>(() => store.Rename(a, "B Two"));
        Assert.Equal("name must be 1-64 characters", Assert.Throws<ConcertException>(() => store.Rename(a, "   ")).Message);
        Assert.Equal("name must be 1-64 characters", Assert.Throws<ConcertException>(() => store.Rename(a, new string('z', 65))).Message);
        Assert.Equal(before, File.ReadAllText(a));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Rename_works_on_a_concert_that_does_not_validate_and_a_case_only_change_keeps_the_file()
    {
        using var repo = new ConcertRepo();
        string path = repo.Write("half.json", """{ "name": "Half", "songs": [] }""");
        var store = new ConcertStore(repo.Root);

        Assert.Equal(Path.Combine(repo.Concerts, "whole.json"), store.Rename(path, "Whole"));
        string same = store.Rename(Path.Combine(repo.Concerts, "whole.json"), "WHOLE");
        Assert.Equal(Path.Combine(repo.Concerts, "whole.json"), same);
        Assert.Equal("WHOLE", (string?)repo.Read(same)["name"]);
    }

    [Fact]
    public void Delete_removes_only_that_concert_file()
    {
        using var repo = new ConcertRepo();
        string a = repo.WriteValid("a.json", "A");
        string b = repo.WriteValid("b.json", "B");
        new ConcertStore(repo.Root).Delete(a);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Delete_and_rename_refuse_paths_outside_the_concerts_folder()
    {
        using var repo = new ConcertRepo();
        string elsewhere = Path.Combine(repo.Songs, "demo.json");
        var store = new ConcertStore(repo.Root);
        Assert.Throws<ConcertStoreException>(() => store.Delete(elsewhere));
        Assert.Throws<ConcertStoreException>(() => store.Rename(elsewhere, "X"));
        Assert.True(File.Exists(elsewhere));
    }

    [Theory]
    [InlineData("The 1975 example set", "the-1975-example-set")]
    [InlineData("  Ñandú / Tour: Sala #1!  ", "nandu-tour-sala-1")]
    [InlineData("¡¡¡", "concierto")]
    [InlineData("A", "a")]
    public void The_file_name_is_a_plain_lowercase_slug_of_the_name(string name, string slug) => Assert.Equal(slug, ConcertStore.Slug(name));

    [Fact]
    public void A_long_name_still_makes_a_short_file_name()
    {
        Assert.True(ConcertStore.Slug(new string('a', 64)).Length <= 64);
        Assert.Equal(ConcertStore.Slug("a b"), ConcertStore.Slug("a   b"));
    }

    // ---------- the draft ----------

    [Fact]
    public void The_draft_moves_a_song_to_a_position_and_ignores_no_ops_and_out_of_range()
    {
        var draft = ConcertDraft.Empty("Order");
        foreach (var key in new[] { "A", "B", "C", "D" }) draft.Songs.Add(Song(key));

        Assert.True(draft.Move(0, 2));
        Assert.Equal(["B", "C", "A", "D"], draft.Songs.Select(s => s.Song));
        Assert.True(draft.Move(3, 0));
        Assert.Equal(["D", "B", "C", "A"], draft.Songs.Select(s => s.Song));
        Assert.False(draft.Move(1, 1));
        Assert.False(draft.Move(-1, 2));
        Assert.False(draft.Move(0, 4));
        Assert.Equal(["D", "B", "C", "A"], draft.Songs.Select(s => s.Song));
    }

    [Fact]
    public void The_draft_knows_when_it_changed_since_it_was_read_or_saved()
    {
        using var repo = new ConcertRepo();
        string path = repo.WriteValid("d.json", "D", "01-One");
        var store = new ConcertStore(repo.Root);
        var draft = store.Read(path);
        Assert.False(draft.Dirty);
        draft.Songs[0].Notes = "x";
        Assert.True(draft.Dirty);
        store.Save(draft);
        Assert.False(draft.Dirty);
        Assert.True(ConcertDraft.Empty("New").Dirty == false);   // nothing typed yet
    }

    // ---------- the song library ----------

    [Fact]
    public void The_catalog_lists_the_songs_files_with_their_scenes_and_skips_unreadable_ones()
    {
        using var repo = new ConcertRepo();
        File.WriteAllText(Path.Combine(repo.Songs, "broken.json"), "{ nope");
        Directory.CreateDirectory(Path.Combine(repo.Songs, "ai"));
        File.WriteAllText(Path.Combine(repo.Songs, "ai", "draft.json"), """{ "author": "x", "songs": [ { "file": "99-Draft", "name": "D", "song": "Draft" } ] }""");
        var catalog = new ConcertCatalog(repo.Root);

        var files = catalog.Files();

        Assert.Equal(["presets/songs/demo.json", "presets/songs/other.json"], files.Select(f => f.Path));
        var one = files[0].Songs[0];
        Assert.Equal(("01-One", "One"), (one.File, one.Title));
        Assert.Equal(["A:Verse", "B:Chorus", "C:C"], one.Scenes.Select(s => $"{s.Id}:{s.Label}"));
        Assert.Empty(files[0].Songs[2].Scenes);
        Assert.Equal(["BASE"], files[0].Songs[2].DefaultSections.Select(s => s.Scene));
        Assert.Equal("02-Two", catalog.Find("presets/songs/demo.json", "two")!.File);
        Assert.Null(catalog.Find("presets/songs/demo.json", "Nope"));
        Assert.Null(catalog.Find("presets/songs/missing.json", "One"));
    }

    [Fact]
    public void The_repo_root_is_the_nearest_folder_with_presets_songs()
    {
        using var repo = new ConcertRepo();
        string deep = Directory.CreateDirectory(Path.Combine(repo.Root, "app", "Studio", "bin")).FullName;
        Assert.Equal(repo.Root, ConcertLocator.Find(deep));
        Assert.Equal(repo.Root, ConcertLocator.Find("/definitely/not/here", deep));
        Assert.Null(ConcertLocator.Find(Path.GetTempPath() + "gp200-no-repo-" + Guid.NewGuid()));
    }
}
