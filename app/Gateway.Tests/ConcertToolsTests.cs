using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/concert-mode.md T2/S3: list_concerts, read_concert and load_concert over presets/concerts/*.json. load_concert writes every song to its
/// slot through the SAME guarded multi-slot write as load_setlist (one dialog, journal first, readback, undo, stop on failure); a repeated slot or an
/// invalid concert refuses with the ConcertFile text before anything is sent. The repo is a temporary copy (presets/songs + presets/concerts) of
/// the The 1975 file; the pedal is a fake (slots 01-A..01-C hold "Preset 0".."Preset 2", the rest are EMPTY).
/// </summary>
public class ConcertToolsTests : IDisposable
{
    const string Songs = "presets/songs/the-1975.json";

    readonly Harness h = new();
    readonly string repo;

    public ConcertToolsTests()
    {
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        repo = Path.Combine(h.Folder, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "presets", "songs"));
        Directory.CreateDirectory(Path.Combine(repo, "presets", "concerts"));
        File.Copy(RepoFile("presets", "songs", "the-1975.json"), Path.Combine(repo, Songs));
        File.Copy(RepoFile("presets", "songs", "the-1975.json"), Path.Combine(repo, "presets", "songs", "second.json"));
    }

    public void Dispose() => h.Dispose();

    static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }

    static ushort[] OwnsAll() => [.. Enumerable.Range(0, 11).Select(_ => (ushort)0x7fff)];

    static byte[] Built(string song) => File.ReadAllBytes(RepoFile("presets", "the-1975", song + ".prst"));

    string ConcertsFolder => Path.Combine(repo, "presets", "concerts");

    /// <summary>Writes a concert file of the temporary repo and returns its full path.</summary>
    string Concert(string file, object concert)
    {
        string path = Path.Combine(ConcertsFolder, file + ".json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(concert));
        return path;
    }

    static object Song(string song, object? slot = null, string? notes = null, string songsFile = Songs) =>
        new Dictionary<string, object?> { ["songsFile"] = songsFile, ["song"] = song, ["slot"] = slot, ["notes"] = notes }
            .Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value);

    /// <summary>Chocolate -> 10-A (36), The Sound -> 01-B (1, holds "Preset 1"), Robbers -> 51-D (203).</summary>
    string Scattered(string name = "Scattered") => Concert("scattered", new
    {
        name,
        songs = new[] { Song("01-Chocolate", "10-A"), Song("02-The-Sound", "01-B"), Song("03-Robbers", 203) },
    });

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    void NothingChanged()
    {
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes?.Calls ?? [], c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Empty(h.Approver.Requests);
        Assert.False(Directory.Exists(h.Paths.Journal)); // refused before anything was journaled
    }

    JournalEntry OnlyEntry(out string folder)
    {
        folder = Directory.GetDirectories(h.Paths.Journal).Single();
        return WriteJournal.Read(folder);
    }

    // ---------- list_concerts ----------

    [Fact]
    public async Task ListConcertsShowsEachFileWithItsNameSongCountAndSlotsAndTheErrorOfAnInvalidOne()
    {
        Scattered();
        Concert("repeated", new { name = "Repeated", songs = new[] { Song("01-Chocolate", "02-B"), Song("02-The-Sound", 5) } });
        File.WriteAllText(Path.Combine(ConcertsFolder, "broken.json"), "{ not json");

        var json = Json(await h.Call("list_concerts", new { folder = ConcertsFolder }));

        Assert.Equal(3, json["count"]!.GetValue<int>());
        var byFile = json["concerts"]!.AsArray().ToDictionary(c => c!["file"]!.GetValue<string>(), c => c!);
        var scattered = byFile["scattered.json"];
        Assert.Equal("Scattered", scattered["name"]!.GetValue<string>());
        Assert.Equal(3, scattered["songs"]!.GetValue<int>());
        Assert.Equal(["10-A", "01-B", "51-D"], scattered["slots"]!.AsArray().Select(s => s!.GetValue<string>()));
        Assert.True(scattered["valid"]!.GetValue<bool>());
        Assert.Equal(Path.Combine(ConcertsFolder, "scattered.json"), scattered["path"]!.GetValue<string>());
        var repeated = byFile["repeated.json"];
        Assert.False(repeated["valid"]!.GetValue<bool>());
        Assert.Equal("songs[1]: slot 02-B is already used by songs[0]", repeated["error"]!.GetValue<string>());
        Assert.Equal("Repeated", repeated["name"]!.GetValue<string>());
        Assert.False(byFile["broken.json"]["valid"]!.GetValue<bool>());
        Assert.StartsWith("the file is not valid JSON", byFile["broken.json"]["error"]!.GetValue<string>());
        // Read-only: no pedal, no dialog, no journal.
        NothingChanged();
    }

    [Fact]
    public async Task ListConcertsOfAFolderWithoutConcertsIsEmptyAndAMissingFolderIsRefused()
    {
        var empty = Json(await h.Call("list_concerts", new { folder = ConcertsFolder }));
        Assert.Equal(0, empty["count"]!.GetValue<int>());

        var missing = await h.Call("list_concerts", new { folder = Path.Combine(h.Folder, "nowhere") });
        Assert.True(missing.IsError);
        Assert.Contains("No existe la carpeta", missing.Text);
    }

    [Fact]
    public async Task ListConcertsRefusesAFolderOutsideTheHome()
    {
        var result = await h.Call("list_concerts", new { folder = Path.GetTempPath() });

        Assert.True(result.IsError);
        Assert.Contains("carpeta personal", result.Text);
    }

    // ---------- read_concert ----------

    [Fact]
    public async Task ReadConcertReturnsTheResolvedListByPathAndByName()
    {
        string path = Concert("show", new
        {
            name = "Show",
            firstSlot = "20-A",
            songs = new object[]
            {
                Song("01-Chocolate", notes: "capo 2"),
                new Dictionary<string, object> { ["songsFile"] = "presets/songs/second.json", ["song"] = "Robbers", ["slot"] = "04-A",
                    ["sections"] = new[] { new { label = "Verso", scene = "A" }, new { label = "Final", scene = "BASE" } } },
            },
        });

        foreach (string argument in new[] { path, "show", "Show" })
        {
            var json = Json(await h.Call("read_concert", new { concert = argument, folder = ConcertsFolder }));

            Assert.Equal("Show", json["name"]!.GetValue<string>());
            var songs = json["songs"]!.AsArray();
            Assert.Equal(2, songs.Count);
            Assert.Equal(76, songs[0]!["slot"]!.GetValue<int>());
            Assert.Equal("20-A", songs[0]!["position"]!.GetValue<string>());
            Assert.Equal("01-Chocolate", songs[0]!["song"]!.GetValue<string>());
            Assert.Equal(Songs, songs[0]!["songsFile"]!.GetValue<string>());
            Assert.Equal("capo 2", songs[0]!["notes"]!.GetValue<string>());
            Assert.Equal("04-A", songs[1]!["position"]!.GetValue<string>());
            Assert.Equal("03-Robbers", songs[1]!["song"]!.GetValue<string>());
            Assert.Equal("presets/songs/second.json", songs[1]!["songsFile"]!.GetValue<string>());
            Assert.Equal(["Verso", "Final"], songs[1]!["sections"]!.AsArray().Select(s => s!["label"]!.GetValue<string>()));
            Assert.Equal(["A", "BASE"], songs[1]!["sections"]!.AsArray().Select(s => s!["scene"]!.GetValue<string>()));
        }
        NothingChanged();
    }

    [Fact]
    public async Task ReadConcertRefusesAnInvalidConcertWithTheConcertFileText()
    {
        string path = Concert("bad", new { name = "Bad", songs = new[] { Song("01-Chocolate", "02-B"), Song("02-The-Sound", 5) } });

        var result = await h.Call("read_concert", new { concert = path });

        Assert.True(result.IsError);
        Assert.Contains("songs[1]: slot 02-B is already used by songs[0]", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
    }

    [Fact]
    public async Task AConcertWhoseSongsRootWouldLeaveTheHomeIsRefused()
    {
        // Review R3-001: songs files resolve two folders above the concert; that root must stay inside the home too.
        string path = Path.Combine(h.Paths.AllowedRoot, $"c-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"name\":\"X\",\"songs\":[{\"songsFile\":\"presets/songs/the-1975.json\",\"song\":\"01-Chocolate\",\"slot\":\"20-A\"}]}");
        try
        {
            var result = await h.Call("read_concert", new { concert = path });
            Assert.True(result.IsError);
            Assert.Contains("presets/concerts", result.Text);
            Assert.EndsWith("No se escribió nada.", result.Text);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ReadConcertRefusesAnUnknownNameAndAFileOutsideTheHome()
    {
        Scattered();
        var unknown = await h.Call("read_concert", new { concert = "nope", folder = ConcertsFolder });
        Assert.True(unknown.IsError);
        Assert.Contains("nope", unknown.Text);

        string outside = Path.Combine(Path.GetTempPath(), $"outside-{Guid.NewGuid():N}.json");
        File.WriteAllText(outside, "{}");
        try
        {
            var result = await h.Call("read_concert", new { concert = outside });
            Assert.True(result.IsError);
            Assert.Contains("carpeta personal", result.Text);
        }
        finally { File.Delete(outside); }
    }

    // ---------- load_concert ----------

    [Fact]
    public async Task WritesEverySongToItsOwnSlotInOneOperationWithOneDialog()
    {
        var json = Json(await h.Call("load_concert", new { concert = Scattered(), drums = false }));

        var request = Assert.Single(h.Approver.Requests); // ONE dialog for the whole concert
        Assert.Equal("GP-200 · Cargar concierto del agente", request.Title);
        Assert.Contains("concierto «Scattered»", request.Message);
        Assert.Contains("10-A: (vacía) -> «75 Chocolate» (Chocolate; escenas A, B, C, D)", request.Message);
        Assert.Contains("01-B: «Preset 1» -> «75 The Sound» (The Sound; escenas A, B, C, D)", request.Message);
        Assert.Contains("51-D: (vacía) -> «75 Robbers» (Robbers; escenas A, B, C, D)", request.Message);
        Assert.Contains("Atención: se sobrescribe 1 preset: 01-B «Preset 1».", request.Message);
        foreach (var (slot, song) in new[] { (36, "01-Chocolate"), (1, "02-The-Sound"), (203, "03-Robbers") })
        {
            Assert.Equal(Built(song), h.Link.Bank.Slots[slot]);
            Assert.Equal(8, h.Link.Scenes!.Banks[slot].View.Count);
        }
        // The run keeps the concert's order, each slot in its two phases.
        Assert.Equal(["write 36", "write 1", "write 203"], h.Link.Bank.Calls.Where(c => c.StartsWith("write", StringComparison.Ordinal)));
        Assert.Equal(0, h.Link.Scenes!.Rejected);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(["10-A", "01-B", "51-D"], json["slots"]!.AsArray().Select(s => s!.GetValue<string>()));
        Assert.Equal(["01-Chocolate", "02-The-Sound", "03-Robbers"], json["songs"]!.AsArray().Select(s => s!["song"]!.GetValue<string>()));
        Assert.Equal("Scattered", json["concert"]!.GetValue<string>());
        Assert.Equal(Songs, json["songs"]![0]!["songsFile"]!.GetValue<string>());
        // Journal: the overwritten slots are copied before anything is sent; the entry lists every slot in the concert's order.
        var entry = OnlyEntry(out string folder);
        Assert.Equal("load_concert", entry.Tool);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.Equal([36, 1, 203], entry.Slots);
        Assert.Equal(Presets.Named("Preset 1"), File.ReadAllBytes(Path.Combine(folder, "antes-01-B.prst")));
        Assert.True(File.Exists(Path.Combine(folder, "despues-51-D.gpscene")));
    }

    [Fact]
    public async Task TheJournalCopiesAreOnDiskBeforeTheDialogAndBeforeTheFirstSend()
    {
        bool sentBeforeDialog = true;
        string? folderAtDialog = null;
        h.Approver.During = _ =>
        {
            folderAtDialog = Directory.GetDirectories(h.Paths.Journal).Single();
            sentBeforeDialog = h.Link.Bank.Wrote || h.Link.Scenes!.Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal));
            return Task.CompletedTask;
        };

        Json(await h.Call("load_concert", new { concert = Scattered(), drums = false }));

        Assert.False(sentBeforeDialog);
        Assert.NotNull(folderAtDialog);
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-01-B.prst")));
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-10-A.prst")));
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-51-D.prst")));
    }

    [Fact]
    public async Task SlotsWithoutAnExplicitOneFollowFirstSlotAndSongsCanComeFromDifferentSongsFiles()
    {
        string path = Concert("mixed", new
        {
            name = "Mixed",
            firstSlot = "02-B",
            songs = new object[]
            {
                Song("01-Chocolate"), // 02-B (5)
                Song("02-The-Sound", 100),
                new Dictionary<string, object> { ["songsFile"] = "presets/songs/second.json", ["song"] = "03-Robbers" }, // 02-C (6)
            },
        });

        Json(await h.Call("load_concert", new { concert = path, drums = false }));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[5]);
        Assert.Equal(Built("03-Robbers"), h.Link.Bank.Slots[6]);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[100]);
    }

    [Fact]
    public async Task ALoadByNameResolvesTheFileInTheConcertsFolder()
    {
        Scattered();

        Json(await h.Call("load_concert", new { concert = "scattered", folder = ConcertsFolder, drums = false }));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[36]);
    }

    [Fact]
    public async Task ThePresetOnlyFlagWritesPlainPresetsWithoutScenes()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var json = Json(await h.Call("load_concert", new { concert = Scattered(), scenes = false, drums = false }));

        Assert.Equal(Built("03-Robbers"), h.Link.Bank.Slots[203]);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Contains("solo los presets", Assert.Single(h.Approver.Requests).Message);
        Assert.Empty(json["songs"]![0]!["scenesFilled"]!.AsArray());
    }

    [Fact]
    public async Task TheSameSongAtTwoSlotsIsWrittenTwice()
    {
        string path = Concert("twice", new { name = "Twice", songs = new[] { Song("01-Chocolate", 10), Song("01-Chocolate", 20) } });

        Json(await h.Call("load_concert", new { concert = path, drums = false }));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[10]);
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[20]);
    }

    [Fact]
    public async Task OnlyTheFirstSongsDrumsAreAppliedAndTheLaterOnesAreNamedAsIgnored()
    {
        // 02-The-Sound has no drums; 01-Chocolate (second) carries Pop 1.
        string path = Concert("drums", new { name = "Drums", songs = new[] { Song("02-The-Sound", 10), Song("01-Chocolate", 11) } });

        Json(await h.Call("load_concert", new { concert = path }));

        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("La batería de «Chocolate» no se aplica", request.Message);
        Assert.Contains("load_concert solo usa la de la primera canción", request.Message);
    }

    [Fact]
    public async Task ADeclinedDialogWritesNothingAndTheJournalSaysCancelled()
    {
        h.Approver.Answer = false;

        var result = await h.Call("load_concert", new { concert = Scattered(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.Single(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(WriteJournal.Cancelled, OnlyEntry(out _).Status);
    }

    // ---------- refusals: before anything is sent ----------

    [Fact]
    public async Task ARepeatedSlotRefusesWithTheConcertFileTextAndSendsNothing()
    {
        string path = Concert("repeated", new { name = "Repeated", songs = new[] { Song("01-Chocolate", "02-B"), Song("02-The-Sound", 5) } });

        var result = await h.Call("load_concert", new { concert = path });

        Assert.True(result.IsError);
        Assert.Contains("songs[1]: slot 02-B is already used by songs[0]", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
        NothingChanged();
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"name\":\"x\",\"songs\":[{\"songsFile\":\"presets/songs/the-1975.json\",\"song\":\"No-Such\",\"slot\":1}]}")]
    [InlineData("{\"name\":\"x\",\"songs\":[{\"songsFile\":\"../outside.json\",\"song\":\"a\",\"slot\":1}]}")]
    [InlineData("{\"name\":\"x\",\"songs\":[{\"songsFile\":\"presets/songs/the-1975.json\",\"song\":\"01-Chocolate\"}]}")]
    public async Task AnInvalidConcertRefusesBeforeAnythingIsSent(string text)
    {
        string path = Path.Combine(ConcertsFolder, "invalid.json");
        File.WriteAllText(path, text);

        var result = await h.Call("load_concert", new { concert = path });

        Assert.True(result.IsError);
        Assert.Contains("Concierto no válido", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASongThatDoesNotBuildRefusesTheWholeConcert()
    {
        // A songs file whose song has a parameter out of range: the build error of load_setlist/load_song is reported.
        string broken = Path.Combine(repo, "presets", "songs", "broken.json");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(repo, Songs)))!.AsObject();
        root["songs"]![1]!["blocks"]!["AMP"]!["params"]!["Gain"] = 999;
        File.WriteAllText(broken, root.ToJsonString());
        string path = Concert("broken", new
        {
            name = "Broken",
            songs = new object[] { Song("01-Chocolate", 10), Song("02-The-Sound", 11, songsFile: "presets/songs/broken.json") },
        });

        var result = await h.Call("load_concert", new { concert = path });

        Assert.True(result.IsError);
        Assert.Contains("Canción no válida", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ADualChainSongIsRefusedWithoutTheChainFirmwareAndNothingIsSent()
    {
        string path = Concert("dual", new { name = "Dual", songs = new[] { Song("01-Chocolate", 10), Song("14-I-Always-Wanna-Die", 11) } });

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("14-I-Always-Wanna-Die", result.Text);
        Assert.Contains("Cadena doble", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AConcertWithoutScenesFirmwareIsRefusedAndOffersPresetsOnly()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 0, [1, 2, 3, 4]);

        var result = await h.Call("load_concert", new { concert = Scattered(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("scenes: false", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task TooManyScatteredSlotsAreRefusedBecauseTheJournalFolderNameWouldNotFit()
    {
        var songs = Enumerable.Range(0, 33).Select(i => Song("01-Chocolate", 10 + i * 2)).ToArray();
        string path = Concert("scattered-many", new { name = "Many", songs });

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("33", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ALongConcertOfConsecutiveSlotsKeepsAWorkingJournalAndUndo()
    {
        var songs = Enumerable.Range(0, 40).Select(i => Song("01-Chocolate", 10 + i)).ToArray();
        string path = Concert("consecutive-many", new { name = "Many", songs });

        var json = Json(await h.Call("load_concert", new { concert = path, drums = false }));

        string folder = json["journal"]!.GetValue<string>();
        Assert.True(Path.GetFileName(folder).Length < 200, folder);
        Assert.False((await h.Call("undo_last_write")).IsError);
    }

    // ---------- a slot that fails half way, and undo ----------

    [Fact]
    public async Task ASlotThatFailsStopsTheRunReportsWhatWasWrittenAndUndoRestoresEverySlot()
    {
        string path = Scattered();
        byte[] preset1 = (byte[])h.Link.Bank.Slots[1].Clone();
        h.Link.Bank.FailWriteAt = slot => slot == 1 ? new IOException("USB cae") : null;

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 01-B: USB cae", result.Text);
        Assert.Contains("escritas: 10-A", result.Text);
        Assert.Contains("sin escribir: 01-B, 51-D", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[36]);
        Assert.Equal(preset1, h.Link.Bank.Slots[1]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[203]); // the run stopped: the third song was never sent
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);

        h.Link.Bank.FailWriteAt = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[36]);
        Assert.Equal(preset1, h.Link.Bank.Slots[1]);
        Assert.Empty(h.Link.Scenes!.Banks);
    }

    [Fact]
    public async Task UndoRestoresEveryOverwrittenSlotWithOneDialogAndEmptiesTheOthers()
    {
        Json(await h.Call("load_concert", new { concert = Scattered(), drums = false }));
        h.Approver.Requests.Clear();

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Single(h.Approver.Requests);
        Assert.Equal(Presets.Named("Preset 1"), h.Link.Bank.Slots[1]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[36]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[203]);
        Assert.Empty(h.Link.Scenes!.Banks);
        Assert.True(JsonNode.Parse(undo.Text)!["verified"]!.GetValue<bool>());
        Assert.True((await h.Call("undo_last_write")).IsError); // nothing is left to undo
    }
}
