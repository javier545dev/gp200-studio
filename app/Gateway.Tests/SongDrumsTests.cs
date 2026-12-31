using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T8/S8a: a song of presets/songs/*.json may carry <c>drums</c> ({ pattern, bpm }). load_song and load_setlist
/// leave the pedal on that stock drum pattern and tempo (the global drum records the app's Settings area edits) in the SAME guarded write,
/// dialog and journal; undo_last_write restores the previous pattern and tempo. Fixture: presets/songs/the-1975.json, whose 01-Chocolate
/// carries { pattern: "Pop 1" } and so the song's own 100 BPM. Fakes only: no MIDI, no dialog.
/// </summary>
public class SongDrumsTests : IDisposable
{
    const int Empty = 5;      // 02-B
    const int ClassicRock1 = 1, PedalBpm = 120; // the fake pedal's drum state: pattern slot 0 (1-based 1), 120 BPM
    static readonly string[] Three = ["01-Chocolate", "02-The-Sound", "03-Robbers"];

    readonly Harness h = new();

    public SongDrumsTests() => h.Link.Scenes!.EmptyOwned = [.. Enumerable.Repeat((ushort)0x7fff, 11)];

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

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    /// <summary>A copy of the songs file with <paramref name="edit"/> applied to the songs array.</summary>
    string Variant(Action<JsonArray> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        edit(root["songs"]!.AsArray());
        string path = Path.Combine(h.Folder, "variant.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    /// <summary>What the pedal holds now: the selected pattern (1-100) and the tempo, as its global drum record says.</summary>
    (int Pattern, int Bpm) Pedal()
    {
        var settings = new DeviceSettings(h.Link.Settings.Records);
        return (settings.Drum(0) + 1, settings.Drum(2));
    }

    /// <summary>The user changed the drums on the pedal (not through the gateway).</summary>
    void PedalDrumsAre(int pattern, int bpm)
    {
        var record = h.Link.Settings.Records.Single(r => r.Type == 0x1002);
        BinaryPrimitives.WriteUInt16LittleEndian(record.Value.AsSpan(0), (ushort)(pattern - 1));
        BinaryPrimitives.WriteUInt16LittleEndian(record.Value.AsSpan(2), (ushort)bpm);
    }

    object Song(int slot = Empty, string song = "01-Chocolate", string? file = null, bool? drums = null) =>
        drums is null ? new { songsFile = file ?? The1975, song, slot } : new { songsFile = file ?? The1975, song, slot, drums };

    object Setlist(string[]? songs = null, string? file = null, bool? drums = null) =>
        drums is null ? new { songsFile = file ?? The1975, songs = songs ?? Three, firstSlot = Empty }
            : new { songsFile = file ?? The1975, songs = songs ?? Three, firstSlot = Empty, drums };

    JournalEntry OnlyEntry(out string folder)
    {
        folder = Directory.GetDirectories(h.Paths.Journal).Single();
        return WriteJournal.Read(folder);
    }

    // ---------- load_song ----------

    [Fact]
    public async Task LoadSongLeavesThePedalOnTheSongsPatternAndTempoInTheSameDialogAndJournal()
    {
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());

        var json = Json(await h.Call("load_song", Song()));

        Assert.Equal((48, 100), Pedal()); // Pop 1 at the song's own 100 BPM
        Assert.Equal(["Drum 0 = 47", "Drum 2 = 100"], h.Link.Settings.Applied);
        var request = Assert.Single(h.Approver.Requests); // ONE dialog: preset, scenes and drums
        Assert.Contains("Batería: patrón 48 «Pop 1» a 100 BPM (ahora: patrón 1 «Classic Rock 1», 120 BPM)", request.Message);
        Assert.True(json["verified"]!.GetValue<bool>());
        var drums = json["drums"]!;
        Assert.Equal((48, "Pop 1", 100, 1, 120), (drums["pattern"]!.GetValue<int>(), drums["name"]!.GetValue<string>(), drums["bpm"]!.GetValue<int>(),
            drums["previousPattern"]!.GetValue<int>(), drums["previousBpm"]!.GetValue<int>()));
        Assert.True(drums["changed"]!.GetValue<bool>());
        Assert.True(drums["verified"]!.GetValue<bool>());
        var entry = OnlyEntry(out string folder);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.Contains(entry.Changes!, line => line.StartsWith("Batería: patrón 48 «Pop 1»", StringComparison.Ordinal));
        var before = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "antes-bateria.json")))!;
        Assert.Equal((1, 120), (before["pattern"]!.GetValue<int>(), before["bpm"]!.GetValue<int>()));
        var after = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "despues-bateria.json")))!;
        Assert.Equal((48, 100), (after["pattern"]!.GetValue<int>(), after["bpm"]!.GetValue<int>()));
    }

    [Fact]
    public async Task TheDrumsAreAppliedOnlyAfterThePresetWasWrittenAndVerified()
    {
        h.Link.Scenes!.FailWrite = new IOException("USB cae");

        var result = await h.Call("load_song", Song());

        Assert.True(result.IsError);
        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
    }

    [Fact]
    public async Task ARefusedDialogLeavesTheDrumsAlone()
    {
        h.Approver.Answer = false;

        var result = await h.Call("load_song", Song());

        Assert.True(result.IsError);
        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
    }

    [Fact]
    public async Task DrumsFalseLoadsThePresetWithoutTouchingTheDrums()
    {
        var json = Json(await h.Call("load_song", Song(drums: false)));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.DoesNotContain("Batería", Assert.Single(h.Approver.Requests).Message);
        Assert.Null(json["drums"]);
        Assert.False(File.Exists(Path.Combine(json["journal"]!.GetValue<string>(), "antes-bateria.json")));
    }

    [Fact]
    public async Task ASongWithoutDrumsLeavesThemAlone()
    {
        var json = Json(await h.Call("load_song", Song(song: "02-The-Sound")));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.DoesNotContain("Batería", Assert.Single(h.Approver.Requests).Message);
        Assert.Null(json["drums"]);
    }

    [Fact]
    public async Task DrumsAlreadyAsTheSongWantsThemAreReportedAndNothingIsSent()
    {
        PedalDrumsAre(48, 100);

        var json = Json(await h.Call("load_song", Song()));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.Contains("Batería: la pedalera ya está en el patrón 48 «Pop 1» a 100 BPM; sin cambios", Assert.Single(h.Approver.Requests).Message);
        Assert.False(json["drums"]!["changed"]!.GetValue<bool>());
        Assert.False(File.Exists(Path.Combine(json["journal"]!.GetValue<string>(), "antes-bateria.json")));
    }

    [Fact]
    public async Task OnlyTheTempoIsSentWhenThePatternAlreadyMatches()
    {
        PedalDrumsAre(48, 90);

        Json(await h.Call("load_song", Song()));

        Assert.Equal(["Drum 2 = 100"], h.Link.Settings.Applied);
    }

    [Fact]
    public async Task ADrumChangeAlwaysShowsTheDialogEvenWithAWriteGrant()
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
            var withDrums = await h.Call("load_song", Song());

            Assert.True(withDrums.IsError); // the global drum setting is not covered by a slot grant: the dialog was shown and refused
            Assert.Single(h.Approver.Requests);
            Assert.Empty(h.Link.Settings.Applied);

            var without = Json(await h.Call("load_song", Song(song: "02-The-Sound"))); // no drums: the grant approves the empty slot

            Assert.True(without["verified"]!.GetValue<bool>());
            Assert.Single(h.Approver.Requests);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task AnUnreadableDrumStateRefusesBeforeAnythingIsSent()
    {
        h.Link.Settings.FailRead = new IOException("sin respuesta");

        var result = await h.Call("load_song", Song());

        Assert.True(result.IsError);
        Assert.Contains("No se pudo leer la batería de la pedalera: sin respuesta. No se escribió nada.", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Empty(h.Approver.Requests);
        Assert.False(Directory.Exists(h.Paths.Journal));
    }

    [Fact]
    public async Task APedalThatKeepsTheOldDrumsAfterThePresetWroteIsReportedAndUndoRestoresThePreset()
    {
        h.Link.Settings.Ignore = true; // the pedal answers but keeps the old value

        var result = await h.Call("load_song", Song());

        Assert.True(result.IsError);
        Assert.Contains("Se escribió y verificó el preset en 02-B", result.Text);
        Assert.Contains("la batería no quedó como pide la canción", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        var entry = OnlyEntry(out string folder);
        Assert.Equal(WriteJournal.Mismatch, entry.Status);
        Assert.True(File.Exists(Path.Combine(folder, "antes-bateria.json")));
        Assert.Equal(Presets.Named("EMPTY").Length, h.Link.Bank.Slots[Empty].Length);
        Assert.NotEqual(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]); // the preset was written

        h.Link.Settings.Ignore = false;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
    }

    // ---------- undo ----------

    [Fact]
    public async Task UndoRestoresThePreviousPatternAndTempoInTheSameDialog()
    {
        PedalDrumsAre(7, 135);
        Json(await h.Call("load_song", Song()));
        Assert.Equal((48, 100), Pedal());
        h.Approver.Requests.Clear();

        var undo = Json(await h.Call("undo_last_write"));

        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]);
        Assert.Equal((7, 135), Pedal());
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("Batería (se restaura): patrón 7 «Hard Rock 1» a 135 BPM (ahora: patrón 48 «Pop 1», 100 BPM)", request.Message);
        Assert.DoesNotContain("la batería cambió", request.Message);
        Assert.Equal(7, undo["drums"]!["pattern"]!.GetValue<int>());
        Assert.True(undo["drums"]!["verified"]!.GetValue<bool>());
    }

    [Fact]
    public async Task UndoWarnsWhenTheDrumsChangedSinceTheAgentWrote()
    {
        Json(await h.Call("load_song", Song()));
        PedalDrumsAre(30, 80); // the user changed them on the pedal afterwards
        h.Approver.Requests.Clear();

        Json(await h.Call("undo_last_write"));

        Assert.Contains("Atención: la batería cambió después de la escritura del agente", Assert.Single(h.Approver.Requests).Message);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
    }

    [Fact]
    public async Task UndoOfASongWrittenWithoutDrumsTouchesNoDrums()
    {
        Json(await h.Call("load_song", Song(song: "02-The-Sound")));
        PedalDrumsAre(30, 80);
        h.Link.Settings.Applied.Clear();

        Json(await h.Call("undo_last_write"));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((30, 80), Pedal());
    }

    // R1-undo-drums-never-applied (review-1f1b97ea86f93d0c): antes-bateria.json is journaled before anything is sent, so its presence alone
    // does not say the drum stage ran; undo restores the drums only when the journal says they were sent.

    [Fact]
    public async Task UndoOfASongWhosePresetWriteFailedNeverTouchesTheDrums()
    {
        h.Link.Scenes!.FailWrite = new IOException("USB cae");
        Assert.True((await h.Call("load_song", Song())).IsError);
        Assert.Empty(h.Link.Settings.Applied); // the drum stage never ran
        h.Link.Scenes.FailWrite = null;
        PedalDrumsAre(30, 80); // the user set other drums meanwhile
        h.Approver.Requests.Clear();

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]);
        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((30, 80), Pedal());
        var request = Assert.Single(h.Approver.Requests);
        Assert.DoesNotContain("atería", request.Message);
        Assert.Null(JsonNode.Parse(undo.Text)!["drums"]);
    }

    [Fact]
    public async Task UndoOfASetlistThatStoppedHalfWayNeverTouchesTheDrums()
    {
        h.Link.Scenes!.FailWriteAt = slot => slot == 6 ? new IOException("USB cae") : null;
        Assert.True((await h.Call("load_setlist", Setlist())).IsError);
        Assert.Empty(h.Link.Settings.Applied);
        h.Link.Scenes.FailWriteAt = null;
        PedalDrumsAre(30, 80);
        h.Approver.Requests.Clear();

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((30, 80), Pedal());
        var request = Assert.Single(h.Approver.Requests);
        Assert.DoesNotContain("atería", request.Message);
        Assert.Null(JsonNode.Parse(undo.Text)!["drums"]);
    }

    // R4-undo-blocked-by-drum-read: an unreadable drum state must not block restoring the presets; the drums are then left alone, and said so.

    [Fact]
    public async Task UndoStillRestoresThePresetWhenTheDrumStateCannotBeRead()
    {
        PedalDrumsAre(7, 135);
        Json(await h.Call("load_song", Song()));
        h.Link.Settings.FailRead = new IOException("sin respuesta");
        h.Link.Settings.Applied.Clear();
        h.Approver.Requests.Clear();

        var undo = Json(await h.Call("undo_last_write"));

        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]);
        Assert.Empty(h.Link.Settings.Applied);
        var message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("la batería NO se restaura", message);
        Assert.Contains("sin respuesta", message);
        Assert.DoesNotContain("Batería (se restaura)", message);
        var drums = undo["drums"]!;
        Assert.False(drums["restored"]!.GetValue<bool>());
        Assert.Contains("sin respuesta", drums["reason"]!.GetValue<string>());
        Assert.Equal((48, 100), Pedal()); // still the song's drums: left alone, not guessed
    }

    [Fact]
    public async Task UndoOfASetlistStillRestoresThePresetsWhenTheDrumStateCannotBeRead()
    {
        Json(await h.Call("load_setlist", Setlist()));
        h.Link.Settings.FailRead = new IOException("sin respuesta");
        h.Approver.Requests.Clear();

        var undo = Json(await h.Call("undo_last_write"));

        Assert.Equal(Presets.Named("EMPTY"), h.Link.Bank.Slots[Empty]);
        Assert.Contains("la batería NO se restaura", Assert.Single(h.Approver.Requests).Message);
        Assert.False(undo["drums"]!["restored"]!.GetValue<bool>());
    }

    // ---------- load_setlist ----------

    [Fact]
    public async Task LoadSetlistAppliesTheFirstSongsDrumsOnceInTheSameDialogAndJournal()
    {
        var json = Json(await h.Call("load_setlist", Setlist()));

        Assert.Equal((48, 100), Pedal());
        Assert.Equal(["Drum 0 = 47", "Drum 2 = 100"], h.Link.Settings.Applied);
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("Batería de «Chocolate» (primera canción): patrón 48 «Pop 1» a 100 BPM (ahora: patrón 1 «Classic Rock 1», 120 BPM)", request.Message);
        Assert.Equal(48, json["drums"]!["pattern"]!.GetValue<int>());
        Assert.True(json["drums"]!["verified"]!.GetValue<bool>());
        var entry = OnlyEntry(out string folder);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.True(File.Exists(Path.Combine(folder, "antes-bateria.json")));
        Assert.True(File.Exists(Path.Combine(folder, "despues-bateria.json")));
    }

    [Fact]
    public async Task LaterSongsDrumsAreNotAppliedAndTheDialogSaysSo()
    {
        string file = Variant(songs => songs[1]!["drums"] = new JsonObject { ["pattern"] = "Funk 1", ["bpm"] = 125 });

        Json(await h.Call("load_setlist", Setlist(file: file)));

        Assert.Equal((48, 100), Pedal()); // only the first song's
        Assert.Equal(["Drum 0 = 47", "Drum 2 = 100"], h.Link.Settings.Applied);
        Assert.Contains("La batería de «The Sound» no se aplica: la pedalera tiene una sola batería y load_setlist solo usa la de la primera canción.",
            Assert.Single(h.Approver.Requests).Message);
    }

    [Fact]
    public async Task ASetlistWhoseFirstSongHasNoDrumsLeavesThemAlone()
    {
        Json(await h.Call("load_setlist", Setlist(songs: ["02-The-Sound", "01-Chocolate"])));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
        Assert.Contains("La batería de «Chocolate» no se aplica", Assert.Single(h.Approver.Requests).Message);
    }

    [Fact]
    public async Task LoadSetlistWithDrumsFalseTouchesNoDrums()
    {
        var json = Json(await h.Call("load_setlist", Setlist(drums: false)));

        Assert.Empty(h.Link.Settings.Applied);
        Assert.DoesNotContain("Batería", Assert.Single(h.Approver.Requests).Message);
        Assert.Null(json["drums"]);
    }

    [Fact]
    public async Task ASetlistThatStopsHalfWayDoesNotApplyTheDrums()
    {
        h.Link.Scenes!.FailWriteAt = slot => slot == 6 ? new IOException("USB cae") : null;

        var result = await h.Call("load_setlist", Setlist());

        Assert.True(result.IsError);
        Assert.Empty(h.Link.Settings.Applied);
        Assert.Equal((ClassicRock1, PedalBpm), Pedal());
    }

    [Fact]
    public async Task UndoOfASetlistRestoresThePreviousDrums()
    {
        PedalDrumsAre(7, 135);
        Json(await h.Call("load_setlist", Setlist()));
        Assert.Equal((48, 100), Pedal());
        h.Approver.Requests.Clear();

        Json(await h.Call("undo_last_write"));

        Assert.Equal((7, 135), Pedal());
        Assert.Contains("Batería (se restaura): patrón 7 «Hard Rock 1» a 135 BPM (ahora: patrón 48 «Pop 1», 100 BPM)", Assert.Single(h.Approver.Requests).Message);
    }

    [Fact]
    public async Task ASetlistDrumChangeAlsoForcesTheDialogWithAWriteGrant()
    {
        string root = Path.Combine("/tmp", $"gpg-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(root);
        string channel = Path.Combine(root, AgentGrantChannel.DirectoryName);
        var grant = new AgentGrant(AgentGrants.Version, [AgentActions.Write], [new SlotRange(0, 255)], DateTime.UtcNow);
        using var app = AgentGrantServer.Start(channel, () => grant);
        h.Tools.Grants = new AgentGrantClient(channel) { PeerProblem = peer => peer.Pid == Environment.ProcessId ? null : "no es la app" };
        h.Approver.Answer = false;
        try
        {
            var result = await h.Call("load_setlist", Setlist());

            Assert.True(result.IsError);
            Assert.Single(h.Approver.Requests);
            Assert.Empty(h.Link.Settings.Applied);
        }
        finally { Directory.Delete(root, true); }
    }
}
