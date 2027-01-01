using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Concert;

namespace Gp200.Ai.Tests;

/// <summary>
/// fixtures/ai/concerts.json: the same vectors tools/test/contract.test.mjs checks on the JS side (the concert file validator, slot assignment
/// and song/scene resolution, odd/tasks/concert-mode.md S2), plus the example concert of presets/concerts and the disk rules.
/// </summary>
public sealed class ConcertContractTests
{
    static readonly string RepoRoot = Path.GetFullPath(Path.Combine(Contract.Dir, "..", ".."));

    public static TheoryData<string> Names() => new(Contract.Load("concerts.json").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    [Fact]
    public void Vector_names_are_unique_and_cover_both_outcomes()
    {
        var vectors = Contract.Load("concerts.json").EnumerateArray().ToList();
        var names = vectors.Select(v => v.GetProperty("name").GetString()!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.True(names.Count >= 70);
        Assert.Contains(vectors, v => v.GetProperty("expect").GetProperty("ok").GetBoolean());
        Assert.Contains(vectors, v => !v.GetProperty("expect").GetProperty("ok").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Concert_vector_matches_the_js_tools(string name)
    {
        var vector = Contract.Load("concerts.json").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);
        var concert = JsonNode.Parse(vector.GetProperty("concert").GetRawText());
        var files = vector.GetProperty("files");
        JsonNode? Load(string path) => files.TryGetProperty(path, out var file) ? JsonNode.Parse(file.GetRawText()) : null;
        var expect = vector.GetProperty("expect");
        if (expect.GetProperty("ok").GetBoolean())
        {
            var want = expect.GetProperty("concert");
            var got = ConcertFile.Resolve(concert, Load);
            Assert.Equal(want.GetProperty("name").GetString(), got.Name);
            var songs = want.GetProperty("songs").EnumerateArray().ToList();
            Assert.Equal(songs.Count, got.Songs.Count);
            for (int i = 0; i < songs.Count; i++)
            {
                var a = songs[i];
                var b = got.Songs[i];
                Assert.Equal(a.GetProperty("kind").GetString(), b.Kind == ConcertEntryKind.Pedal ? "pedal" : "song");
                Assert.Equal(a.GetProperty("slot").GetInt32(), b.Slot);
                Assert.Equal(a.GetProperty("sourceSlot").ValueKind == JsonValueKind.Null ? (int?)null : a.GetProperty("sourceSlot").GetInt32(), b.SourceSlot);
                Assert.Equal(a.GetProperty("sourcePosition").GetString(), b.SourcePosition);
                Assert.Equal(a.GetProperty("inPlace").GetBoolean(), b.InPlace);
                Assert.Equal(a.GetProperty("position").GetString(), b.Position);
                Assert.Equal(a.GetProperty("songsFile").GetString(), b.SongsFile);
                Assert.Equal(a.GetProperty("song").GetString(), b.Song);
                Assert.Equal(a.GetProperty("title").GetString(), b.Title);
                Assert.Equal(a.GetProperty("notes").GetString(), b.Notes);
                Assert.Equal(
                    a.GetProperty("sections").EnumerateArray().Select(s => (s.GetProperty("label").GetString(), s.GetProperty("scene").GetString())),
                    b.Sections.Select(s => ((string?)s.Label, (string?)s.Scene)));
            }
        }
        else
        {
            var error = Assert.Throws<ConcertException>(() => ConcertFile.Resolve(concert, Load));
            Assert.Equal(expect.GetProperty("error").GetString(), error.Message);
        }
    }

    [Fact]
    public void Pedal_entries_expose_source_target_and_no_sections_by_default()
    {
        var plan = ConcertFile.Parse("""
            { "name": "c", "firstSlot": "20-A", "songs": [
              { "pedalSlot": "45-B", "notes": "Capo 1" },
              { "pedalSlot": "30-A", "slot": "30-A", "sections": [ { "label": "Verse", "scene": "a" } ] } ] }
            """, _ => null);
        var copy = plan.Songs[0];
        Assert.Equal(ConcertEntryKind.Pedal, copy.Kind);
        Assert.True(copy.IsPedal);
        Assert.False(copy.InPlace);
        Assert.Equal((76, "20-A", 177, "45-B"), (copy.Slot, copy.Position, copy.SourceSlot, copy.SourcePosition));
        Assert.Equal(("", "", ""), (copy.SongsFile, copy.Song, copy.Title));
        Assert.Equal("Capo 1", copy.Notes);
        Assert.Empty(copy.Sections);
        var inPlace = plan.Songs[1];
        Assert.True(inPlace.InPlace);
        Assert.Equal(new ConcertSection("Verse", "A"), Assert.Single(inPlace.Sections));
    }

    [Fact]
    public void Song_entries_are_not_pedal_entries()
    {
        var plan = ConcertFile.Parse("""{ "name": "c", "songs": [ { "songsFile": "presets/songs/a.json", "song": "x", "slot": 0 } ] }""",
            _ => JsonNode.Parse("""{ "songs": [ { "file": "x" } ] }"""));
        var song = plan.Songs[0];
        Assert.Equal(ConcertEntryKind.Song, song.Kind);
        Assert.False(song.IsPedal);
        Assert.False(song.InPlace);
        Assert.Null(song.SourceSlot);
        Assert.Null(song.SourcePosition);
    }

    [Theory]
    [InlineData("01-A", 0, "01-A")]
    [InlineData("10-A", 36, "10-A")]
    [InlineData(" 1b ", 1, "01-B")]
    [InlineData("64-d", 255, "64-D")]
    public void Slot_text_gives_the_position_index(string text, int slot, string position)
    {
        Assert.Equal(new SlotPosition(slot, position), ConcertFile.ParseSlot(JsonValue.Create(text)));
    }

    [Fact]
    public void Slot_number_gives_the_position_label_and_the_label_of_an_index()
    {
        Assert.Equal(new SlotPosition(255, "64-D"), ConcertFile.ParseSlot(JsonValue.Create(255)));
        Assert.Equal(new SlotPosition(0, "01-A"), ConcertFile.ParseSlot(JsonValue.Create(0)));
        Assert.Equal("21-B", ConcertFile.PositionLabel(81));
    }

    [Theory]
    [InlineData(256, "slot 256 outside 0..255")]
    [InlineData(-1, "slot -1 outside 0..255")]
    [InlineData(1.5, "slot must be \"01-A\"..\"64-D\" or a whole number 0..255")]
    [InlineData("65-A", "slot \"65-A\" outside \"01-A\"..\"64-D\"")]
    [InlineData("10-E", "slot must be \"01-A\"..\"64-D\" or a whole number 0..255")]
    [InlineData("", "slot must be \"01-A\"..\"64-D\" or a whole number 0..255")]
    public void Slot_errors_use_the_shared_texts(object value, string message)
    {
        var node = value switch { string s => JsonValue.Create(s), int n => JsonValue.Create(n), double d => JsonValue.Create(d), _ => null };
        Assert.Equal(message, Assert.Throws<ConcertException>(() => ConcertFile.ParseSlot(node)).Message);
    }

    [Fact]
    public void Slot_that_is_not_text_or_a_number_is_refused()
    {
        foreach (JsonNode? node in new JsonNode?[] { null, JsonValue.Create(true), new JsonArray() })
            Assert.Equal("firstSlot must be \"01-A\"..\"64-D\" or a whole number 0..255", Assert.Throws<ConcertException>(() => ConcertFile.ParseSlot(node, "firstSlot")).Message);
    }

    [Fact]
    public void The_example_concert_resolves_against_the_real_songs_files()
    {
        var got = ConcertFile.Load(Path.Combine(RepoRoot, "presets", "concerts", "example.json"), RepoRoot);
        Assert.InRange(got.Songs.Count, 4, 6);
        Assert.Equal(got.Songs.Count, got.Songs.Select(s => s.Slot).Distinct().Count());
        Assert.Contains(got.Songs, s => s.Notes.Length > 0);
        Assert.Contains(got.Songs, s => s.Sections.Any(x => x.Scene == "BASE"));
        Assert.Contains(got.Songs, s => s.Song.StartsWith("14-") || s.Song.StartsWith("15-") || s.Song.StartsWith("16-"));
        Assert.All(got.Songs, s => Assert.StartsWith("2", s.Position));
    }

    [Fact]
    public void Load_reads_json_errors_bad_songs_files_and_refuses_a_songs_file_that_is_a_symlink_out_of_presets_songs()
    {
        string root = Directory.CreateTempSubdirectory("gp200-concert-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "presets", "songs"));
        Directory.CreateDirectory(Path.Combine(root, "outside"));
        File.WriteAllText(Path.Combine(root, "outside", "evil.json"), """{ "author": "x", "songs": [ { "file": "evil" } ] }""");
        File.CreateSymbolicLink(Path.Combine(root, "presets", "songs", "evil.json"), Path.Combine(root, "outside", "evil.json"));
        File.WriteAllText(Path.Combine(root, "presets", "songs", "ok.json"), """{ "author": "x", "songs": [ { "file": "ok", "song": "Ok" } ] }""");
        File.WriteAllText(Path.Combine(root, "presets", "songs", "null.json"), "null");
        File.WriteAllText(Path.Combine(root, "presets", "songs", "broken.json"), "{ nope");
        string Write(string name, string text) { string path = Path.Combine(root, name); File.WriteAllText(path, text); return path; }

        Assert.StartsWith("the file is not valid JSON (", Assert.Throws<ConcertException>(() => ConcertFile.Load(Write("bad.json", "{ nope"), root)).Message);
        Assert.Throws<FileNotFoundException>(() => ConcertFile.Load(Path.Combine(root, "missing.json"), root));
        var good = ConcertFile.Load(Write("good.json", """{ "name": "c", "songs": [ { "songsFile": "presets/songs/ok.json", "song": "ok", "slot": 0 } ] }"""), root);
        Assert.Equal("Ok", good.Songs[0].Title);
        string Via(string songsFile) => Assert.Throws<ConcertException>(() => ConcertFile.Load(
            Write("via.json", $$"""{ "name": "c", "songs": [ { "songsFile": "{{songsFile}}", "song": "x", "slot": 0 } ] }"""), root)).Message;
        Assert.Equal("songs[0]: songsFile \"presets/songs/null.json\": songs file needs a \"songs\" array", Via("presets/songs/null.json"));
        Assert.StartsWith("songs[0]: songsFile \"presets/songs/broken.json\": not valid JSON (", Via("presets/songs/broken.json"));
        Assert.Equal("songs[0]: songsFile \"presets/songs/absent.json\" not found", Via("presets/songs/absent.json"));
        var evil = Assert.Throws<ConcertException>(() => ConcertFile.Load(
            Write("evil.json", """{ "name": "c", "songs": [ { "songsFile": "presets/songs/evil.json", "song": "evil", "slot": 0 } ] }"""), root));
        Assert.Equal("songs[0]: songsFile \"presets/songs/evil.json\" must be a .json file inside presets/songs/", evil.Message);
    }
}
