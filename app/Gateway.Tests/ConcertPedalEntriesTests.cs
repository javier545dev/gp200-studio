using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/concert-mode.md T7/S7: a concert entry may be <c>{ "pedalSlot": "45-B", "slot"?, "notes"?, "sections"? }</c>, a preset that already sits in the pedal.
/// read_concert / list_concerts show it (source -> target, the source name when connected); load_concert copies it WITH its scene bank (and 0.8.5 names) to the
/// entry's slot inside the SAME guarded run as the songs (one approval, journal of every target, readback, undo, stop on failure). An entry whose source is its
/// own target is used in place: read, never written. The sources are read before the first write; the originals are never modified. The pedal is a fake.
/// Fixture: 45-B (177) holds "Lead Tone" with eight scenes (A = a changed VOL word) and 0.8.5 names; 20-B (77) holds "Old Preset" with an old bank; 30-A (116) holds
/// "Keep Me" with a bank (used in place); 01-B (1) holds "Preset 1".
/// </summary>
public class ConcertPedalEntriesTests : IDisposable
{
    const string Songs = "presets/songs/the-1975.json";
    const int Lead = 177, Target = 77, Keep = 116;
    static readonly byte[] Names = [3, 0, 7, 0, 0, 0, 0, 0];

    readonly Harness h = new();
    readonly string repo;

