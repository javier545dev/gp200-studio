using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>Never read or write the user's real ~/Library/Application Support/GP200 Replica/tags.json from a test (live-studio-ideas T6, S7).</summary>
static class TagTestIsolation
{
    [ModuleInitializer]
    internal static void RedirectTagIndex() =>
        TagStore.DefaultPath = Path.Combine(Path.GetDirectoryName(TestLogIsolation.LogPath)!, "tags-default", TagStore.FileName);
}

/// <summary>
/// odd/tasks/live-studio-ideas.md T6, S7: the side index of preset tags (pedal slots and library files), headless:
/// no Avalonia here. The panel's use of it is in <see cref="TagPanelTests"/>.
/// </summary>
[Collection("UiLanguage")]
public sealed class TagStoreTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-tags-").FullName;
    string IndexPath => Path.Combine(folder, "tags.json");
    public void Dispose() { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // ---------- predefined tags: stable ids, shown translated ----------

    [Fact]
    public void The_six_predefined_tags_have_stable_ids_and_are_shown_in_the_current_language()
    {
        var store = new TagStore(IndexPath);
        Assert.Equal(["clean", "crunch", "lead", "metal", "ambient", "favorite"], store.AllTags().Select(t => t.Id));
        Assert.All(store.AllTags(), t => Assert.False(t.Custom));

        MacText.SetLanguage("es", persist: false);
        Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorito"], store.AllTags().Select(t => t.Label));
        try
        {
            MacText.SetLanguage("en", persist: false);
            Assert.Equal(["Clean", "Crunch", "Lead", "Metal", "Ambient", "Favorite"], store.AllTags().Select(t => t.Label));
            Assert.Equal("Favorite", store.Label(TagStore.Favorite));
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [Fact]
    public void The_id_is_what_is_stored_so_a_language_change_does_not_lose_tags()
    {
        var store = new TagStore(IndexPath);
        Assert.True(store.ToggleSlot(3, "Robbers", TagStore.Favorite));
        string json = File.ReadAllText(IndexPath);
        Assert.Contains("\"favorite\"", json);
        Assert.DoesNotContain("Favorito", json);
        Assert.DoesNotContain("Favorite\"", json);
    }

    // ---------- add / remove on a slot and on a file ----------

    [Fact]
    public void A_slot_tag_is_added_and_removed_by_toggling_and_remembers_the_preset_name()
    {
        var store = new TagStore(IndexPath);
        Assert.Empty(store.SlotTags(5));

        Assert.True(store.ToggleSlot(5, "Chocolate", TagStore.Lead));
        Assert.True(store.ToggleSlot(5, "Chocolate", TagStore.Clean));
        Assert.Equal(["clean", "lead"], store.SlotTags(5)); // the list's own order, not the order they were added
        Assert.Equal("Chocolate", store.TaggedName(5));
        Assert.Empty(store.SlotTags(6)); // keyed by slot: the neighbour is untouched

        Assert.True(store.ToggleSlot(5, "Chocolate", TagStore.Lead));
        Assert.Equal(["clean"], store.SlotTags(5));
        Assert.True(store.ToggleSlot(5, "Chocolate", TagStore.Clean));
        Assert.Empty(store.SlotTags(5));
        Assert.Null(store.TaggedName(5)); // no tags left, nothing to remember
    }

    [Fact]
    public void A_file_tag_is_added_and_removed_by_toggling_and_files_are_independent()
    {
        var store = new TagStore(IndexPath);
        store.ToggleFile("/music/a.prst", TagStore.Metal);
        store.ToggleFile("/music/a.prst", TagStore.Favorite);
        store.ToggleFile("/music/b.prst", TagStore.Ambient);
        Assert.Equal(["metal", "favorite"], store.FileTags("/music/a.prst"));
        Assert.Equal(["ambient"], store.FileTags("/music/b.prst"));

        store.ToggleFile("/music/a.prst", TagStore.Metal);
        Assert.Equal(["favorite"], store.FileTags("/music/a.prst"));
        store.ToggleFile("/music/a.prst", TagStore.Favorite);
        Assert.Empty(store.FileTags("/music/a.prst"));
        Assert.Empty(store.FileTags("/music/never.prst"));
    }

    [Fact]
    public void An_unknown_tag_id_is_refused_and_nothing_is_written()
    {
        var store = new TagStore(IndexPath);
        Assert.False(store.ToggleSlot(1, "X", "nope"));
        store.ToggleFile("/a.prst", "nope");
        Assert.Empty(store.SlotTags(1));
        Assert.Empty(store.FileTags("/a.prst"));
        Assert.False(File.Exists(IndexPath));
    }

    // ---------- persistence ----------

    [Fact]
    public void Tags_custom_tags_and_remembered_names_survive_a_save_and_reload()
    {
        var first = new TagStore(IndexPath);
        string id = first.AddCustom("Ensayo")!;
        first.ToggleSlot(12, "Mi Preset", TagStore.Crunch);
        first.ToggleSlot(12, "Mi Preset", id);
        first.ToggleFile("/music/a.prst", id);

        var second = new TagStore(IndexPath);
        Assert.Equal(["crunch", id], second.SlotTags(12));
        Assert.Equal("Mi Preset", second.TaggedName(12));
        Assert.Equal([id], second.FileTags("/music/a.prst"));
        Assert.Equal("Ensayo", second.Label(id));
        Assert.Equal(7, second.AllTags().Count);
        // Only the index is written: no temporary file is left next to it.
        Assert.Equal(["tags.json"], Directory.GetFiles(folder).Select(Path.GetFileName));
        using var json = JsonDocument.Parse(File.ReadAllText(IndexPath));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void A_missing_index_starts_empty_without_a_backup_and_is_created_by_the_first_change()
    {
        var store = new TagStore(IndexPath);
        Assert.Empty(store.SlotTags(0));
        Assert.Null(store.LoadProblem);
        Assert.False(File.Exists(IndexPath));
        Assert.False(File.Exists(IndexPath + ".bak"));
        store.ToggleSlot(0, "A", TagStore.Clean);
        Assert.True(File.Exists(IndexPath));
    }

    // ---------- a slot tag is tied to the preset name it was made on ----------

    [Fact]
    public void A_renamed_preset_makes_the_slot_tag_stale_instead_of_moving_it()
    {
        var store = new TagStore(IndexPath);
        store.ToggleSlot(5, "Chocolate", TagStore.Lead);
        Assert.False(store.IsStale(5, "Chocolate"));
        Assert.False(store.IsStale(5, "Chocolate  ")); // the pedal pads names with spaces

        Assert.True(store.IsStale(5, "Robbers")); // something else now sits in the slot
        Assert.Equal(["lead"], store.SlotTags(5)); // still there, not moved, not dropped
        Assert.True(store.IsStale(5, "")); // the slot was cleared
        Assert.False(store.IsStale(6, "Whatever")); // no tags: nothing to be stale
        Assert.True(new TagStore(IndexPath).IsStale(5, "Robbers")); // and it is remembered across sessions
    }

    [Fact]
    public void A_stale_slot_refuses_new_tags_until_the_user_confirms_or_clears_it()
    {
        var store = new TagStore(IndexPath);
        store.ToggleSlot(5, "Chocolate", TagStore.Lead);

        Assert.False(store.ToggleSlot(5, "Robbers", TagStore.Clean)); // not silently mixed with the old preset's tags
        Assert.Equal(["lead"], store.SlotTags(5));

        store.ConfirmSlot(5, "Chocolate v2"); // "yes, it is still this preset"
        Assert.False(store.IsStale(5, "Chocolate v2"));
        Assert.Equal(["lead"], store.SlotTags(5));
        Assert.True(store.ToggleSlot(5, "Chocolate v2", TagStore.Clean));

        Assert.True(store.IsStale(5, "Other"));
        store.ClearSlot(5); // "no, drop them"
        Assert.Empty(store.SlotTags(5));
        Assert.False(store.IsStale(5, "Other"));
        Assert.True(store.ToggleSlot(5, "Other", TagStore.Metal));
    }

    // ---------- filter: every chosen tag must match ----------

    [Fact]
    public void The_filter_matches_only_what_has_all_the_chosen_tags()
    {
        var store = new TagStore(IndexPath);
        store.ToggleSlot(1, "A", TagStore.Clean);
        store.ToggleSlot(1, "A", TagStore.Favorite);
        store.ToggleSlot(2, "B", TagStore.Clean);
        store.ToggleSlot(3, "C", TagStore.Favorite);
        store.ToggleFile("/a.prst", TagStore.Clean);
        store.ToggleFile("/a.prst", TagStore.Favorite);
        store.ToggleFile("/b.prst", TagStore.Clean);

        string[] none = [], clean = [TagStore.Clean], both = [TagStore.Clean, TagStore.Favorite];
        Assert.True(store.SlotMatches(4, "untagged", none)); // no filter shows everything
        Assert.Equal([1, 2], Enumerable.Range(0, 6).Where(s => store.SlotMatches(s, new[] { "", "A", "B", "C", "", "" }[s], clean)));
        Assert.Equal([1], Enumerable.Range(0, 6).Where(s => store.SlotMatches(s, new[] { "", "A", "B", "C", "", "" }[s], both)));
        Assert.True(store.FileMatches("/a.prst", both));
        Assert.False(store.FileMatches("/b.prst", both));
        Assert.True(store.FileMatches("/b.prst", clean));
        Assert.False(store.FileMatches("/none.prst", clean));
        Assert.True(store.FileMatches("/none.prst", none));
    }

    [Fact]
    public void A_stale_tag_does_not_answer_a_filter()
    {
        var store = new TagStore(IndexPath);
        store.ToggleSlot(1, "A", TagStore.Clean);
        Assert.True(store.SlotMatches(1, "A", [TagStore.Clean]));
        Assert.False(store.SlotMatches(1, "Renamed", [TagStore.Clean]));
    }

    // ---------- custom tags ----------

    [Fact]
    public void A_custom_tag_gets_a_stable_id_is_deduplicated_and_can_be_applied()
    {
        var store = new TagStore(IndexPath);
        string? id = store.AddCustom("  Ensayo  ");
        Assert.NotNull(id);
        Assert.Equal(id, store.AddCustom("ensayo")); // same tag, whatever the case
        Assert.Equal(7, store.AllTags().Count);
        Assert.Contains(store.AllTags(), t => t.Id == id && t.Custom && t.Label == "Ensayo");

        Assert.True(store.ToggleFile("/a.prst", id!));
        Assert.Equal([id!], store.FileTags("/a.prst"));
        // The label is the name as typed, in any language.
        MacText.SetLanguage("en", persist: false);
        try { Assert.Equal("Ensayo", store.Label(id!)); }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [Fact]
    public void Typing_a_predefined_name_gives_the_predefined_tag_and_bad_names_are_refused()
    {
        var store = new TagStore(IndexPath);
        Assert.Equal(TagStore.Favorite, store.AddCustom("favorito"));
        Assert.Equal(TagStore.Favorite, store.AddCustom("Favorite"));
        Assert.Equal(TagStore.Lead, store.AddCustom(" LEAD "));
        Assert.Null(store.AddCustom(""));
        Assert.Null(store.AddCustom("   "));
        Assert.Null(store.AddCustom(null));
        Assert.Null(store.AddCustom(new string('x', TagStore.MaxNameLength + 1)));
        Assert.NotNull(store.AddCustom(new string('x', TagStore.MaxNameLength)));
        Assert.Null(store.AddCustom("a\tb"));
        Assert.Equal(7, store.AllTags().Count);
    }

    [Fact]
    public void A_custom_tag_that_nothing_uses_any_more_is_dropped_from_the_list()
    {
        var store = new TagStore(IndexPath);
        string id = store.AddCustom("Temporal")!;
        store.ToggleFile("/a.prst", id);
        store.ToggleFile("/b.prst", id);
        store.ToggleFile("/a.prst", id);
        Assert.Contains(store.AllTags(), t => t.Id == id);
        store.ToggleFile("/b.prst", id);
        Assert.DoesNotContain(store.AllTags(), t => t.Id == id);
        Assert.DoesNotContain("Temporal", File.ReadAllText(IndexPath));
    }

    // ---------- corrupt or unreadable index: start empty, keep a .bak, never crash ----------

    [Theory]
    [InlineData("this is not json {{{")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"version\": 1, \"slots\": 7}")]
    [InlineData("{\"version\": 99, \"slots\": {}}")] // a newer file this version cannot understand
    public void A_corrupt_index_starts_empty_and_keeps_the_unreadable_file_as_a_backup(string garbage)
    {
        File.WriteAllText(IndexPath, garbage);
        var store = new TagStore(IndexPath);

        Assert.Empty(store.SlotTags(1));
        Assert.Empty(store.FileTags("/a.prst"));
        Assert.Equal(6, store.AllTags().Count);
        Assert.NotNull(store.LoadProblem);
        Assert.Equal(garbage, File.ReadAllText(IndexPath + ".bak"));

        // It keeps working: the next change replaces the bad file with a good one, the backup stays.
        Assert.True(store.ToggleSlot(1, "A", TagStore.Clean));
        Assert.Equal(["clean"], new TagStore(IndexPath).SlotTags(1));
        Assert.Equal(garbage, File.ReadAllText(IndexPath + ".bak"));
    }

    [Fact]
    public void An_empty_or_binary_index_and_a_folder_in_its_place_never_throw()
    {
        File.WriteAllBytes(IndexPath, []);
        Assert.Empty(new TagStore(IndexPath).SlotTags(1));

        File.WriteAllBytes(IndexPath, [0xFF, 0xFE, 0x00, 0x01, 0x80]);
        var binary = new TagStore(IndexPath);
        Assert.Empty(binary.SlotTags(1));
        Assert.Equal([0xFF, 0xFE, 0x00, 0x01, 0x80], File.ReadAllBytes(IndexPath + ".bak"));

        string occupied = Path.Combine(folder, "in-the-way");
        Directory.CreateDirectory(occupied);
        var blocked = new TagStore(occupied);
        Assert.Empty(blocked.SlotTags(1));
        Assert.True(blocked.ToggleSlot(1, "A", TagStore.Lead)); // the save fails quietly; the session still works in memory
        Assert.Equal(["lead"], blocked.SlotTags(1));
    }

    [Fact]
    public void Entries_that_make_no_sense_are_skipped_and_the_rest_is_kept()
    {
        File.WriteAllText(IndexPath, """
            { "version": 1,
              "custom": { "u:ok": "Ok", "u:bad": 7 },
              "slots": {
                "5":   { "name": "Good", "tags": ["lead", "ghost", "u:ok"] },
                "300": { "name": "Out of range", "tags": ["lead"] },
                "x":   { "name": "NaN", "tags": ["lead"] },
                "6":   { "name": "No tags", "tags": [] },
                "7":   "not an object" },
              "files": { "/a.prst": ["metal", "metal", 3], "": ["clean"], "/b.prst": "nope" } }
            """);
        var store = new TagStore(IndexPath);
        Assert.Null(store.LoadProblem); // readable: no backup for a few bad entries
        Assert.False(File.Exists(IndexPath + ".bak"));
        Assert.Equal(["lead", "u:ok"], store.SlotTags(5));
        Assert.Equal("Good", store.TaggedName(5));
        Assert.Empty(store.SlotTags(6));
        Assert.Empty(store.SlotTags(7));
        Assert.Equal(["metal"], store.FileTags("/a.prst"));
        Assert.Empty(store.FileTags("/b.prst"));
        Assert.Equal("Ok", store.Label("u:ok"));
    }
}
