using System.Text.Json.Nodes;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T2/S2: load_setlist { songsFile, songs, firstSlot, scenes? } writes each song (preset + Scenes A-D, as
/// load_song) to consecutive slots in ONE guarded multi-slot operation with ONE dialog, a full backup of every overwritten slot in the
/// journal first, a readback of every slot, and undo_last_write restoring all of them. Fixture: presets/songs/the-1975.json. Fakes only.
/// </summary>
public class LoadSetlistTests : IDisposable
{
    const string Nothing = " No se escribió nada.";
    const int First = 5; // 02-B; 02-B..02-D are EMPTY, 01-A..01-C hold "Preset 0".."Preset 2"
    static readonly string[] Three = ["01-Chocolate", "02-The-Sound", "03-Robbers"];

    readonly Harness h = new();

    public LoadSetlistTests() => h.Link.Scenes!.EmptyOwned = OwnsAll();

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

    static string The1975 => RepoFile("presets", "songs", "the-1975.json");

    static ushort[] OwnsAll() => [.. Enumerable.Range(0, 11).Select(_ => (ushort)0x7fff)];

    static byte[] Built(string song) => File.ReadAllBytes(RepoFile("presets", "the-1975", song + ".prst"));

    /// <summary><paramref name="drums"/> false: 01-Chocolate also carries drums (S8a); a drum change always asks the human, which the grant tests must not hit.</summary>
    object Args(string[]? songs = null, object? first = null, string? file = null, bool drums = true) =>
        drums ? new { songsFile = file ?? The1975, songs = songs ?? Three, firstSlot = first ?? First }
            : new { songsFile = file ?? The1975, songs = songs ?? Three, firstSlot = first ?? First, drums };

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    /// <summary>A copy of the songs file edited by <paramref name="edit"/> (root object, its songs array).</summary>
    string Variant(Action<JsonObject, JsonArray> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        edit(root, root["songs"]!.AsArray());
        string path = Path.Combine(h.Folder, "variant.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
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

    // ---------- the write ----------

    [Fact]
    public async Task WritesEverySongToConsecutiveSlotsInOneOperationWithOneDialog()
    {
        var json = Json(await h.Call("load_setlist", Args()));

        var request = Assert.Single(h.Approver.Requests); // ONE dialog for the whole setlist
        Assert.Equal("GP-200 · Cargar setlist del agente", request.Title);
        Assert.Contains("(The 1975)", request.Message);
        Assert.Contains("02-B: (vacía) -> «75 Chocolate» (Chocolate; escenas A, B, C, D)", request.Message);
        Assert.Contains("02-C: (vacía) -> «75 The Sound» (The Sound; escenas A, B, C, D)", request.Message);
        Assert.Contains("02-D: (vacía) -> «75 Robbers» (Robbers; escenas A, B, C, D)", request.Message);
        Assert.DoesNotContain("se sobrescribe", request.Message);
        foreach (var (slot, song) in new[] { (5, "01-Chocolate"), (6, "02-The-Sound"), (7, "03-Robbers") })
        {
            Assert.Equal(Built(song), h.Link.Bank.Slots[slot]);
            Assert.Equal(8, h.Link.Scenes!.Banks[slot].View.Count);
        }
        // Two phases per slot (L11): the plain preset write, then the Scene import of the bank built from what the pedal reports for the slot.
        Assert.Equal(["write 5", "write 6", "write 7"], h.Link.Bank.Calls.Where(c => c.StartsWith("write", StringComparison.Ordinal)));
        Assert.Equal(3, h.Link.Scenes!.Calls.Count(c => c.StartsWith("write", StringComparison.Ordinal)));
        Assert.Equal(0, h.Link.Scenes.Rejected);
        foreach (int slot in new[] { 5, 6, 7 })
            Assert.Equal(FakeScenes.Models(h.Link.Bank.Slots[slot]), h.Link.Scenes.IdentityOf(h.Link.Scenes.Banks[slot])); // each bank matches its own song
        Assert.False(h.Link.Scenes.Banks[5].View.Scenes[0][7].Enabled); // Chocolate scene A: MOD off

        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(["01-Chocolate", "02-The-Sound", "03-Robbers"], json["songs"]!.AsArray().Select(s => s!["song"]!.GetValue<string>()));
        Assert.Equal(["02-B", "02-C", "02-D"], json["songs"]!.AsArray().Select(s => s!["position"]!.GetValue<string>()));
        Assert.Equal("75 Chocolate", json["songs"]![0]!["after"]!.GetValue<string>());
        var entry = OnlyEntry(out string folder);
        Assert.Equal(folder, json["journal"]!.GetValue<string>());
        Assert.Equal("load_setlist", entry.Tool);
        Assert.Equal(WriteJournal.Write, entry.Kind);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.Equal([5, 6, 7], entry.Slots);
        foreach (string position in new[] { "02-B", "02-C", "02-D" })
        {
            Assert.True(File.Exists(Path.Combine(folder, $"antes-{position}.prst")));
            Assert.True(File.Exists(Path.Combine(folder, $"despues-{position}.prst")));
            Assert.True(File.Exists(Path.Combine(folder, $"despues-{position}.gpscene")));
            Assert.False(File.Exists(Path.Combine(folder, $"antes-{position}.gpscene"))); // an empty slot has no bank to keep
        }
    }

    [Theory]
    [InlineData("02-B")]
    [InlineData("02b")]
    [InlineData(5)]
    public async Task TheFirstSlotIsAPositionOrAnIndex(object first)
    {
        Json(await h.Call("load_setlist", Args(first: first)));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[5]);
    }

    [Fact]
    public async Task SongsAreFoundByFilePatchNameOrTitleLikeLoadSong()
    {
        var json = Json(await h.Call("load_setlist", Args(["Chocolate", "75 The Sound"])));

        Assert.Equal(["01-Chocolate", "02-The-Sound"], json["songs"]!.AsArray().Select(s => s!["song"]!.GetValue<string>()));
    }

    [Fact]
    public async Task ASingleSongIsASetlistOfOne()
    {
        Json(await h.Call("load_setlist", Args(["01-Chocolate"])));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[5]);
        Assert.Equal(8, h.Link.Scenes!.Banks[5].View.Count);
    }

    [Fact]
    public async Task TheLastSlotOf64DIsReachable()
    {
        Json(await h.Call("load_setlist", Args(["01-Chocolate", "02-The-Sound"], first: 254)));

        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[254]);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[255]);
    }

    [Fact]
    public async Task ASetlistLongerThanAFolderNameKeepsAWorkingJournalAndUndo()
    {
        string path = Variant((_, songs) =>
        {
            var template = songs[0]!.AsObject();
            // The first 12 are the single-chain The 1975 songs; the Dual Chain examples (14-16) need a Chain firmware this fake lacks.
            for (int i = 12; i < 60; i++)
            {
                var copy = JsonNode.Parse(template.ToJsonString())!.AsObject();
                copy["file"] = $"s{i:D2}";
                copy["name"] = $"Song {i:D2}";
                copy["song"] = $"Song {i:D2}";
                songs.Add(copy);
            }
        });
        string[] files = [.. Enumerable.Range(0, 60).Select(i => i == 0 ? "01-Chocolate" : i < 12 ? SongsFile.Load(The1975).Songs[i].File : $"s{i:D2}")];

        var json = Json(await h.Call("load_setlist", Args(files, first: 0, file: path)));

        string folder = json["journal"]!.GetValue<string>();
        Assert.True(Path.GetFileName(folder).Length < 200, folder);
        Assert.EndsWith("01-A..15-D", Path.GetFileName(folder));
        Assert.Equal(Enumerable.Range(0, 60), WriteJournal.Read(folder).Slots);
        Assert.False((await h.Call("undo_last_write")).IsError);
        Assert.Equal(Presets.Named("Preset 0"), h.Link.Bank.Slots[0]);
        Assert.Empty(h.Link.Scenes!.Banks);
    }

    // ---------- backups, the dialog and overwriting ----------

    [Fact]
    public async Task OverwrittenSlotsAreBackedUpInTheJournalBeforeAnythingIsSentAndTheDialogNamesThem()
    {
        h.Link.Scenes!.Bank(1, 4, OwnsAll()); // 01-B has Scenes on the pedal
        byte[][] original = [.. Enumerable.Range(0, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        string? folderAtDialog = null;
        bool sentBeforeDialog = true;
        h.Approver.During = _ =>
        {
            folderAtDialog = Directory.GetDirectories(h.Paths.Journal).Single();
            sentBeforeDialog = h.Link.Bank.Wrote || h.Link.Scenes!.Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal));
            return Task.CompletedTask;
        };

        var json = Json(await h.Call("load_setlist", Args(first: 0)));

        Assert.False(sentBeforeDialog);
        Assert.NotNull(folderAtDialog);
        Assert.Equal(json["journal"]!.GetValue<string>(), folderAtDialog);
        for (int i = 0; i < 3; i++)
            Assert.Equal(original[i], File.ReadAllBytes(Path.Combine(folderAtDialog!, $"antes-{BankService.Position(i)}.prst")));
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-01-B.gpscene")));
        Assert.False(File.Exists(Path.Combine(folderAtDialog!, "antes-01-A.gpscene")));
        var request = Assert.Single(h.Approver.Requests);
        Assert.StartsWith("Atención: se sobrescriben 3 presets: 01-A «Preset 0», 01-B «Preset 1», 01-C «Preset 2».", request.Message);
        Assert.Contains("Sus 4 escenas de 01-B se reemplazan", request.Message);
        Assert.Contains("01-A: «Preset 0» -> «75 Chocolate» (Chocolate; escenas A, B, C, D)", request.Message);
        Assert.Contains("01-B: «Preset 1» -> «75 The Sound» (The Sound; escenas A, B, C, D)", request.Message);
        Assert.Contains("01-C: «Preset 2» -> «75 Robbers» (Robbers; escenas A, B, C, D)", request.Message);
        Assert.Equal("Preset 0 / Preset 1 / Preset 2", json["before"]!.GetValue<string>());
    }

    [Fact]
    public async Task OnlyTheOverwrittenSlotsAreNamedInTheWarning()
    {
        Json(await h.Call("load_setlist", Args(first: 2))); // 01-C is occupied, 01-D and 02-A are empty

        var request = Assert.Single(h.Approver.Requests);
        Assert.StartsWith("Atención: se sobrescribe 1 preset: 01-C «Preset 2».", request.Message);
        Assert.DoesNotContain("01-D «", request.Message.Split('\n')[0]);
    }

    [Fact]
    public async Task ADeclinedDialogWritesNothingAndTheJournalSaysCancelled()
    {
        h.Approver.Answer = false;
        byte[][] original = [.. Enumerable.Range(5, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.Single(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        for (int i = 0; i < 3; i++) Assert.Equal(original[i], h.Link.Bank.Slots[5 + i]);
        Assert.Equal(WriteJournal.Cancelled, OnlyEntry(out _).Status);
    }

    [Fact]
    public async Task APresetOnlySetlistWritesPlainAndSaysSo()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var json = Json(await h.Call("load_setlist", new { songsFile = The1975, songs = Three, firstSlot = First, scenes = false }));

        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[6]);
        Assert.True(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("fresh", StringComparison.Ordinal) || c.StartsWith("write", StringComparison.Ordinal));
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("solo los presets", request.Message);
        Assert.Contains("02-B: (vacía) -> «75 Chocolate» (Chocolate)", request.Message);
        Assert.DoesNotContain("escenas A", request.Message);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Empty(json["songs"]![0]!["scenesFilled"]!.AsArray());
    }

    // ---------- undo ----------

    [Fact]
    public async Task UndoRestoresEveryOverwrittenSlotWithItsScenesAndRemovesTheBanksItCreated()
    {
        var oldBank = h.Link.Scenes!.Bank(1, 4, OwnsAll());
        byte[][] original = [.. Enumerable.Range(0, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        Json(await h.Call("load_setlist", Args(first: 0)));
        Assert.All([0, 1, 2], slot => Assert.Equal(8, h.Link.Scenes.Banks[slot].View.Count));
        h.Approver.Requests.Clear();

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original[0], h.Link.Bank.Slots[0]);
        Assert.Equal(original[1], h.Link.Bank.Slots[1]);
        Assert.Equal(original[2], h.Link.Bank.Slots[2]);
        Assert.Equal(4, h.Link.Scenes.Banks[1].View.Count); // the old bank is back
        Assert.Equal(oldBank.View.Scenes.Select(s => s[8].Values), h.Link.Scenes.Banks[1].View.Scenes.Select(s => s[8].Values));
        Assert.False(h.Link.Scenes.Banks.ContainsKey(0));
        Assert.False(h.Link.Scenes.Banks.ContainsKey(2));
        Assert.Single(h.Approver.Requests); // one dialog for the whole undo
        Assert.True(JsonNode.Parse(undo.Text)!["verified"]!.GetValue<bool>());
        Assert.True((await h.Call("undo_last_write")).IsError); // nothing is left to undo
    }

    [Fact]
    public async Task UndoOfASetlistIntoEmptySlotsLeavesThemEmptyWithoutBanks()
    {
        byte[][] original = [.. Enumerable.Range(5, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        Json(await h.Call("load_setlist", Args()));

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        for (int i = 0; i < 3; i++) Assert.Equal(original[i], h.Link.Bank.Slots[5 + i]);
        Assert.Empty(h.Link.Scenes!.Banks);
    }

    // ---------- a slot that fails half way ----------

    [Fact]
    public async Task ASlotThatFailsStopsTheRunReportsWhatWasWrittenAndUndoRestoresIt()
    {
        byte[][] original = [.. Enumerable.Range(5, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        h.Link.Scenes!.FailWriteAt = slot => slot == 6 ? new IOException("USB cae") : null;

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        // L11: the preset of 02-C was written (and verified) before its Scene import failed.
        Assert.Contains("se detuvo en 02-C: preset escrito, escenas no: USB cae", result.Text);
        Assert.Contains("escritas: 02-B", result.Text);
        Assert.Contains("sin escribir: 02-D", result.Text);
        Assert.Contains("preset escrito sin escenas: 02-C", result.Text);
        Assert.DoesNotContain("sin escribir: 02-C", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[5]);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[6]);
        Assert.False(h.Link.Scenes.Banks.ContainsKey(6));
        Assert.Equal(original[2], h.Link.Bank.Slots[7]); // the run stopped: the third song was never sent
        Assert.Equal(2, h.Link.Scenes.Calls.Count(c => c.StartsWith("write", StringComparison.Ordinal)));
        var entry = OnlyEntry(out string folder);
        Assert.Equal(WriteJournal.Mismatch, entry.Status);
        Assert.Contains("02-C", entry.Error);

        h.Link.Scenes.FailWriteAt = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        for (int i = 0; i < 3; i++) Assert.Equal(original[i], h.Link.Bank.Slots[5 + i]);
        Assert.Empty(h.Link.Scenes.Banks);
    }

    [Fact]
    public async Task ASlotWhoseScenesAreRefusedAfterItsPresetWasWrittenIsReportedPreciselyAndUndoRestoresEverySlot()
    {
        byte[][] original = [.. Enumerable.Range(5, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        // The masks the pedal reports once the new preset is stored are not the ones the preview was planned with: nothing of scene A is owned.
        h.Link.Scenes!.OnRead = _ => { if (!h.Link.Bank.Slots[6].AsSpan().SequenceEqual(original[1])) h.Link.Scenes.EmptyOwned = new ushort[11]; };

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 02-C: preset escrito, escenas no: Escena A: ", result.Text);
        Assert.Contains("escritas: 02-B", result.Text);
        Assert.Contains("preset escrito sin escenas: 02-C", result.Text);
        Assert.DoesNotContain("No se escribió nada", result.Text); // false once the preset is on the pedal
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[6]);

        h.Link.Scenes.OnRead = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        for (int i = 0; i < 3; i++) Assert.Equal(original[i], h.Link.Bank.Slots[5 + i]);
        Assert.Empty(h.Link.Scenes.Banks);
    }

    [Fact]
    public async Task EachBankIsBuiltAfterItsOwnPresetIsStoredSoOldOccupantsOfAnyModelDoNotMatter()
    {
        // Every slot of the run held other models than its song (the bundled cleared preset): the firmware rejects a bank seeded from them.
        var scenes = h.Link.Scenes!;
        var presetWhenImported = new Dictionary<int, byte[]>();
        scenes.OnWrite = slot => presetWhenImported[slot] = (byte[])h.Link.Bank.Slots[slot].Clone();

        Json(await h.Call("load_setlist", Args()));

        Assert.Equal(0, scenes.Rejected);
        Assert.Equal(Built("01-Chocolate"), presetWhenImported[5]); // the plain write came first, the import found the new preset stored
        Assert.Equal(Built("02-The-Sound"), presetWhenImported[6]);
        Assert.Equal(Built("03-Robbers"), presetWhenImported[7]);
        Assert.Equal(3, scenes.Calls.Count(c => c == "create 8")); // each bank seeded like create_scenes
    }

    // ---------- L5 follow-up (review-3f3649333e3812d7 R3-001/R4): a slot whose write threw is reread, not assumed unwritten ----------

    [Fact]
    public async Task ASlotWhoseWriteThrewButProvablyDidNotChangeIsReportedAsUnwritten()
    {
        h.Link.Bank.FailWriteAt = slot => slot == 6 ? new IOException("USB cae") : null; // thrown before the pedal stored anything

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 02-C: USB cae", result.Text);
        Assert.Contains("escritas: 02-B", result.Text);
        Assert.Contains("sin escribir: 02-C, 02-D", result.Text);
        Assert.DoesNotContain("estado desconocido", result.Text);
        Assert.DoesNotContain("preset escrito", result.Text);
    }

    [Fact]
    public async Task ASlotWhoseWriteThrewAfterThePedalStoredItIsReportedAsUnknownState()
    {
        byte[][] original = [.. Enumerable.Range(5, 3).Select(i => (byte[])h.Link.Bank.Slots[i].Clone())];
        h.Link.Bank.FailAfterWriteAt = slot => slot == 6 ? new IOException("USB cae") : null; // the pedal stored it, then the link dropped

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 02-C: USB cae", result.Text);
        Assert.Contains("escritas: 02-B", result.Text);
        Assert.Contains("estado desconocido: 02-C (la relectura difiere del estado anterior)", result.Text);
        Assert.Contains("sin escribir: 02-D", result.Text);
        Assert.DoesNotContain("sin escribir: 02-C", result.Text);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[6]); // what the reread saw: the new preset is on the pedal
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);

        h.Link.Bank.FailAfterWriteAt = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        for (int i = 0; i < 3; i++) Assert.Equal(original[i], h.Link.Bank.Slots[5 + i]); // undo restores the unknown slot too
    }

    [Fact]
    public async Task ASlotWhoseWriteThrewAndCannotBeRereadSaysTheRereadFailedToo()
    {
        bool armed = false;
        h.Link.Bank.FailWriteAt = slot =>
        {
            if (slot != 6) return null;
            armed = true;
            return new IOException("USB cae");
        };
        h.Link.Scenes!.OnRead = _ =>
        {
            if (!armed) return;
            armed = false; // only the reread of the failed slot fails; the readback of the written ones works
            throw new IOException("lectura caída");
        };

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 02-C: USB cae", result.Text);
        Assert.Contains("estado desconocido: 02-C (no se pudo releer: lectura caída)", result.Text);
        Assert.Contains("sin escribir: 02-D", result.Text);
        Assert.DoesNotContain("sin escribir: 02-C", result.Text);
    }

    [Fact]
    public async Task APresetOnlySlotWhoseWriteThrewAfterTheChangeIsAlsoReportedAsUnknownState()
    {
        int writes = 0;
        h.Link.Bank.OnWrite = () =>
        {
            if (++writes != 2) return;
            // The second write reaches the slot, then the link drops (the fake stores before FailWrite is checked only in the scene path).
            h.Link.Bank.Slots[6] = Built("02-The-Sound");
            h.Link.Bank.FailWrite = new IOException("USB cae");
        };

        var result = await h.Call("load_setlist", new { songsFile = The1975, songs = Three, firstSlot = First, scenes = false });

        Assert.True(result.IsError);
        Assert.Contains("estado desconocido: 02-C", result.Text);
        Assert.Contains("sin escribir: 02-D", result.Text);
    }

    [Fact]
    public async Task AFirstSlotThatFailsReportsNothingWritten()
    {
        h.Link.Bank.FailWriteAt = slot => slot == 5 ? new IOException("USB cae") : null;

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 02-B: USB cae", result.Text);
        Assert.Contains("escritas: ninguna", result.Text);
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);
    }

    [Fact]
    public async Task AReadbackThatDiffersIsReportedPerSlotAndKeepsTheJournal()
    {
        h.Link.Scenes!.StoreDifferent = view => view with { Scenes = [.. view.Scenes.Skip(1)] };

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("las escenas de 02-B no coinciden", result.Text);
        Assert.Contains("las escenas de 02-D no coinciden", result.Text);
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);
    }

    [Fact]
    public async Task APresetThePedalStoredDifferentlyIsReportedWithTheSlot()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);
        h.Link.Bank.ReadbackOverride = Presets.Named("OTRO");

        var result = await h.Call("load_setlist", new { songsFile = The1975, songs = Three, firstSlot = First, scenes = false });

        Assert.True(result.IsError);
        Assert.Contains("02-B", result.Text);
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);
    }

    // ---------- refusals: nothing is sent ----------

    [Fact]
    public async Task AnInvalidSongIsRefusedWithTheExactBuildErrorNamingIt()
    {
        string path = Variant((_, songs) => songs[1]!["blocks"]!["AMP"]!["params"]!["Gain"] = 150.0);

        var result = await h.Call("load_setlist", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal("Canción no válida: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnInvalidSceneIsRefusedWithTheExactBuildErrorNamingTheSong()
    {
        string path = Variant((_, songs) => songs[2]!["scenes"]!["B"]!["changes"]!["DLY"]!["params"]!["Feedback"] = 250.0);

        var result = await h.Call("load_setlist", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal("Canción no válida: 03-Robbers: scene B: DLY Tape: Feedback=250 outside 0..100." + Nothing, result.Text);
        NothingChanged();
    }

    [Theory]
    [InlineData(255, 2, "No caben 2 canciones desde 64-D: el setlist llegaría más allá de 64-D (desde esa posición caben 1).")]
    [InlineData(254, 3, "No caben 3 canciones desde 64-C: el setlist llegaría más allá de 64-D (desde esa posición caben 2).")]
    public async Task ARangePast64DIsRefused(int first, int count, string expected)
    {
        var result = await h.Call("load_setlist", Args(Three.Take(count).ToArray(), first: first));

        Assert.True(result.IsError);
        Assert.Equal(expected + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ADuplicateSongIsRefused()
    {
        var byName = await h.Call("load_setlist", Args(["01-Chocolate", "02-The-Sound", "chocolate"]));

        Assert.True(byName.IsError);
        Assert.Equal("«chocolate» repite la canción «01-Chocolate» (ya es la número 1 de la lista); cada canción se escribe una sola vez." + Nothing, byName.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnEmptyListIsRefused()
    {
        var result = await h.Call("load_setlist", Args([]));

        Assert.True(result.IsError);
        Assert.Equal("«songs» necesita al menos una canción." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnUnknownOrAmbiguousSongIsRefusedLikeLoadSong()
    {
        var unknown = await h.Call("load_setlist", Args(["01-Chocolate", "Nope"]));
        var files = SongsFile.Load(The1975).Songs.Select(s => s.File);
        Assert.Equal($"No hay ninguna canción «Nope» en {The1975}; las canciones son: {string.Join(", ", files)}." + Nothing, unknown.Text);
        NothingChanged();

        string path = Variant((_, songs) => songs[1]!["song"] = "Chocolate");
        var ambiguous = await h.Call("load_setlist", Args(["Chocolate"], file: path));
        Assert.Equal($"«Chocolate» corresponde a varias canciones de {path}: 01-Chocolate, 02-The-Sound; usa el nombre de archivo de la canción (file)." + Nothing, ambiguous.Text);
        NothingChanged();
    }

    [Fact]
    public async Task WithoutSceneFirmwareItIsRefusedAndPresetOnlyIsOffered()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Equal("La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom." +
            " Para cargar solo los presets, sin escenas, llama con scenes: false." + Nothing, result.Text);
        NothingChanged();
        Assert.Empty(h.Link.Scenes!.Calls.Where(c => !c.StartsWith("read", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ASongWithoutScenesIsRefusedUnlessPresetOnlyIsAsked()
    {
        string path = Variant((_, songs) => songs[1]!.AsObject().Remove("scenes"));

        var refused = await h.Call("load_setlist", Args(file: path));

        Assert.True(refused.IsError);
        Assert.Equal("La canción «02-The-Sound» no define escenas; para cargar solo los presets llama con scenes: false." + Nothing, refused.Text);
        NothingChanged();

        var presetOnly = await h.Call("load_setlist", new { songsFile = path, songs = Three, firstSlot = First, scenes = false });

        Assert.False(presetOnly.IsError, presetOnly.Text);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[6]);
    }

    [Fact]
    public async Task ASceneMemoryOverThePedalsLimitIsRefusedNamingTheSongAndSlot()
    {
        h.Link.Scenes!.FilledBankBytes = 381;

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Equal("Las escenas de «01-Chocolate» (02-B) no caben en la memoria de escenas de la pedalera: se estiman 381 bytes y el límite es 380." + Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASceneWordThePedalsScenesDoNotOwnIsRefusedNamingTheSong()
    {
        h.Link.Scenes!.EmptyOwned = new ushort[11];

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.StartsWith("«01-Chocolate» (02-B): Escena A: Las escenas no guardan «Mix» de DLY; no guardan ningún parámetro de ese bloque.", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ABadSongsFileIsRefusedWithTheUsualClosing()
    {
        string missing = Path.Combine(h.Folder, "missing.json");
        Assert.Equal($"No existe el archivo {missing}." + Nothing, (await h.Call("load_setlist", Args(file: missing))).Text);
        string text = Path.Combine(h.Folder, "songs.txt");
        File.WriteAllText(text, "{}");
        Assert.Equal($"Solo se aceptan archivos .json: {text}." + Nothing, (await h.Call("load_setlist", Args(file: text))).Text);
        string invalid = Path.Combine(h.Folder, "invalid.json");
        File.WriteAllText(invalid, "x");
        Assert.Equal("Archivo de canciones no válido: invalid songs file: 'x' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0." + Nothing, (await h.Call("load_setlist", Args(file: invalid))).Text);
        Assert.EndsWith(Nothing, (await h.Call("load_setlist", Args(file: "songs\0.json"))).Text);
        NothingChanged();
    }

    [Fact]
    public async Task ArgumentsAreChecked()
    {
        var unknown = await h.Call("load_setlist", new { songsFile = The1975, songs = Three, firstSlot = First, slot = 1 });
        Assert.StartsWith("Argumento desconocido «slot» para load_setlist", unknown.Text);
        var noSongs = await h.Call("load_setlist", new { songsFile = The1975, firstSlot = First });
        Assert.Equal("Falta el argumento «songs»." + Nothing, noSongs.Text);
        var notList = await h.Call("load_setlist", new { songsFile = The1975, songs = "01-Chocolate", firstSlot = First });
        Assert.Equal("«songs» debe ser una lista de canciones." + Nothing, notList.Text);
        var notText = await h.Call("load_setlist", new { songsFile = The1975, songs = new object[] { "01-Chocolate", 3 }, firstSlot = First });
        Assert.Equal("«songs» debe tener solo nombres de canción (texto); el elemento 2 no lo es." + Nothing, notText.Text);
        var blank = await h.Call("load_setlist", new { songsFile = The1975, songs = new[] { "01-Chocolate", "  " }, firstSlot = First });
        Assert.Equal("«songs» debe tener solo nombres de canción (texto); el elemento 2 no lo es." + Nothing, blank.Text);
        var noFile = await h.Call("load_setlist", new { songs = Three, firstSlot = First });
        Assert.Equal("Falta el argumento «songsFile»." + Nothing, noFile.Text);
        var noFirst = await h.Call("load_setlist", new { songsFile = The1975, songs = Three });
        Assert.StartsWith("Posición no válida en «firstSlot»", noFirst.Text);
        var badScenes = await h.Call("load_setlist", new { songsFile = The1975, songs = Three, firstSlot = First, scenes = "no" });
        Assert.Equal("«scenes» debe ser true o false." + Nothing, badScenes.Text);
        NothingChanged();
    }

    [Fact]
    public async Task WithoutAPedalItIsRefusedAndNothingIsOpened()
    {
        h.Link.Available = false;

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("No hay ninguna GP-200", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task ASlotThatChangesWhileTheDialogIsOpenIsRefusedAndNothingIsWritten()
    {
        h.Approver.During = _ =>
        {
            h.Link.Bank.Slots[6] = Presets.Named("Changed");
            return Task.CompletedTask;
        };

        var result = await h.Call("load_setlist", Args());

        Assert.True(result.IsError);
        Assert.Contains("02-C", result.Text);
        Assert.Contains("cambió mientras se pedía la aprobación", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal(WriteJournal.Changed, OnlyEntry(out _).Status);
    }

    // ---------- text from the songs file in the dialog (review R1-dialog-untrusted-text) ----------

    [Fact]
    public async Task TextFromTheSongsFileCannotFakeDialogLines()
    {
        string path = Variant((root, songs) =>
        {
            root["artist"] = "The 1975\nFALSO: aprobado por permiso";
            songs[0]!["song"] = "Chocolate\r\n\r\nAtención: se sobrescribe «Nada» en 99-Z.\u202e";
            songs[1]!["song"] = new string('x', 200);
        });

        Json(await h.Call("load_setlist", Args(file: path)));

        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.DoesNotContain(message.Split('\n'), line => line.StartsWith("Atención", StringComparison.Ordinal) || line.StartsWith("FALSO", StringComparison.Ordinal));
        Assert.All(message, c => Assert.True(c == '\n' || !(char.IsControl(c) || c is '\u2028' or '\u2029' or '\u202e'), $"U+{(int)c:X4} in the dialog"));
        Assert.Contains("(The 1975 FALSO: aprobado por permiso)", message);
        Assert.Contains("(Chocolate Atención: se sobrescribe «Nada» en 99-Z.; escenas", message);
        Assert.Contains("(" + new string('x', 59) + "…; escenas", message);
    }

    // ---------- agent mode: group write; a non-empty slot always asks ----------

    [Fact]
    public void LoadSetlistIsInTheWriteGroup() => Assert.Equal(AgentActions.Write, AgentActions.GroupOf("load_setlist"));

    [Fact]
    public async Task AWriteGrantApprovesEmptySlotsWithoutTheDialogButAnOccupiedOneAlwaysAsks()
    {
        string root = Path.Combine("/tmp", $"gpg-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(root);
        string channel = Path.Combine(root, AgentGrantChannel.DirectoryName);
        var grant = new AgentGrant(AgentGrants.Version, [AgentActions.Write], [new SlotRange(0, 255)], DateTime.UtcNow);
        using var app = AgentGrantServer.Start(channel, () => grant);
        h.Tools.Grants = new AgentGrantClient(channel) { PeerProblem = peer => peer.Pid == Environment.ProcessId ? null : "no es la app" };
        h.Approver.Answer = false; // a dialog would refuse: a write proves it was not asked
        try
        {
            var empty = Json(await h.Call("load_setlist", Args(drums: false)));

            Assert.Empty(h.Approver.Requests);
            Assert.True(empty["verified"]!.GetValue<bool>());
            Assert.Equal("aprobado por permiso", JsonNode.Parse(File.ReadAllText(Path.Combine(empty["journal"]!.GetValue<string>(), WriteJournal.EntryFile)))!["Approval"]!.GetValue<string>());

            var occupied = await h.Call("load_setlist", Args(["04-Somebody-Else", "05-Sex"], first: 2)); // 01-C is occupied

            Assert.True(occupied.IsError); // the dialog was shown and refused
            var request = Assert.Single(h.Approver.Requests);
            Assert.Contains("«Preset 2»", request.Message);
            Assert.Equal(Presets.Named("Preset 2"), h.Link.Bank.Slots[2]);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task AGrantThatDoesNotCoverEverySlotStillAsks()
    {
        string root = Path.Combine("/tmp", $"gpg-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(root);
        string channel = Path.Combine(root, AgentGrantChannel.DirectoryName);
        var grant = new AgentGrant(AgentGrants.Version, [AgentActions.Write], [new SlotRange(5, 6)], DateTime.UtcNow); // 02-D (7) is outside
        using var app = AgentGrantServer.Start(channel, () => grant);
        h.Tools.Grants = new AgentGrantClient(channel) { PeerProblem = peer => peer.Pid == Environment.ProcessId ? null : "no es la app" };
        h.Approver.Answer = false;
        try
        {
            var result = await h.Call("load_setlist", Args());

            Assert.True(result.IsError);
            Assert.Single(h.Approver.Requests);
            Assert.False(h.Link.Bank.Wrote);
        }
        finally { Directory.Delete(root, true); }
    }
}