    public ConcertPedalEntriesTests()
    {
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        repo = Path.Combine(h.Folder, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "presets", "songs"));
        Directory.CreateDirectory(Path.Combine(repo, "presets", "concerts"));
        File.Copy(RepoFile("presets", "songs", "the-1975.json"), Path.Combine(repo, Songs));
        Firmware085();
        h.Link.Bank.Slots[Lead] = Presets.Named("Lead Tone");
        h.Link.Bank.Slots[Target] = Presets.Named("Old Preset");
        h.Link.Bank.Slots[Keep] = Presets.Named("Keep Me");
        LeadBank = h.Link.Scenes.WithScene(h.Link.Scenes.Bank(Lead, 8, OwnsAll(), Names), 0, [(7, 0, 42f)], []);
        h.Link.Scenes.Banks[Lead] = LeadBank;
        OldBank = h.Link.Scenes.Bank(Target, 8, OwnsAll());
        KeepBank = h.Link.Scenes.Bank(Keep, 4, OwnsAll());
    }

    readonly SceneBank LeadBank, OldBank, KeepBank;

    public void Dispose() => h.Dispose();

    const uint Flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission;

    void Firmware085() => h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: true);
    void Firmware084() => h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: false);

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

    string Concert(string file, object concert)
    {
        string path = Path.Combine(ConcertsFolder, file + ".json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(concert));
        return path;
    }

    static object Song(string song, object? slot = null) =>
        new Dictionary<string, object?> { ["songsFile"] = Songs, ["song"] = song, ["slot"] = slot }.Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value);

    static object Pedal(string source, object? slot = null, object? sections = null, string? notes = null) =>
        new Dictionary<string, object?> { ["pedalSlot"] = source, ["slot"] = slot, ["sections"] = sections, ["notes"] = notes }
            .Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value);

    /// <summary>Chocolate -> 20-A (76), Lead Tone copied 45-B -> 20-B (77), Keep Me in place at 30-A (116), The Sound -> 20-C (78).</summary>
    string Mixed(string name = "Mixed") => Concert("mixed", new
    {
        name,
        firstSlot = "20-A",
        songs = new object[] { Song("01-Chocolate"), Pedal("45-B"), Pedal("30-A", "30-A"), Song("02-The-Sound") },
    });

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    void NothingChanged()
    {
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Empty(h.Approver.Requests);
        Assert.False(Directory.Exists(h.Paths.Journal));
    }

    void OriginalsUntouched()
    {
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Lead]);
        Assert.Same(LeadBank, h.Link.Scenes!.Banks[Lead]);
        Assert.Equal(Presets.Named("Keep Me"), h.Link.Bank.Slots[Keep]);
        Assert.Same(KeepBank, h.Link.Scenes.Banks[Keep]);
        Assert.DoesNotContain(h.Link.Bank.Calls, c => c == $"write {Lead}" || c == $"write {Keep}");
        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c == $"write {Lead}" || c == $"write {Keep}");
    }

    JournalEntry OnlyEntry(out string folder)
    {
        folder = Directory.GetDirectories(h.Paths.Journal).Single();
        return WriteJournal.Read(folder);
    }

    // ---------- load_concert: songs + pedal copies + in place, one guarded run ----------

    [Fact]
    public async Task AMixedConcertWritesSongsAndCopiesInListOrderWithOneApprovalNamingSourceAndTarget()
    {
        var json = Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        var request = Assert.Single(h.Approver.Requests); // ONE dialog for songs, copies and in-place entries
        Assert.Equal("GP-200 · Cargar concierto del agente", request.Title);
        Assert.Contains("45-B «Lead Tone» -> 20-B (reemplaza «Old Preset»)", request.Message);
        Assert.Contains("30-A «Keep Me» se usa en su sitio", request.Message);
        Assert.Contains("20-A: (vacía) -> «75 Chocolate»", request.Message);
        Assert.Contains("20-C: (vacía) -> «75 The Sound»", request.Message);
        Assert.Contains("Atención: se sobrescribe 1 preset: 20-B «Old Preset».", request.Message);
        Assert.DoesNotContain("30-A «Keep Me» ->", request.Message);
        // Written in the concert's order; the in-place entry is not a write.
        Assert.Equal([$"write 76", $"write {Target}", "write 78"], h.Link.Bank.Calls.Where(c => c.StartsWith("write", StringComparison.Ordinal)));
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[76]);
        Assert.Equal(Built("02-The-Sound"), h.Link.Bank.Slots[78]);
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Target]);
        Assert.Equal(0, h.Link.Scenes!.Rejected);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(["20-A", "20-B", "20-C"], json["slots"]!.AsArray().Select(s => s!.GetValue<string>()));
        var entries = json["songs"]!.AsArray();
        Assert.Equal(4, entries.Count);
        Assert.Equal(["song", "pedal", "pedal", "song"], entries.Select(e => e!["kind"]!.GetValue<string>()));
        Assert.Equal("45-B", entries[1]!["source"]!.GetValue<string>());
        Assert.Equal("20-B", entries[1]!["position"]!.GetValue<string>());
        Assert.False(entries[1]!["inPlace"]!.GetValue<bool>());
        Assert.True(entries[2]!["inPlace"]!.GetValue<bool>());
        Assert.Equal("Keep Me", entries[2]!["name"]!.GetValue<string>());
        OriginalsUntouched();
    }

    [Fact]
    public async Task TheCopiedPresetCarriesItsSceneBankAndNamesAndTheSourceStaysAsItWas()
    {
        Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        var copied = h.Link.Scenes!.Banks[Target];
        Assert.NotSame(LeadBank, copied);
        Assert.Equal(8, copied.View.Count);
        Assert.Equal(42f, copied.View.Scenes[0][7].Values[0]);
        Assert.Equal(LeadBank.View.Scenes[3][7].Values[0], copied.View.Scenes[3][7].Values[0]);
        Assert.Equal(Names, copied.View.NameIds);
        Assert.Equal(Names, h.Link.Scenes.PersistedNames(Target)); // the names changed, so the persisting step followed the import
        Assert.Contains($"persist {Target}", h.Link.Scenes.Calls);
        Assert.Equal(0, h.Link.Scenes.Rejected);
        // The songs of the same run kept their own two-phase write.
        Assert.Equal(8, h.Link.Scenes.Banks[76].View.Count);
        OriginalsUntouched();
    }

    /// <summary>
    /// Real failure (Custom 0.8.5, 01-A -> 21-D): the copy's bank was the SOURCE's rebased, so its snapshot named the source slot and the firmware refused it
    /// ("Scene identity/order does not match the native preset"). The bank the copy imports is built from the fresh bank the pedal reports for the TARGET.
    /// </summary>
    [Fact]
    public async Task TheCopyImportsABankBuiltFromTheTargetsFreshBankNotTheSourcesSnapshot()
    {
        bool before = LeadBank.View.Scenes[1][2].Enabled;
        h.Link.Scenes!.Banks[Lead] = h.Link.Scenes.WithScene(LeadBank, 1, [], [(2, !before)]);

        var json = Json(await h.Call("load_concert", new { concert = Concert("one", new { name = "One", firstSlot = "20-B", songs = new object[] { Pedal("45-B") } }), drums = false }));

        Assert.Equal(0, h.Link.Scenes.Rejected);
        Assert.True(json["verified"]!.GetValue<bool>());
        var copied = h.Link.Scenes.Banks[Target];
        Assert.Equal(Target, h.Link.Scenes.SnapshotSlotOf(copied)); // the target's slot, not the source's (Lead)
        Assert.DoesNotContain("rebase", h.Link.Scenes.Calls);
        Assert.Equal(!before, copied.View.Scenes[1][2].Enabled); // the switches of every block come along
        Assert.Equal(42f, copied.View.Scenes[0][7].Values[0]);
        Assert.Equal(Names, copied.View.NameIds);
    }

    [Fact]
    public async Task AWordTheSourceScenesOwnButTheTargetsFreshBankDoesNotOfferRefusesAfterThePlainWrite()
    {
        ushort[] owned = OwnsAll();
        owned[7] &= 0x7ffe; // the target's fresh bank no longer lets the Scenes own VOL word 0 (the source's scene A changed it)
        h.Link.Scenes!.EmptyOwned = owned;

        var result = await h.Call("load_concert", new { concert = Concert("one", new { name = "One", firstSlot = "20-B", songs = new object[] { Pedal("45-B") } }), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 20-B: preset escrito, escenas no: Escena A: la pedalera ya no deja guardar en las escenas", result.Text);
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Target]); // the plain preset stays written; undo restores it
        Assert.Equal(0, h.Link.Scenes.Rejected);
        OriginalsUntouched();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASourceWithoutSceneNamesSendsNoPersistingStepOnA085OrA084Firmware(bool firmware085)
    {
        if (!firmware085) Firmware084();
        h.Link.Scenes!.Banks[Lead] = h.Link.Scenes.Bank(Lead, 8, OwnsAll()); // the bank a pedal without names reports

        Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c.StartsWith("persist", StringComparison.Ordinal));
        Assert.Equal(8, h.Link.Scenes.Banks[Target].View.Count);
        Assert.Null(h.Link.Scenes.Banks[Target].View.NameIds);
    }

    [Fact]
    public async Task TheJournalHoldsTheBeforeOfEveryTargetAndNothingOfSourcesOrInPlaceEntries()
    {
        var json = Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        var entry = OnlyEntry(out string folder);
        Assert.Equal("load_concert", entry.Tool);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.Equal([76, Target, 78], entry.Slots);
        Assert.Equal(Presets.Named("Old Preset"), File.ReadAllBytes(Path.Combine(folder, "antes-20-B.prst")));
        Assert.True(File.Exists(Path.Combine(folder, "antes-20-B.gpscene")));
        Assert.False(File.Exists(Path.Combine(folder, "antes-45-B.prst")));
        Assert.False(File.Exists(Path.Combine(folder, "antes-30-A.prst")));
        Assert.True(File.Exists(Path.Combine(folder, "despues-20-B.gpscene")));
        Assert.Equal(folder, json["journal"]!.GetValue<string>());
    }

    [Fact]
    public async Task TheJournalIsOnDiskBeforeTheDialogAndBeforeTheFirstSend()
    {
        bool sentBeforeDialog = true;
        string? folderAtDialog = null;
        h.Approver.During = _ =>
        {
            folderAtDialog = Directory.GetDirectories(h.Paths.Journal).Single();
            sentBeforeDialog = h.Link.Bank.Wrote || h.Link.Scenes!.Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal));
            return Task.CompletedTask;
        };

        Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        Assert.False(sentBeforeDialog);
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-20-B.prst")));
        Assert.True(File.Exists(Path.Combine(folderAtDialog!, "antes-20-B.gpscene")));
    }

    [Fact]
    public async Task UndoRestoresEveryTargetOfTheMixedRunAndLeavesSourcesAlone()
    {
        Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));
        h.Approver.Requests.Clear();

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Single(h.Approver.Requests);
        Assert.Equal(Presets.Named("Old Preset"), h.Link.Bank.Slots[Target]);
        Assert.Equal(8, h.Link.Scenes!.Banks[Target].View.Count);
        Assert.Equal(OldBank.View.Scenes[0][7].Values[0], h.Link.Scenes.Banks[Target].View.Scenes[0][7].Values[0]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[76]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[78]);
        Assert.True(JsonNode.Parse(undo.Text)!["verified"]!.GetValue<bool>());
        OriginalsUntouched();
    }

    [Fact]
    public async Task ASourceThatALaterEntryOverwritesIsStillCopiedFromWhatItHeldBeforeTheRun()
    {
        // 45-B is copied to 20-A first; a later song then takes 45-B itself (the file check only forbids overwriting a source EARLIER).
        string path = Concert("later", new { name = "Later", songs = new object[] { Pedal("45-B", "20-A"), Song("01-Chocolate", "45-B") } });

        Json(await h.Call("load_concert", new { concert = path, drums = false }));

        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[76]);
        Assert.Equal(Names, h.Link.Scenes!.Banks[76].View.NameIds);
        Assert.Equal(42f, h.Link.Scenes.Banks[76].View.Scenes[0][7].Values[0]);
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[Lead]);
    }

    [Fact]
    public async Task TheSameSourceCopiedToTwoTargetsIsReadOnceAndWrittenTwice()
    {
        string path = Concert("twice", new { name = "Twice", songs = new object[] { Pedal("45-B", "20-A"), Pedal("45-B", "20-C") } });

        Json(await h.Call("load_concert", new { concert = path, drums = false }));

        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[76]);
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[78]);
        // Read once before any write, and once more after the approval to prove it did not change (the second copy reuses the first read).
        Assert.Equal(2, h.Link.Scenes!.Calls.Count(c => c == $"read {Lead}"));
    }

    [Fact]
    public async Task TheSourceWithoutASceneBankIsCopiedAsAPlainPresetAndTheTargetsOldBankIsGone()
    {
        h.Link.Scenes!.Banks.Remove(Lead);

        Json(await h.Call("load_concert", new { concert = Mixed(), drums = false }));

        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Target]);
        Assert.False(h.Link.Scenes.Banks.ContainsKey(Target)); // the plain write cleared the old bank, as for a song without scenes
        Assert.DoesNotContain($"write {Target}", h.Link.Scenes.Calls);
    }

    [Fact]
    public async Task ThePresetOnlyFlagCopiesJustThePresetAndSaysSo()
    {
        Json(await h.Call("load_concert", new { concert = Mixed(), scenes = false, drums = false }));

        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("solo los presets", request.Message);
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Target]);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.False(h.Link.Scenes.Banks.ContainsKey(Target));
    }

    [Fact]
    public async Task AConcertWhereEveryEntryIsInPlaceWritesNothingAndSaysWhy()
    {
        string path = Concert("stay", new { name = "Stay", songs = new object[] { Pedal("30-A", "30-A") } });

        var json = Json(await h.Call("load_concert", new { concert = path, drums = false }));

        Assert.False(json["written"]!.GetValue<bool>());
        Assert.Equal("Keep Me", json["songs"]![0]!["name"]!.GetValue<string>());
        Assert.True(json["songs"]![0]!["inPlace"]!.GetValue<bool>());
        NothingChanged();
        OriginalsUntouched();
    }

    // ---------- refusals: before anything is sent ----------

    [Fact]
    public async Task ASectionNamingASceneTheSourceLacksRefusesBeforeAnythingIsSent()
    {
        h.Link.Scenes!.Banks[Lead] = h.Link.Scenes.Bank(Lead, 4, OwnsAll());
        string path = Concert("short", new
        {
            name = "Short", songs = new object[] { Pedal("45-B", "20-A", new[] { new { label = "Puente", scene = "F" } }) },
        });

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("45-B", result.Text);
        Assert.Contains("Puente", result.Text);
        Assert.Contains("escena F", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASectionOnASourceWithoutScenesRefusesButBaseAndExistingScenesAreAccepted()
    {
        h.Link.Scenes!.Banks.Remove(Lead);
        string bad = Concert("bad", new { name = "Bad", songs = new object[] { Pedal("45-B", "20-A", new[] { new { label = "Verso", scene = "A" } }) } });

        var refused = await h.Call("load_concert", new { concert = bad, drums = false });

        Assert.True(refused.IsError);
        Assert.Contains("no tiene escenas", refused.Text);
        NothingChanged();

        string good = Concert("good", new { name = "Good", songs = new object[] { Pedal("45-B", "20-A", new[] { new { label = "Limpio", scene = "BASE" } }) } });
        Assert.False((await h.Call("load_concert", new { concert = good, drums = false })).IsError);
    }

    [Fact]
    public async Task SectionsOfAnInPlaceEntryAreCheckedAgainstItsBankToo()
    {
        string path = Concert("stay-bad", new
        {
            name = "StayBad", songs = new object[] { Song("01-Chocolate", "20-A"), Pedal("30-A", "30-A", new[] { new { label = "Solo", scene = "H" } }) },
        });

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("30-A", result.Text);
        Assert.Contains("4 escenas", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnEmptySourceIsRefusedBeforeAnythingIsSent()
    {
        string path = Concert("empty", new { name = "Empty", songs = new object[] { Song("01-Chocolate", "20-A"), Pedal("60-D", "20-B") } });

        var result = await h.Call("load_concert", new { concert = path, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("60-D", result.Text);
        Assert.Contains("vacía", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASourceWithAModelTheCatalogDoesNotKnowIsRefused()
    {
        h.Link.Bank.Slots[Lead] = Presets.WithUnknownModel("Lead Tone", 3);

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("Modelos que no existen en el catálogo", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ADropTuneSourceIsRefusedLikeAnUnsupportedOne()
    {
        h.Link.Bank.Slots[Lead] = Presets.WithModel("Lead Tone", 1, 0x0400f084);

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("Drop Tune", result.Text);
        Assert.Contains("45-B", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AConcertWithPedalCopiesIsRefusedWithoutScenesFirmwareAndOffersPresetsOnly()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 0, [1, 2, 3, 4]);

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("scenes: false", result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASourceThatChangesWhileTheDialogIsOpenRefusesAndWritesNothing()
    {
        h.Approver.During = _ =>
        {
            h.Link.Bank.Slots[Lead] = Presets.Named("Somebody Else");
            return Task.CompletedTask;
        };

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("45-B", result.Text);
        Assert.Contains("cambió", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(WriteJournal.Cancelled, OnlyEntry(out _).Status);
    }

    [Fact]
    public async Task ADeclinedDialogWritesNothing()
    {
        h.Approver.Answer = false;

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        OriginalsUntouched();
    }

    // ---------- a slot that fails half way ----------

    [Fact]
    public async Task ACopyThatFailsStopsTheRunReportsWhatWasWrittenAndUndoRestoresEverything()
    {
        h.Link.Bank.FailWriteAt = slot => slot == Target ? new IOException("USB cae") : null;

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 20-B: USB cae", result.Text);
        Assert.Contains("escritas: 20-A", result.Text);
        Assert.Contains("sin escribir: 20-B, 20-C", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        Assert.Equal(Built("01-Chocolate"), h.Link.Bank.Slots[76]);
        Assert.Equal(Presets.Named("Old Preset"), h.Link.Bank.Slots[Target]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[78]); // never sent
        Assert.Equal(WriteJournal.Mismatch, OnlyEntry(out _).Status);

        h.Link.Bank.FailWriteAt = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[76]);
        Assert.Equal(Presets.Named("Old Preset"), h.Link.Bank.Slots[Target]);
        OriginalsUntouched();
    }

    [Fact]
    public async Task ACopyWhoseSceneBankFailsReportsPresetWrittenScenesNotAndUndoRestores()
    {
        h.Link.Scenes!.FailWriteAt = slot => slot == Target ? new IOException("banco no") : null;

        var result = await h.Call("load_concert", new { concert = Mixed(), drums = false });

        Assert.True(result.IsError);
        Assert.Contains("se detuvo en 20-B: preset escrito, escenas no: banco no", result.Text);
        Assert.Contains("escritas: 20-A", result.Text);
        Assert.Contains("sin escribir: 20-C", result.Text);
        Assert.Equal(Presets.Named("Lead Tone"), h.Link.Bank.Slots[Target]);

        h.Link.Scenes.FailWriteAt = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(Presets.Named("Old Preset"), h.Link.Bank.Slots[Target]);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[76]);
        OriginalsUntouched();
    }

    // ---------- read_concert / list_concerts ----------

    [Fact]
    public async Task ReadConcertShowsPedalEntriesWithSourceTargetAndTheSourceNameWhenConnected()
    {
        var json = Json(await h.Call("read_concert", new { concert = Mixed(), folder = ConcertsFolder }));

        var entries = json["songs"]!.AsArray();
        Assert.Equal(4, entries.Count);
        Assert.Equal(["song", "pedal", "pedal", "song"], entries.Select(e => e!["kind"]!.GetValue<string>()));
        var copy = entries[1]!;
        Assert.Equal("45-B", copy["sourcePosition"]!.GetValue<string>());
        Assert.Equal(Lead, copy["sourceSlot"]!.GetValue<int>());
        Assert.Equal("20-B", copy["position"]!.GetValue<string>());
        Assert.Equal("Lead Tone", copy["sourceName"]!.GetValue<string>());
        Assert.False(copy["inPlace"]!.GetValue<bool>());
        Assert.Contains("45-B", copy["line"]!.GetValue<string>());
        Assert.Contains("20-B", copy["line"]!.GetValue<string>());
        Assert.True(entries[2]!["inPlace"]!.GetValue<bool>());
        Assert.Equal("Keep Me", entries[2]!["sourceName"]!.GetValue<string>());
        Assert.Equal("01-Chocolate", entries[0]!["song"]!.GetValue<string>());
        // Read-only: nothing written, no dialog, no journal.
        NothingChanged();
    }

    [Fact]
    public async Task ReadConcertWithoutAPedalStillListsTheEntriesWithoutNames()
    {
        h.Link.Available = false;

        var json = Json(await h.Call("read_concert", new { concert = Mixed(), folder = ConcertsFolder }));

        var copy = json["songs"]![1]!;
        Assert.Equal("45-B", copy["sourcePosition"]!.GetValue<string>());
        Assert.Null(copy["sourceName"]);
        Assert.NotNull(json["pedalNote"]);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task ReadConcertWhileTheAppHoldsThePedalStillAnswersWithoutNames()
    {
        h.AppHoldsThePedal();

        var json = Json(await h.Call("read_concert", new { concert = Mixed(), folder = ConcertsFolder }));

        Assert.Null(json["songs"]![1]!["sourceName"]);
        Assert.NotNull(json["pedalNote"]);
        Assert.Equal("45-B", json["songs"]![1]!["sourcePosition"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReadConcertOfASongsOnlyConcertNeverOpensThePedal()
    {
        string path = Concert("songs-only", new { name = "SongsOnly", songs = new object[] { Song("01-Chocolate", "20-A") } });

        var json = Json(await h.Call("read_concert", new { concert = path }));

        Assert.Equal("song", json["songs"]![0]!["kind"]!.GetValue<string>());
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task ListConcertsShowsThePedalEntriesOfEachConcert()
    {
        Mixed();

        var json = Json(await h.Call("list_concerts", new { folder = ConcertsFolder }));

        var concert = json["concerts"]!.AsArray().Single()!;
        Assert.Equal(4, concert["songs"]!.GetValue<int>());
        Assert.Equal(["20-A", "20-B", "30-A", "20-C"], concert["slots"]!.AsArray().Select(s => s!.GetValue<string>()));
        var pedal = concert["pedalEntries"]!.AsArray();
        Assert.Equal(2, pedal.Count);
        Assert.Equal(("45-B", "20-B", false), (pedal[0]!["source"]!.GetValue<string>(), pedal[0]!["target"]!.GetValue<string>(), pedal[0]!["inPlace"]!.GetValue<bool>()));
        Assert.Equal(("30-A", "30-A", true), (pedal[1]!["source"]!.GetValue<string>(), pedal[1]!["target"]!.GetValue<string>(), pedal[1]!["inPlace"]!.GetValue<bool>()));
        Assert.Equal(0, h.Link.Opened); // a listing never opens the pedal
        NothingChanged();
    }
}
