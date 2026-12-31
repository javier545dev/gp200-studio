using System.Text.Json.Nodes;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T1/S1: load_song { songsFile, song, slot, scenes? } writes a song of presets/songs/*.json to a slot,
/// creates its Scene bank (the create_scenes seeding) and fills Scenes A-D from the spec, in ONE guarded write with ONE dialog.
/// Fixture: presets/songs/the-1975.json, song 01-Chocolate. Fakes only: no MIDI, no dialog.
/// </summary>
public class LoadSongTests : IDisposable
{
    const string Nothing = " No se escribió nada.";
    const int Empty = 5;      // 02-B: "EMPTY"
    const int Occupied = 2;   // 01-C: "Preset 2"
    const int Dly = 8, Mod = 7, Dst = 2, Rvb = 9, Vol = 10;

    readonly Harness h = new();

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

    static ushort[] OwnsAll() => [.. Enumerable.Repeat((ushort)0x7fff, 11)];

    /// <summary>A pedal whose Scenes own every word of every block.</summary>
    static Harness NewPedal()
    {
        var harness = new Harness();
        harness.Link.Scenes!.EmptyOwned = OwnsAll();
        return harness;
    }

    public LoadSongTests() => h.Link.Scenes!.EmptyOwned = OwnsAll();

    /// <summary><paramref name="drums"/> false: 01-Chocolate also carries drums (S8a); a drum change always asks the human, which the grant test must not hit.</summary>
    object Args(int slot = Empty, string song = "01-Chocolate", string? file = null, bool drums = true) =>
        drums ? new { songsFile = file ?? The1975, song, slot } : new { songsFile = file ?? The1975, song, slot, drums };

    /// <summary>A copy of the songs file with <paramref name="edit"/> applied to the Chocolate spec.</summary>
    string Variant(Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        edit(root["songs"]!.AsArray()[0]!.AsObject());
        string path = Path.Combine(h.Folder, "variant.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    static byte[] Chocolate => File.ReadAllBytes(RepoFile("presets", "the-1975", "01-Chocolate.prst"));

    static int Word(byte[] preset, int module, string name) =>
        Presets.Mx42().Find(module, new PresetDocument(preset).GetEffect(module).Code)!.Parameters.First(p => p.Name.Trim() == name).Slot;

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    void NothingChanged(byte[]? slot = null, int index = Empty)
    {
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes?.Calls ?? [], c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Empty(h.Approver.Requests);
        if (slot is not null) Assert.Equal(slot, h.Link.Bank.Slots[index]);
        Assert.False(Directory.Exists(h.Paths.Journal)); // refused before anything was journaled
    }

    // ---------- the write: preset, bank and scenes together ----------

    [Fact]
    public async Task LoadsThePresetCreatesTheBankAndFillsScenesAToDInOneGuardedWrite()
    {
        var scenes = h.Link.Scenes!;

        var result = await h.Call("load_song", Args());

        var json = Json(result);
        var request = Assert.Single(h.Approver.Requests); // ONE dialog for everything
        Assert.Equal("GP-200 · Cargar canción del agente", request.Title);
        Assert.Contains("«Chocolate»", request.Message);
        Assert.Contains("«75 Chocolate»", request.Message);
        Assert.Contains("02-B", request.Message);
        Assert.Contains("Crear 8 escenas (A … H)", request.Message);
        foreach (string scene in new[] { "Escena A", "Escena B", "Escena C", "Escena D" }) Assert.Contains(scene, request.Message);
        Assert.Contains("Escena A: MOD encendido -> apagado", request.Message);
        Assert.Contains("Escena D: VOL Volume", request.Message);
        Assert.Contains("Memoria de escenas: 150 de 380 bytes", request.Message);
        // Two phases (L11): the plain preset write, then the bank seeded from what the pedal reports for the slot (`create`, like create_scenes) and imported.
        Assert.Equal(["read 5", "fresh 8", "size", "read 5", "read 5", "create 8", "size", "write 5", "read 5"], scenes.Calls);
        Assert.Equal(["write 5"], h.Link.Bank.Calls.Where(c => c.StartsWith("write", StringComparison.Ordinal)));
        Assert.Equal(0, scenes.Rejected);
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Empty]);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(8, json["scenes"]!.GetValue<int>());
        Assert.Equal("01-Chocolate", json["song"]!.GetValue<string>());
        Assert.Equal("75 Chocolate", json["after"]!.GetValue<string>());
        string folder = json["journal"]!.GetValue<string>();
        var entry = WriteJournal.Read(folder);
        Assert.Equal("load_song", entry.Tool);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.True(File.Exists(Path.Combine(folder, WriteJournal.NewScenesFile)));
        Assert.True(File.Exists(Path.Combine(folder, WriteJournal.AfterScenesFile)));
        Assert.False(File.Exists(Path.Combine(folder, WriteJournal.BeforeScenesFile)));
        Assert.Equal(Presets.Named("EMPTY"), File.ReadAllBytes(Path.Combine(folder, WriteJournal.BeforeFile)));
    }

    [Fact]
    public async Task ScenesAToDHoldTheSpecValuesRelativeToBaseAndTheRestStaysBase()
    {
        Json(await h.Call("load_song", Args()));

        var view = h.Link.Scenes!.Banks[Empty].View;
        byte[] preset = h.Link.Bank.Slots[Empty];
        int mix = Word(preset, Dly, "Mix"), feedback = Word(preset, Dly, "Feedback"), depth = Word(preset, Mod, "Depth"), rvbMix = Word(preset, Rvb, "Mix"), volume = Word(preset, Vol, "Volume");
        Assert.Equal(8, view.Count);
        var baseState = view.Base!;
        // A: MOD off, DLY Mix 8
        Assert.False(view.Scenes[0][Mod].Enabled);
        Assert.Equal(8f, view.Scenes[0][Dly].Values[mix]);
        // B: DST on, DLY Mix 25, Feedback 25
        Assert.True(view.Scenes[1][Dst].Enabled);
        Assert.Equal(25f, view.Scenes[1][Dly].Values[mix]);
        Assert.Equal(25f, view.Scenes[1][Dly].Values[feedback]);
        // C: MOD Depth 65, RVB Mix 30
        Assert.Equal(65f, view.Scenes[2][Mod].Values[depth]);
        Assert.Equal(30f, view.Scenes[2][Rvb].Values[rvbMix]);
        // D: VOL Volume 95
        Assert.Equal(95f, view.Scenes[3][Vol].Values[volume]);
        // BASE is the written preset; whatever a scene does not change is BASE; E-H are copies of BASE.
        Assert.Equal(15f, baseState[Dly].Values[mix]);
        Assert.True(baseState[Mod].Enabled);
        Assert.False(baseState[Dst].Enabled);
        Assert.Equal(baseState[Dly].Values[feedback], view.Scenes[0][Dly].Values[feedback]);
        Assert.Equal(baseState[Mod].Values[depth], view.Scenes[0][Mod].Values[depth]);
        Assert.Equal(baseState[Dst].Enabled, view.Scenes[0][Dst].Enabled);
        Assert.Equal(baseState[Vol].Values[volume], view.Scenes[0][Vol].Values[volume]);
        Assert.Equal(baseState[Mod].Enabled, view.Scenes[1][Mod].Enabled);
        for (int scene = 4; scene < 8; scene++)
            for (int module = 0; module < 11; module++)
            {
                Assert.Equal(baseState[module].Enabled, view.Scenes[scene][module].Enabled);
                Assert.Equal(baseState[module].Values, view.Scenes[scene][module].Values);
            }
    }

    [Fact]
    public async Task AReadbackThatDiffersFromTheBankSentIsReportedAndKeepsTheJournal()
    {
        h.Link.Scenes!.StoreDifferent = view => view with { Scenes = [.. view.Scenes.Skip(1)] };

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Contains("las escenas leídas después no coinciden con las enviadas", result.Text);
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task APersonWhoDeclinesWritesNothingAndTheJournalSaysCancelled()
    {
        h.Approver.Answer = false;
        byte[] original = (byte[])h.Link.Bank.Slots[Empty].Clone();

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.Single(h.Approver.Requests);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[Empty]);
        Assert.False(h.Link.Scenes.Banks.ContainsKey(Empty));
        Assert.Equal(WriteJournal.Cancelled, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task AtExactlyTheMemoryLimitItIsAllowed()
    {
        h.Link.Scenes!.FilledBankBytes = 380;
        Json(await h.Call("load_song", Args()));
        Assert.True(h.Link.Scenes.Banks[Empty].View.HasScenes);
    }

    // ---------- the song is found by file, name or title ----------

    [Theory]
    [InlineData("75 Chocolate")]
    [InlineData("chocolate")]
    public async Task TheSongIsFoundByPatchNameOrTitle(string song)
    {
        var json = Json(await h.Call("load_song", Args(song: song)));
        Assert.Equal("01-Chocolate", json["song"]!.GetValue<string>());
    }

    // ---------- refusals: nothing is sent ----------

    [Fact]
    public async Task AnUnknownSongIsRefusedAndTheAvailableOnesAreListed()
    {
        var files = SongsFile.Load(The1975).Songs.Select(s => s.File);

        var result = await h.Call("load_song", Args(song: "Nope"));

        Assert.True(result.IsError);
        Assert.Equal($"No hay ninguna canción «Nope» en {The1975}; las canciones son: {string.Join(", ", files)}." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ANameSharedByTwoSongsIsRefusedAsAmbiguous()
    {
        string path = Path.Combine(h.Folder, "dup.json");
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        var songs = root["songs"]!.AsArray();
        songs[1]!["song"] = "Chocolate";
        File.WriteAllText(path, root.ToJsonString());

        var result = await h.Call("load_song", Args(song: "Chocolate", file: path));

        Assert.True(result.IsError);
        Assert.Equal($"«Chocolate» corresponde a varias canciones de {path}: 01-Chocolate, 02-The-Sound; usa el nombre de archivo de la canción (file)." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnInvalidSpecIsRefusedWithTheExactBuildError()
    {
        string path = Variant(song => song["blocks"]!["AMP"]!["params"]!["Gain"] = 150.0);

        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal("Canción no válida: 01-Chocolate: AMP J-120 CL: Gain=150 outside 0..100." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnInvalidSceneIsRefusedWithTheExactBuildError()
    {
        string path = Variant(song => song["scenes"]!["B"]!["changes"]!["DLY"]!["params"]!["Feedback"] = 250.0);

        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal("Canción no válida: 01-Chocolate: scene B: DLY Analog: Feedback=250 outside 0..100." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ScenesOverTheSpecMemoryBudgetAreRefusedWithTheBuildError()
    {
        string path = Variant(song =>
        {
            JsonObject Params(double step) => new()
            {
                ["label"] = "x",
                ["changes"] = new JsonObject
                {
                    ["AMP"] = new JsonObject { ["params"] = new JsonObject { ["Gain"] = 40.5 + step, ["Bass"] = 40.5 + step, ["Middle"] = 55.5 + step, ["Treble"] = 65.5 + step } },
                    ["DLY"] = new JsonObject { ["params"] = new JsonObject { ["Mix"] = 15.5 + step, ["Time"] = 150.5 + step, ["Feedback"] = 15.5 + step } },
                    ["RVB"] = new JsonObject { ["params"] = new JsonObject { ["Mix"] = 20.5 + step, ["Decay"] = 35.5 + step } },
                    ["MOD"] = new JsonObject { ["params"] = new JsonObject { ["Depth"] = 45.5 + step, ["Rate"] = 0.9 + step } },
                    ["PRE"] = new JsonObject { ["params"] = new JsonObject { ["Sustain"] = 45.5 + step, ["Volume"] = 55.5 + step } },
                    ["DST"] = new JsonObject { ["params"] = new JsonObject { ["Gain"] = 30.5 + step, ["Tone"] = 60.5 + step, ["Volume"] = 60.5 + step } },
                    ["NR"] = new JsonObject { ["params"] = new JsonObject { ["Threshold"] = 15.5 + step } },
                    ["VOL"] = new JsonObject { ["params"] = new JsonObject { ["Volume"] = 80.5 + step } },
                },
            };
            song["scenes"] = new JsonObject { ["A"] = Params(0.1), ["B"] = Params(0.2), ["C"] = Params(0.3), ["D"] = Params(0.4) };
        });

        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.StartsWith("Canción no válida: 01-Chocolate: scene memory estimate ", result.Text);
        Assert.EndsWith(" bytes exceeds 380 (SC10, four scenes)." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASceneMemoryOverThePedalsLimitIsRefused()
    {
        h.Link.Scenes!.FilledBankBytes = 381;
        byte[] original = (byte[])h.Link.Bank.Slots[Empty].Clone();

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Equal("Las escenas no caben en la memoria de escenas de la pedalera: se estiman 381 bytes y el límite es 380." + Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal(original, h.Link.Bank.Slots[Empty]);
        Assert.False(Directory.Exists(h.Paths.Journal));
    }

    [Fact]
    public async Task ASceneChangeThePedalsScenesDoNotOwnIsRefusedWithTheSceneLetter()
    {
        var owned = OwnsAll();
        owned[Dly] = (ushort)(owned[Dly] & ~(1 << Word(Chocolate, Dly, "Feedback")));
        h.Link.Scenes!.EmptyOwned = owned;

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.StartsWith("Escena B: Las escenas no guardan «Feedback» de DLY; guardan: ", result.Text);
        Assert.EndsWith("." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ASceneWordNoBlockOwnsAtAllIsRefused()
    {
        h.Link.Scenes!.EmptyOwned = new ushort[11];

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Equal("Escena A: Las escenas no guardan «Mix» de DLY; no guardan ningún parámetro de ese bloque." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnUnknownSceneParameterIsRefusedWithTheBuildError()
    {
        string path = Variant(song => song["scenes"]!["A"]!["changes"]!["DLY"]!["params"]!.AsObject().Add("Nope", 1.0));
        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal("Canción no válida: 01-Chocolate: scene A: DLY Analog: unknown param \"Nope\"." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task WithoutSceneFirmwareItIsRefusedAndPresetOnlyIsOffered()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Equal("La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom." +
            " Para cargar solo el preset, sin escenas, llama con scenes: false." + Nothing, result.Text);
        NothingChanged();
        Assert.Empty(h.Link.Scenes!.Calls);
    }

    [Fact]
    public async Task WithoutTheSceneServiceItIsRefusedToo()
    {
        h.Link.Scenes = null;

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.EndsWith(" Para cargar solo el preset, sin escenas, llama con scenes: false." + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ScenesFalseLoadsOnlyThePresetThroughTheSamePlainWritePath()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var result = await h.Call("load_song", new { songsFile = The1975, song = "01-Chocolate", slot = Empty, scenes = false });

        var json = Json(result);
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Empty]);
        Assert.True(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("fresh", StringComparison.Ordinal) || c.StartsWith("write", StringComparison.Ordinal));
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("solo el preset", request.Message);
        Assert.DoesNotContain("Escena A", request.Message);
        Assert.Equal(0, json["scenes"]!.GetValue<int>());
        Assert.Equal("load_song", WriteJournal.Read(json["journal"]!.GetValue<string>()).Tool);
    }

    [Fact]
    public async Task ASongWithoutScenesIsRefusedUnlessPresetOnlyIsAsked()
    {
        string path = Variant(song => song.Remove("scenes"));

        var refused = await h.Call("load_song", Args(file: path));

        Assert.True(refused.IsError);
        Assert.Equal("La canción «01-Chocolate» no define escenas; para cargar solo el preset llama con scenes: false." + Nothing, refused.Text);
        NothingChanged();

        var presetOnly = await h.Call("load_song", new { songsFile = path, song = "01-Chocolate", slot = Empty, scenes = false });

        Assert.False(presetOnly.IsError, presetOnly.Text);
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Empty]);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("notjson")]
    [InlineData("invalid")]
    [InlineData("noarray")]
    [InlineData("big")]
    public async Task ABadSongsFileIsRefusedWithAFixedMessage(string kind)
    {
        string path = Path.Combine(h.Folder, kind == "notjson" ? "songs.txt" : "songs.json");
        if (kind == "invalid") File.WriteAllText(path, "x");
        if (kind == "noarray") File.WriteAllText(path, "{ \"author\": \"a\" }");
        if (kind == "notjson") File.WriteAllText(path, "{}");
        if (kind == "big") File.WriteAllBytes(path, new byte[1024 * 1024 + 1]);

        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.Equal(kind switch
        {
            "missing" => $"No existe el archivo {path}.",
            "notjson" => $"Solo se aceptan archivos .json: {path}.",
            "invalid" => "Archivo de canciones no válido: invalid songs file: 'x' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.",
            "noarray" => "Archivo de canciones no válido: songs file needs a \"songs\" array.",
            _ => $"Tamaño no válido para un archivo de canciones: {path}, 1048577 bytes (máximo 1048576).",
        } + Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ArgumentsAreChecked()
    {
        var unknown = await h.Call("load_song", new { songsFile = The1975, song = "01-Chocolate", slot = Empty, count = 4 });
        Assert.StartsWith("Argumento desconocido «count» para load_song", unknown.Text);
        var noSong = await h.Call("load_song", new { songsFile = The1975, slot = Empty });
        Assert.Equal("Falta el argumento «song»." + Nothing, noSong.Text);
        var noFile = await h.Call("load_song", new { song = "01-Chocolate", slot = Empty });
        Assert.Equal("Falta el argumento «songsFile»." + Nothing, noFile.Text);
        var noSlot = await h.Call("load_song", new { songsFile = The1975, song = "01-Chocolate" });
        Assert.StartsWith("Posición no válida", noSlot.Text);
        var badScenes = await h.Call("load_song", new { songsFile = The1975, song = "01-Chocolate", slot = Empty, scenes = "no" });
        Assert.Equal("«scenes» debe ser true o false." + Nothing, badScenes.Text);
        NothingChanged();
    }

    [Fact]
    public async Task WithoutAPedalItIsRefusedAndNothingIsOpened()
    {
        h.Link.Available = false;

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Contains("No hay ninguna GP-200", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    // ---------- overwriting a non-empty slot ----------

    [Fact]
    public async Task OverwritingAPresetShowsItsNameInTheDialog()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[Occupied].Clone();

        var result = await h.Call("load_song", Args(slot: Occupied));

        var json = Json(result);
        var request = Assert.Single(h.Approver.Requests);
        Assert.StartsWith("Atención: se sobrescribe «Preset 2» en 01-C.", request.Message);
        Assert.Equal("Preset 2", json["before"]!.GetValue<string>());
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Occupied]);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(json["journal"]!.GetValue<string>(), WriteJournal.BeforeFile)));
    }

    [Fact]
    public async Task AnEmptySlotHasNoOverwriteWarning()
    {
        Json(await h.Call("load_song", Args()));

        Assert.DoesNotContain("se sobrescribe", Assert.Single(h.Approver.Requests).Message);
    }

    // ---------- undo restores the preset and its bank ----------

    [Fact]
    public async Task UndoRestoresTheEmptySlotAndRemovesTheBank()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[Empty].Clone();
        Json(await h.Call("load_song", Args()));
        Assert.True(h.Link.Scenes!.Banks[Empty].View.HasScenes);

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[Empty]);
        Assert.False(h.Link.Scenes.Banks.ContainsKey(Empty));
        Assert.False((await h.Link.Scenes.ReadAsync(Empty)).View.HasScenes);
        Assert.True(JsonNode.Parse(undo.Text)!["verified"]!.GetValue<bool>());
        Assert.True((await h.Call("undo_last_write")).IsError); // nothing is left to undo
    }

    [Fact]
    public async Task UndoChecksThatTheBankItCreatedIsGoneAndReportsOneThePedalKept()
    {
        Json(await h.Call("load_song", Args()));
        h.Link.Bank.Stored = null; // the plain write no longer clears the bank

        var undo = await h.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Contains("sigue teniendo 8 escenas", undo.Text);
        Assert.True(h.Link.Scenes!.Banks[Empty].View.HasScenes);
    }

    [Fact]
    public async Task UndoRestoresThePresetAndTheScenesItReplaced()
    {
        var scenes = h.Link.Scenes!;
        var old = scenes.Bank(Occupied, 4, OwnsAll());
        byte[] original = (byte[])h.Link.Bank.Slots[Occupied].Clone();

        var load = Json(await h.Call("load_song", Args(slot: Occupied)));

        var request = Assert.Single(h.Approver.Requests);
        Assert.StartsWith("Atención: se sobrescribe «Preset 2» en 01-C. Sus 4 escenas se reemplazan (copia en " + WriteJournal.BeforeScenesFile + ").", request.Message);
        Assert.True(File.Exists(Path.Combine(load["journal"]!.GetValue<string>(), WriteJournal.BeforeScenesFile)));
        Assert.Equal(8, scenes.Banks[Occupied].View.Count);
        // The call before the write that built the bank dropped the old Scenes (the real bank is built from the stripped one).
        Assert.Contains("fresh 8", scenes.Calls);

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[Occupied]);
        Assert.Equal(4, scenes.Banks[Occupied].View.Count);
        Assert.Equal(old.View.Scenes.Select(s => s[Dly].Values), scenes.Banks[Occupied].View.Scenes.Select(s => s[Dly].Values));
    }

    // ---------- L11: two phases, the bank is built for the preset that was written ----------

    [Fact]
    public async Task TheBankIsSeededAfterThePresetIsStoredSoItsIdentityMatchesTheSongsModelsNotTheOldOnes()
    {
        var scenes = h.Link.Scenes!;
        byte[] old = (byte[])h.Link.Bank.Slots[Empty].Clone();
        // The slot held other models than the song: a bank seeded from it carries the old identity keys and the firmware rejects the import
        // ("Scene identity/order does not match the native preset.", the real-pedal failure of load_song 01-Chocolate -> 01-B).
        Assert.NotEqual(FakeScenes.Models(Chocolate), FakeScenes.Models(old));
        byte[]? presetWhenImported = null;
        scenes.OnWrite = _ => presetWhenImported = (byte[])h.Link.Bank.Slots[Empty].Clone();

        var json = Json(await h.Call("load_song", Args()));

        Assert.Equal(0, scenes.Rejected);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(Chocolate, presetWhenImported); // phase 1 (plain write) came first: the import found the new preset stored
        Assert.Equal(FakeScenes.Models(Chocolate), scenes.IdentityOf(scenes.Banks[Empty]));
        Assert.Equal(1, scenes.Calls.Count(c => c == "create 8")); // phase 2 seeds like create_scenes, from the bank the pedal reports then
        Assert.Equal(8, json["scenes"]!.GetValue<int>());
    }

    [Fact]
    public async Task APlainPresetWriteIsVerifiedBeforeAnySceneIsSent()
    {
        h.Link.Bank.ReadbackOverride = Presets.Named("OTRO");

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Contains("no coincide con el preset enviado", result.Text);
        Assert.DoesNotContain(h.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task IfTheSceneImportFailsAfterThePresetWasWrittenItIsReportedExactlyAndUndoRestoresThePreviousState()
    {
        var scenes = h.Link.Scenes!;
        byte[] original = (byte[])h.Link.Bank.Slots[Empty].Clone();
        scenes.FailWrite = new IOException("USB sin respuesta");

        var result = await h.Call("load_song", Args());

        Assert.True(result.IsError);
        Assert.Contains("preset escrito, escenas no: USB sin respuesta", result.Text);
        Assert.DoesNotContain("No se escribió nada", result.Text); // false once the preset is on the pedal
        Assert.Contains("undo_last_write", result.Text);
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Empty]); // phase 1 stayed
        Assert.False(scenes.Banks.ContainsKey(Empty));
        var entry = WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single());
        Assert.Equal(WriteJournal.Mismatch, entry.Status);
        Assert.Contains("USB sin respuesta", entry.Error);

        scenes.FailWrite = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[Empty]);
        Assert.False((await scenes.ReadAsync(Empty)).View.HasScenes);
    }

    [Fact]
    public async Task ScenesTheNewModelsDoNotOwnAreReportedAfterThePresetWasWrittenAndUndoRestoresThePreviousStateAndBank()
    {
        var scenes = h.Link.Scenes!;
        var old = scenes.Bank(Occupied, 4, OwnsAll());
        byte[] original = (byte[])h.Link.Bank.Slots[Occupied].Clone();
        // The preview was planned with the old bank's masks; what the pedal reports once the new preset is stored owns no word.
        scenes.OnRead = _ => { if (h.Link.Bank.Wrote) scenes.EmptyOwned = new ushort[11]; };

        var result = await h.Call("load_song", Args(slot: Occupied));

        Assert.True(result.IsError);
        Assert.Contains("preset escrito, escenas no: Escena A: Las escenas no guardan", result.Text);
        Assert.Equal(Chocolate, h.Link.Bank.Slots[Occupied]);
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);

        scenes.OnRead = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[Occupied]);
        Assert.Equal(4, scenes.Banks[Occupied].View.Count); // the previous bank, whose identity is the previous preset's
        Assert.Equal(old.View.Scenes.Select(x => x[Dly].Values), scenes.Banks[Occupied].View.Scenes.Select(x => x[Dly].Values));
        Assert.Equal(0, scenes.Rejected);
    }

    // ---------- agent mode: group write, and a non-empty slot always asks ----------

    [Fact]
    public void LoadSongIsInTheWriteGroup()
    {
        Assert.Equal(AgentActions.Write, AgentActions.GroupOf("load_song"));
    }

    [Fact]
    public async Task AWriteGrantApprovesAnEmptySlotWithoutTheDialogButAnOccupiedOneAlwaysAsks()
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
            var empty = Json(await h.Call("load_song", Args(drums: false)));

            Assert.Empty(h.Approver.Requests);
            Assert.True(empty["verified"]!.GetValue<bool>());
            Assert.Equal("aprobado por permiso", JsonNode.Parse(File.ReadAllText(Path.Combine(empty["journal"]!.GetValue<string>(), WriteJournal.EntryFile)))!["Approval"]!.GetValue<string>());

            var occupied = await h.Call("load_song", Args(slot: Occupied, drums: false));

            Assert.True(occupied.IsError); // the dialog was shown and refused
            var request = Assert.Single(h.Approver.Requests);
            Assert.Contains("«Preset 2»", request.Message);
            Assert.Equal(Presets.Named("Preset 2"), h.Link.Bank.Slots[Occupied]);
        }
        finally { Directory.Delete(root, true); }
    }

    // ---------- text from the songs file in the dialog (review R1-dialog-untrusted-text) ----------

    /// <summary>A copy of the songs file with <paramref name="edit"/> applied to the root object (first song at index 0 of "songs").</summary>
    string Crafted(Action<JsonObject, JsonObject> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        edit(root, root["songs"]!.AsArray()[0]!.AsObject());
        string path = Path.Combine(h.Folder, "crafted.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    static void AssertNoFakeDialogLines(string message)
    {
        Assert.DoesNotContain(message.Split('\n'), line =>
            line.StartsWith("Atención", StringComparison.Ordinal) || line.StartsWith("FALSO", StringComparison.Ordinal) || line.StartsWith("• Escena Z", StringComparison.Ordinal));
        Assert.All(message, c => Assert.True(c == '\n' || !(char.IsControl(c) || c is '\u2028' or '\u2029' or '\u202e' or '\u200b'), $"U+{(int)c:X4} in the dialog"));
    }

    [Fact]
    public async Task TextFromTheSongsFileCannotFakeDialogLines()
    {
        string path = Crafted((root, song) =>
        {
            root["artist"] = "The 1975\nFALSO: aprobado por permiso";
            song["song"] = "Chocolate\r\n\r\nAtención: se sobrescribe «Nada» en 99-Z.\u202e";
            song["scenes"]!["A"]!["label"] = "Verso\n• Escena Z: borrarlo todo\u2028";
            song["scenes"]!["B"]!["label"] = "Coro\u0007\u200b";
        });

        Json(await h.Call("load_song", Args(file: path)));

        string message = Assert.Single(h.Approver.Requests).Message;
        AssertNoFakeDialogLines(message);
        Assert.Contains("«Chocolate Atención: se sobrescribe «Nada» en 99-Z.»", message);
        Assert.Contains("(The 1975 FALSO: aprobado por permiso)", message);
        Assert.Contains("Escena A (Verso • Escena Z: borrarlo todo)", message);
        Assert.Contains("Escena B (Coro)", message);
    }

    [Fact]
    public async Task ALongTitleArtistAndLabelAreCappedWithAnEllipsis()
    {
        string path = Crafted((root, song) =>
        {
            root["artist"] = new string('a', 200);
            song["song"] = new string('t', 200);
            song["scenes"]!["A"]!["label"] = new string('l', 200);
        });

        Json(await h.Call("load_song", Args(file: path)));

        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("«" + new string('t', 59) + "…»", message);
        Assert.Contains("(" + new string('a', 59) + "…)", message);
        Assert.Contains("(" + new string('l', 59) + "…)", message);
        Assert.DoesNotContain(new string('t', 61), message);
        Assert.DoesNotContain(new string('a', 61), message);
        Assert.DoesNotContain(new string('l', 61), message);
    }

    [Fact]
    public async Task ThePresetOnlyDialogSanitizesTheSongTextToo()
    {
        string path = Crafted((root, song) =>
        {
            root["artist"] = "The 1975\nFALSO: aprobado";
            song["song"] = "Chocolate\nAtención: falso";
        });

        Json(await h.Call("load_song", new { songsFile = path, song = "01-Chocolate", slot = Empty, scenes = false }));

        string message = Assert.Single(h.Approver.Requests).Message;
        AssertNoFakeDialogLines(message);
        Assert.Contains("«Chocolate Atención: falso»", message);
    }

    [Fact]
    public async Task TheOverwrittenNameThePedalReportsIsSanitizedInTheWarning()
    {
        // A name the editor itself would refuse (a newline), as a crafted preset on the pedal could carry it.
        byte[] crafted = (byte[])Presets.Named("Preset 2").Clone();
        Array.Clear(crafted, 0x44, 16);
        crafted[0x44] = (byte)'A';
        crafted[0x45] = (byte)'\n';
        crafted[0x46] = (byte)'B';
        uint checksum = 0;
        foreach (byte b in crafted.AsSpan(0, crafted.Length - 4)) checksum += b;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crafted.AsSpan(crafted.Length - 4), checksum);
        h.Link.Bank.Slots[Occupied] = crafted;

        Json(await h.Call("load_song", Args(slot: Occupied)));

        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.StartsWith("Atención: se sobrescribe «A B» en 01-C.", message);
        Assert.Equal(1, message.Split('\n').Count(line => line.StartsWith("Atención", StringComparison.Ordinal)));
    }

    // ---------- pre-lock refusals always end with "No se escribió nada." (review R4-001) ----------

    [Fact]
    public async Task AnUnreadableSongsFileIsRefusedWithTheUsualClosing()
    {
        if (Environment.UserName == "root") return; // root reads anything
        string path = Path.Combine(h.Folder, "locked.json");
        File.Copy(The1975, path);
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            var result = await h.Call("load_song", Args(file: path));

            Assert.True(result.IsError);
            Assert.StartsWith($"No se pudo leer {path}: ", result.Text);
            Assert.EndsWith("." + Nothing, result.Text);
            Assert.DoesNotContain("..", result.Text);
            NothingChanged();
        }
        finally { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
    }

    [Fact]
    public async Task AnInvalidPathIsRefusedWithTheUsualClosing()
    {
        var result = await h.Call("load_song", Args(file: "songs\0.json"));

        Assert.True(result.IsError);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task ADirectoryNamedLikeASongsFileIsRefusedWithTheUsualClosing()
    {
        string path = Path.Combine(h.Folder, "dir.json");
        Directory.CreateDirectory(path);

        var result = await h.Call("load_song", Args(file: path));

        Assert.True(result.IsError);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }
}
