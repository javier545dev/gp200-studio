using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3, S5): Scene names stored on the pedal (Custom 0.8.5). pedal_status says whether the firmware has them,
/// read_scenes / read_preset report them, write_scene sets one (one of the 31 names or "letter") through the guarded flow, 0.8.4 refuses
/// with nothing sent, and load_song maps spec labels to names only on an exact case-insensitive match. Fakes only: no MIDI, no dialog.
/// </summary>
public class SceneNamesToolsTests : IDisposable
{
    const int Dly = 8, Mix = 0;
    const string Nothing = " No se escribió nada.";
    const int Empty = 5; // 02-B: "EMPTY"

    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static ushort[] OwnsDlyMix() { var owned = new ushort[11]; owned[Dly] = 1 << Mix; return owned; }
    static ushort[] OwnsAll() => [.. Enumerable.Repeat((ushort)0x7fff, 11)];
    static object Change(object module, string parameter, object value) => new { module, parameter, value };

    const uint Flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission;

    /// <summary>Custom 0.8.5: 7/8 answered with Scene names. 0.8.4 is the harness default (names not supported).</summary>
    void Firmware085() => h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: true);
    void Firmware084() => h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: false);

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }

    // ---------- S5: detection reaches the gateway ----------

    [Fact]
    public async Task PedalStatusSaysWhetherTheFirmwareStoresSceneNames()
    {
        Firmware085();
        Assert.True(Json(await h.Call("pedal_status"))["sceneNames"]!.GetValue<bool>());
        Firmware084();
        Assert.False(Json(await h.Call("pedal_status"))["sceneNames"]!.GetValue<bool>());
        h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4]); // 7/8 inconclusive
        Assert.False(Json(await h.Call("pedal_status"))["sceneNames"]!.GetValue<bool>());
    }

    // ---------- reading ----------

    [Fact]
    public async Task ReadScenesReportsTheNamesTheBankStores()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix(), [4, 0, 1, 0, 0, 0, 0, 0]);

        var json = Json(await h.Call("read_scenes", new { slot = 2 }));

        Assert.True(json["sceneNames"]!.GetValue<bool>());
        var states = json["states"]!.AsArray();
        Assert.Equal(["BASE", "A", "B", "C", "D"], states.Select(s => s!["scene"]!.GetValue<string>()));
        Assert.Null(states[0]!["name"]); // BASE is the saved preset: no name
        Assert.Equal(["Lead", "letter", "Clean", "letter"], states.Skip(1).Select(s => s!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task ReadScenesOn084HasNoNamesAndSaysSo()
    {
        Firmware084();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix());

        var json = Json(await h.Call("read_scenes", new { slot = 2 }));

        Assert.False(json["sceneNames"]!.GetValue<bool>());
        Assert.All(json["states"]!.AsArray(), s => Assert.Null(s!["name"]));
        Assert.Equal(["BASE", "A", "B", "C", "D"], json["states"]!.AsArray().Select(s => s!["scene"]!.GetValue<string>())); // the 0.8.4 output otherwise unchanged
    }

    [Fact]
    public async Task ReadPresetSceneSummaryIncludesTheNames()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix(), [0, 23, 0, 0, 0, 0, 0, 0]);

        var scenes = Json(await h.Call("read_preset", new { slot = 2 }))["scenes"]!;

        Assert.True(scenes["sceneNames"]!.GetValue<bool>());
        var list = scenes["scenes"]!.AsArray();
        Assert.Equal("letter", list[0]!["name"]!.GetValue<string>());
        Assert.Equal("Build Up", list[1]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReadPresetOn084KeepsItsSceneSummary()
    {
        Firmware084();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix());

        var scenes = Json(await h.Call("read_preset", new { slot = 2 }))["scenes"]!;

        Assert.False(scenes["sceneNames"]!.GetValue<bool>());
        Assert.All(scenes["scenes"]!.AsArray(), s => Assert.Null(s!["name"]));
    }

    // ---------- write_scene { name } ----------

    // Review R4-001: a value-only write on a named bank changes no name, so it needs no persisting step and, as before the fix, succeeds even
    // when the active preset has unsaved edits (the import returns to it with its edits).
    [Fact]
    public async Task AValueOnlyWriteOnANamedBankSkipsThePersistingStepEvenWithUnsavedEdits()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [0, 4, 0, 0, 0, 0, 0, 0]);
        scenes.ActiveHasUnsavedEdits = true;

        var result = await h.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        Assert.Contains("write 2", scenes.Calls);
        Assert.DoesNotContain("check-persist 2", scenes.Calls);
        Assert.DoesNotContain("persist 2", scenes.Calls);
        Assert.Equal([0, 4, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds);
        Assert.True(Json(result)["verified"]!.GetValue<bool>());
    }

    // A write that changes a name needs the step; with unsaved edits on the active preset it is refused before the import.
    [Fact]
    public async Task ANameChangeIsRefusedBeforeTheImportWhenTheActivePresetHasUnsavedEdits()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [0, 4, 0, 0, 0, 0, 0, 0]);
        var stored = scenes.Banks[2];
        scenes.ActiveHasUnsavedEdits = true;

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name = "clean" });

        Assert.True(result.IsError);
        Assert.Contains("cambios sin guardar", result.Text);
        Assert.EndsWith("No se escribió nada.", result.Text.Split(" Diario:")[0].TrimEnd());
        Assert.Contains("check-persist 2", scenes.Calls);
        Assert.DoesNotContain("write 2", scenes.Calls);
        Assert.Same(stored, scenes.Banks[2]);
        Assert.False(h.Link.Bank.Wrote);
    }

    [Fact]
    public async Task WriteSceneSetsAScenesNameThroughTheGuardedFlow()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name = "clean" });

        var json = Json(result);
        Assert.Equal([0, 1, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds);
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("Escena B", request.Message);
        Assert.Contains("nombre", request.Message);
        Assert.Contains("write 2", scenes.Calls);
        Assert.Contains("name 1=1", scenes.Calls);
        Assert.False(h.Link.Bank.Wrote);
        Assert.True(json["verified"]!.GetValue<bool>());
        var entry = WriteJournal.Read(json["journal"]!.GetValue<string>());
        Assert.Equal("write_scene", entry.Tool);
        Assert.Equal(WriteJournal.Applied, entry.Status);
    }

    [Fact]
    public async Task TheApprovalDialogListsTheNameChange()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix(), [0, 4, 0, 0, 0, 0, 0, 0]);

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", name = "Drive" }));

        // The Approve dialog is built from the plan lines: the old and the new name of the Scene.
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("Escena B", message);
        Assert.Contains("Lead", message);
        Assert.Contains("Drive", message);
    }

    [Fact]
    public async Task LetterRemovesAName()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [0, 4, 0, 0, 0, 0, 0, 0]);

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", name = "letter" }));

        Assert.Equal(new byte[8], scenes.Banks[2].View.NameIds);
    }

    [Fact]
    public async Task ANameAndParameterChangesGoInOneWrite()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [4, 0, 0, 0, 0, 0, 0, 0]);

        Json(await h.Call("write_scene", new { slot = 2, scene = "C", name = "Chorus", changes = new[] { Change("DLY", "Mix", 70) } }));

        var view = scenes.Banks[2].View;
        Assert.Equal(70f, view.Scenes[2][Dly].Values[Mix]);
        Assert.Equal([4, 0, 15, 0, 0, 0, 0, 0], view.NameIds); // the other names stay
        Assert.Single(h.Approver.Requests);
        Assert.Equal(1, scenes.Calls.Count(c => c.StartsWith("write", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ChangingOnlyParametersKeepsTheSceneNames()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [4, 1, 0, 0, 0, 0, 0, 0]);

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } }));

        Assert.Equal([4, 1, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds);
    }

    [Fact]
    public async Task WriteSceneOn084RefusesANameAndSendsNothing()
    {
        Firmware084();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name = "Clean", changes = new[] { Change("DLY", "Mix", 70) } });

        Assert.True(result.IsError);
        Assert.Equal("Esta pedalera no guarda nombres de escena: hace falta el firmware Custom 0.8.5." + Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal) || c.StartsWith("name", StringComparison.Ordinal));
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Null(scenes.Banks[2].View.NameIds);
        Assert.False(Directory.Exists(h.Paths.Journal)); // refused before anything was journaled, so not even the parameter change went in
    }

    [Fact]
    public async Task WriteSceneOn084WithoutANameWorksAsBefore()
    {
        Firmware084();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix());

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } });

        Assert.False(result.IsError, result.Text);
        Assert.Equal(70f, h.Link.Scenes.Banks[2].View.Scenes[1][Dly].Values[Mix]);
    }

    [Theory]
    [InlineData("Default", "«Default»")]
    [InlineData("Clean verse", "«Clean verse»")]
    [InlineData("", "«»")]
    public async Task AnUnknownNameIsRefusedListingTheValidOnes(string name, string hint)
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name });

        Assert.True(result.IsError);
        Assert.Contains(hint + " no es uno de los 31 nombres", result.Text);
        Assert.Contains("Clean", result.Text);
        Assert.Contains("Tremolo", result.Text);
        Assert.Contains("letter", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANameTheSceneAlreadyHasChangesNothingAndIsRefused()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix(), [0, 1, 0, 0, 0, 0, 0, 0]);

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name = "Clean" });

        Assert.True(result.IsError);
        Assert.Contains("no cambian nada", result.Text);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task WriteSceneNeedsChangesOrAName()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var result = await h.Call("write_scene", new { slot = 2, scene = "B" });
        Assert.True(result.IsError);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task ANameForASceneTheBankDoesNotHaveIsRefused()
    {
        Firmware085();
        h.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var result = await h.Call("write_scene", new { slot = 2, scene = "F", name = "Clean" });
        Assert.True(result.IsError);
        Assert.Contains("A … D", result.Text);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task UndoRestoresThePreviousSceneNames()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [4, 0, 0, 0, 0, 0, 0, 0]);
        Json(await h.Call("write_scene", new { slot = 2, scene = "B", name = "Clean" }));
        Assert.Equal([4, 1, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds);

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal([4, 0, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds);
    }

    [Fact]
    public async Task AReadbackThatLostTheNamesIsAMismatch()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        scenes.StoreDifferent = view => view with { NameIds = null }; // the pedal kept the Scenes but not the names

        var result = await h.Call("write_scene", new { slot = 2, scene = "B", name = "Clean" });

        Assert.True(result.IsError);
        Assert.Contains("no coinciden", result.Text);
    }

    // ---------- load_song ----------

    string Spec(params (string Scene, string Label)[] labels)
    {
        var root = JsonNode.Parse(File.ReadAllText(RepoFile("presets", "songs", "the-1975.json")))!.AsObject();
        var scenes = root["songs"]!.AsArray()[0]!["scenes"]!.AsObject();
        foreach (var (scene, label) in labels) scenes[scene]!["label"] = label;
        string path = Path.Combine(h.Folder, "names.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    [Fact]
    public async Task LoadSongMapsSpecLabelsToNamesOnlyOnAnExactMatchAndSaysSo()
    {
        Firmware085();
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."), ("B", "lead: DST on, DLY Mix 25, Feedback 25."), ("C", "Wall of sound: MOD Depth 65."));

        var result = await h.Call("load_song", new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false });

        Json(result);
        var view = h.Link.Scenes.Banks[Empty].View;
        Assert.Equal([1, 4, 0, 0, 0, 0, 0, 0], view.NameIds); // A Clean, B Lead (case-insensitive); C and D keep their letters
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("Escena A", message);
        Assert.Contains("nombre «Clean»", message);
        Assert.Contains("nombre «Lead»", message);
        Assert.Contains("Escena C", message);
        Assert.Contains("queda la letra", message);        // C: "Wall of sound" is not one of the 31 names
        Assert.Contains("«Wall of sound»", message);
    }

    [Fact]
    public async Task LoadSongOn084SetsNoNamesAndMentionsNone()
    {
        Firmware084();
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."));

        var result = await h.Call("load_song", new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false });

        Json(result);
        Assert.Null(h.Link.Scenes.Banks[Empty].View.NameIds);
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.DoesNotContain("nombre «", message);
        Assert.DoesNotContain("queda la letra", message);
        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c.StartsWith("name", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadSongWithoutAnyMatchLeavesEveryLetterAndSaysSo()
    {
        Firmware085();
        h.Link.Scenes!.EmptyOwned = OwnsAll();

        // The shipped 01-Chocolate labels (Dry rhythm, Lead line, Big chorus, Solo/level boost) are none of the 31 names.
        Json(await h.Call("load_song", new { songsFile = RepoFile("presets", "songs", "the-1975.json"), song = "01-Chocolate", slot = Empty, drums = false }));

        Assert.True(h.Link.Scenes.Banks[Empty].View.NameIds is null || h.Link.Scenes.Banks[Empty].View.NameIds!.All(id => id == 0));
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("queda la letra", message);
        Assert.DoesNotContain("nombre «", message);
    }

    [Fact]
    public async Task LoadSongNamesAreVerifiedByTheReadback()
    {
        Firmware085();
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        h.Link.Scenes.StoreDifferent = view => view with { NameIds = null };
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."));

        var result = await h.Call("load_song", new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("no coinciden", result.Text);
    }

    // ---------- L11/L12: 7/9 is volatile, the persisting step ----------
    // Real pedal (Custom 0.8.5, write_scene 01-A A "Dry" approved, active preset 06-B): the import passed its own check, the next transactional read
    // returned every Scene as "letter" (verificacion-fallida). FakeScenes.VolatileNames reproduces it: a name no persisting step followed is lost on the read.

    [Fact]
    public async Task ANameWrittenToANonActiveSlotIsPersistedAndSurvivesTheNextTransactionalRead()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        Assert.NotEqual(2, h.Link.ActiveSlot); // the slot is not the active preset, like 01-A while 06-B was active

        var json = Json(await h.Call("write_scene", new { slot = 2, scene = "A", name = "Dry" }));

        Assert.Equal(WriteJournal.Applied, WriteJournal.Read(json["journal"]!.GetValue<string>()).Status);
        int write = scenes.Calls.IndexOf("write 2"), persist = scenes.Calls.IndexOf("persist 2");
        Assert.True(write >= 0 && persist == write + 1, string.Join(", ", scenes.Calls)); // the persisting step follows the import at once
        Assert.Equal("read 2", scenes.Calls[persist + 1]); // and the readback that checks the names comes after it
        Assert.Equal([18, 0, 0, 0, 0, 0, 0, 0], scenes.PersistedNames(2)); // what a reload of the slot returns
        // The read after a fresh transactional read (the pedal went elsewhere and back) still has it.
        var again = Json(await h.Call("read_scenes", new { slot = 2 }));
        Assert.Equal("Dry", again["states"]!.AsArray()[1]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task WithoutThePersistingStepTheNameIsLostOnTheNextReadAndTheWriteIsAMismatch()
    {
        // The fake itself: what the gateway did before L12 (import only).
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        var bank = scenes.WithName(await scenes.ReadAsync(2), 0, 18);

        await scenes.WriteAsync(2, bank);
        Assert.Equal([18, 0, 0, 0, 0, 0, 0, 0], scenes.Banks[2].View.NameIds); // in RAM right after the import
        var reread = await scenes.ReadAsync(2);

        Assert.Null(reread.View.NameIds);
        Assert.Null(scenes.PersistedNames(2));
    }

    [Fact]
    public async Task APersistFailureIsAFailedWriteWithTheBackupAndNothingIsRetried()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        scenes.FailPersist = new IOException("El preset activo (06-B) tiene cambios sin guardar.");

        var result = await h.Call("write_scene", new { slot = 2, scene = "A", name = "Dry" });

        Assert.True(result.IsError);
        Assert.Contains("falló", result.Text);
        Assert.Contains("tiene cambios sin guardar", result.Text);
        Assert.Equal(1, scenes.Calls.Count(c => c == "persist 2")); // never repeated
        Assert.Equal(1, scenes.Calls.Count(c => c == "write 2"));
    }

    [Fact]
    public async Task RemovingANameIsPersistedToo()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [0, 4, 0, 0, 0, 0, 0, 0]);

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", name = "letter" }));

        Assert.Contains("persist 2", scenes.Calls);
        Assert.Equal(new byte[8], scenes.PersistedNames(2));
        await scenes.ReadAsync(2);
        Assert.True(scenes.Banks[2].View.NameIds is null || scenes.Banks[2].View.NameIds!.All(id => id == 0));
    }

    [Fact]
    public async Task UndoOfANameWritePersistsTheNamesItPutBack()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix(), [4, 0, 0, 0, 0, 0, 0, 0]);
        Json(await h.Call("write_scene", new { slot = 2, scene = "B", name = "Clean" }));
        Assert.Equal([4, 1, 0, 0, 0, 0, 0, 0], scenes.PersistedNames(2));

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal([4, 0, 0, 0, 0, 0, 0, 0], scenes.PersistedNames(2));
        Assert.Equal(2, scenes.Calls.Count(c => c == "persist 2"));
    }

    // Review R3-seed-precheck-overrefuses: the seed pre-check asks for the persisting step only when the song's scenes carry names.
    [Fact]
    public async Task LoadSongWithoutMappedNamesIgnoresUnsavedEditsOfTheActivePreset()
    {
        Firmware085();
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        h.Link.Scenes.ActiveHasUnsavedEdits = true;

        Json(await h.Call("load_song", new { songsFile = RepoFile("presets", "songs", "the-1975.json"), song = "01-Chocolate", slot = Empty, drums = false }));

        Assert.DoesNotContain("check-persist 5", h.Link.Scenes.Calls);
        Assert.DoesNotContain("persist 5", h.Link.Scenes.Calls);
    }

    [Fact]
    public async Task LoadSongWithAMappedNameAndUnsavedEditsIsRefusedBeforeAnythingIsSent()
    {
        Firmware085();
        h.Link.Scenes!.EmptyOwned = OwnsAll();
        h.Link.Scenes.ActiveHasUnsavedEdits = true;
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."));

        var result = await h.Call("load_song", new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("cambios sin guardar", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
    }

    // Review R4-library-undo-leaves-persisted-names: restoring a name-less bank must clear the names the setlist persisted (the 7/9 clear is volatile).
    [Fact]
    public async Task UndoOfASetlistThatNamedAScenePersistsTheClearedNames()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        scenes.Bank(Empty, 4, OwnsAll());
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."));

        Json(await h.Call("load_setlist", new { songsFile = file, songs = new[] { "01-Chocolate" }, firstSlot = Empty, drums = false }));
        Assert.Equal(1, scenes.PersistedNames(Empty)![0]);

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        var reloaded = await scenes.ReadAsync(Empty);
        Assert.True(reloaded.View.NameIds is null || reloaded.View.NameIds.All(id => id == 0));
    }

    // ---------- L14: a multi-slot operation checks persistability ONCE, before the first send ----------

    /// <summary>A copy of the songs file whose first <paramref name="count"/> songs name their Scene A "Clean" (an exact name: it needs the persisting step).</summary>
    string NamedSongs(int count)
    {
        var root = JsonNode.Parse(File.ReadAllText(RepoFile("presets", "songs", "the-1975.json")))!.AsObject();
        for (int i = 0; i < count; i++)
        {
            var a = root["songs"]!.AsArray()[i]!.AsObject()["scenes"]!.AsObject()["A"]!;
            string label = a["label"]!.GetValue<string>();
            a["label"] = "Clean:" + label[(label.IndexOf(':') + 1)..];
        }
        string path = Path.Combine(h.Folder, "named-setlist.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    object Setlist(string file, int count = 2) => new { songsFile = file, songs = new[] { "01-Chocolate", "02-The-Sound", "03-Robbers" }[..count], firstSlot = Empty, drums = false };

    JournalEntry[] Entries() => [.. Directory.GetDirectories(h.Paths.Journal).Select(WriteJournal.Read)];

    [Fact]
    public async Task ASetlistWithMappedNamesAndUnsavedEditsIsRefusedBeforeAnySlotIsWritten()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        scenes.ActiveHasUnsavedEdits = true;

        var result = await h.Call("load_setlist", Setlist(NamedSongs(2)));

        Assert.True(result.IsError);
        Assert.Contains("cambios sin guardar", result.Text);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.Equal(1, scenes.Calls.Count(c => c.StartsWith("check-persist", StringComparison.Ordinal))); // once, for the whole setlist
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal) || c.StartsWith("persist", StringComparison.Ordinal));
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(WriteJournal.Cancelled, Assert.Single(Entries()).Status);
    }

    [Fact]
    public async Task ASetlistWithNoMappedNamesNeedsNoPersistabilityCheck()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        scenes.ActiveHasUnsavedEdits = true; // the shipped labels are none of the 31 names

        Json(await h.Call("load_setlist", Setlist(RepoFile("presets", "songs", "the-1975.json"))));

        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("check-persist", StringComparison.Ordinal) || c.StartsWith("persist", StringComparison.Ordinal));
    }

    /// <summary>Two slots with a bank each, a setlist over them that names a Scene (persisted), ready to be undone.</summary>
    async Task NamedSetlistOverTwoBanks()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        scenes.Bank(Empty, 4, OwnsAll());
        scenes.Bank(Empty + 1, 4, OwnsAll());
        Json(await h.Call("load_setlist", Setlist(NamedSongs(2))));
        Assert.Equal(1, scenes.PersistedNames(Empty)![0]);
        Assert.Equal(1, scenes.PersistedNames(Empty + 1)![0]);
    }

    [Fact]
    public async Task TheMultiSlotUndoThatMustClearNamesIsRefusedBeforeAnySlotIsRestored()
    {
        await NamedSetlistOverTwoBanks();
        var scenes = h.Link.Scenes!;
        int sceneCalls = scenes.Calls.Count, presetCalls = h.Link.Bank.Calls.Count;
        scenes.ActiveHasUnsavedEdits = true;

        var undo = await h.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Contains("cambios sin guardar", undo.Text);
        Assert.Contains("No se escribió nada.", undo.Text);
        Assert.Equal(1, scenes.Calls.Skip(sceneCalls).Count(c => c.StartsWith("check-persist", StringComparison.Ordinal)));
        Assert.DoesNotContain(scenes.Calls.Skip(sceneCalls), c => c.StartsWith("write", StringComparison.Ordinal) || c.StartsWith("persist", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Link.Bank.Calls.Skip(presetCalls), c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal(1, scenes.PersistedNames(Empty)![0]); // nothing restored
        Assert.Equal(WriteJournal.Cancelled, Assert.Single(Entries(), e => e.Kind == WriteJournal.Undo).Status);

        scenes.ActiveHasUnsavedEdits = false; // the human saved: the same undo is still there
        Assert.False((await h.Call("undo_last_write")).IsError);
        Assert.True(scenes.PersistedNames(Empty) is null || scenes.PersistedNames(Empty)!.All(id => id == 0));
    }

    [Fact]
    public async Task APersistingStepThatFailsHalfWayThroughAMultiSlotUndoDoesNotSayNothingWasWritten()
    {
        await NamedSetlistOverTwoBanks();
        var scenes = h.Link.Scenes!;
        // The active preset gets edited after the first slot was restored and persisted: the second slot's step refuses.
        scenes.OnPersist = slot => { if (slot == Empty) scenes.ActiveHasUnsavedEdits = true; };

        var undo = await h.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.DoesNotContain("No se escribió nada", undo.Text);
        Assert.Contains("falló", undo.Text);
        Assert.Equal(WriteJournal.Failed, Assert.Single(Entries(), e => e.Kind == WriteJournal.Undo).Status);
        Assert.True(scenes.PersistedNames(Empty) is null || scenes.PersistedNames(Empty)!.All(id => id == 0)); // the first slot was restored

        scenes.OnPersist = null;
        scenes.ActiveHasUnsavedEdits = false;
        Assert.False((await h.Call("undo_last_write")).IsError, "the setlist is still undoable");
    }

    [Fact]
    public async Task APersistingStepThatFailsHalfWayThroughASetlistReportsTheWrittenSlots()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        scenes.OnPersist = slot => { if (slot == Empty) scenes.ActiveHasUnsavedEdits = true; }; // edited after the first slot

        var result = await h.Call("load_setlist", Setlist(NamedSongs(3), 3));

        Assert.True(result.IsError);
        Assert.DoesNotContain("No se escribió nada", result.Text);
        Assert.Contains("escritas: 02-B", result.Text);
        Assert.Contains("sin escribir: 02-D", result.Text);
        Assert.Equal(WriteJournal.Mismatch, Assert.Single(Entries()).Status);
        Assert.Equal(1, scenes.PersistedNames(Empty)![0]);

        scenes.OnPersist = null;
        scenes.ActiveHasUnsavedEdits = false;
        Assert.False((await h.Call("undo_last_write")).IsError, "the setlist is still undoable");
    }

    [Fact]
    public async Task ANameFreeWriteSendsNoPersistingStep()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } }));

        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("persist", StringComparison.Ordinal)); // no extra STORE without names
    }

    [Fact]
    public async Task On084NothingIsPersistedAndTheWriteIsAsBefore()
    {
        Firmware084();
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());

        Json(await h.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } }));

        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("persist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadSongNamesArePersistedAndSurviveTheNextRead()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        scenes.EmptyOwned = OwnsAll();
        string file = Spec(("A", "Clean: MOD off, DLY Mix 8."), ("B", "lead: DST on, DLY Mix 25, Feedback 25."));

        Json(await h.Call("load_song", new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false }));

        Assert.Contains($"persist {Empty}", scenes.Calls);
        Assert.Equal([1, 4, 0, 0, 0, 0, 0, 0], scenes.PersistedNames(Empty));
        Assert.Equal([1, 4, 0, 0, 0, 0, 0, 0], (await scenes.ReadAsync(Empty)).View.NameIds);
    }
}
