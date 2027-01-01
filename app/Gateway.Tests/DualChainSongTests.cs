using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/dual-chain-songs.md T2/S3: a song spec with a Dual Chain `routing` loads through load_song / load_setlist: the preset carries the chain
/// permutation, mode, send/return and VOL words 13/14, the dialog lists both paths, Scenes may change blend/align/inverted (never the topology),
/// the live-only pan is reported as not applied (the gateway has no branch-pan path) and undo restores. Fakes only: no MIDI, no dialog.
/// </summary>
public class DualChainSongTests : IDisposable
{
    const string Nothing = " No se escribió nada.";
    const int Empty = 5;        // 02-B: "EMPTY"
    const int Vol = 10;
    const int VolWords = 0xa0 + Vol * 72 + 12;
    const string Paths = "Cadena doble: A = AMP, CAB · B = MOD, DLY · mezcla 50";

    readonly Harness h = new();

    public DualChainSongTests()
    {
        h.Link.Scenes!.EmptyOwned = [.. Enumerable.Range(0, 11).Select(_ => (ushort)0x7fff)];
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.PresetAdmission | FirmwareFlags.Chain, 1024, true, true, 7, [1, 2, 3, 4]);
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

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    /// <summary>The demo's routing (Start 4, Split 6, End 8, blend 50): AMP+CAB on path A, MOD+DLY on path B.</summary>
    static JsonObject DemoRouting() => JsonNode.Parse("""
        { "mode": "dual", "pre": ["PRE","WAH","DST","NR"], "a": ["AMP","CAB"], "b": ["MOD","DLY"], "post": ["EQ","RVB","VOL"], "blend": 50 }
        """)!.AsObject();

    /// <summary>A copy of the The 1975 songs file whose first two songs are edited by <paramref name="edit"/> (the first one gets the demo routing, no drums).</summary>
    string Songs(Action<JsonObject>? edit = null, Action<JsonObject>? second = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(RepoFile("presets", "songs", "the-1975.json")))!.AsObject();
        var songs = root["songs"]!.AsArray();
        var chocolate = songs[0]!.AsObject();
        chocolate.Remove("drums");
        chocolate["routing"] = DemoRouting();
        edit?.Invoke(chocolate);
        second?.Invoke(songs[1]!.AsObject());
        string path = Path.Combine(h.Folder, "dual.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    object Args(string file, bool scenes = true) => scenes
        ? new { songsFile = file, song = "01-Chocolate", slot = Empty, drums = false }
        : new { songsFile = file, song = "01-Chocolate", slot = Empty, scenes = false, drums = false };

    static uint Word(byte[] preset, int slot) => BitConverter.ToUInt32(preset, VolWords + slot * 4);

    static uint Packed(int end, int split, int start, bool inverted, int align) =>
        0x43400000u | (uint)end << 16 | (uint)split << 12 | (uint)start << 8 | (inverted ? 128u : 0) | (uint)(align + 32);

    void NothingChanged()
    {
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain(h.Link.Scenes?.Calls ?? [], c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task LoadSongWritesTheDualChainPresetAndTheDialogListsBothPaths()
    {
        var json = Json(await h.Call("load_song", Args(Songs())));

        byte[] preset = h.Link.Bank.Slots[Empty];
        Assert.Equal(new byte[] { 0, 1, 2, 4, 3, 5, 7, 8, 6, 9, 10 }, preset[0x94..0x9f]);
        Assert.Equal(0x86, preset[0x42]);
        Assert.Equal((4, 8), (preset[0x92], preset[0x93]));
        Assert.Equal(0x43486420u, Word(preset, 13));
        Assert.Equal(50f, BitConverter.ToSingle(preset, VolWords + 14 * 4));
        Assert.Contains(Paths, Assert.Single(h.Approver.Requests).Message);
        Assert.True(json["verified"]!.GetValue<bool>());
        var routing = json["routing"]!;
        Assert.Equal("dual", routing["mode"]!.GetValue<string>());
        Assert.Equal(["AMP", "CAB"], routing["a"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal(["MOD", "DLY"], routing["b"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal(50, routing["blend"]!.GetValue<double>());
        Assert.Null(routing["pan"]);
    }

    [Fact]
    public async Task ASingleChainSongHasNoDualChainLineAndNoRoutingInTheResult()
    {
        var json = Json(await h.Call("load_song", new { songsFile = RepoFile("presets", "songs", "the-1975.json"), song = "02-The-Sound", slot = Empty }));

        Assert.DoesNotContain("Cadena doble", Assert.Single(h.Approver.Requests).Message);
        Assert.Null(json["routing"]);
        Assert.Equal(0, h.Link.Bank.Slots[Empty][0x42]);
    }

    [Fact]
    public async Task ScenesMayChangeBlendAlignAndInvertedAndTheDialogSaysSo()
    {
        string file = Songs(s => s["scenes"]!["B"]!["changes"]!.AsObject()["routing"] = JsonNode.Parse("""{ "blend": 80, "align": 3, "inverted": true }"""));

        Json(await h.Call("load_song", Args(file)));

        var view = h.Link.Scenes!.Banks[Empty].View;
        Assert.Equal(80f, view.Scenes[1][Vol].Values[14]);
        Assert.Equal(Packed(8, 6, 4, true, 3), BitConverter.SingleToUInt32Bits(view.Scenes[1][Vol].Values[13]));
        // Scene A and the base keep the preset's words: the topology is the preset's, never a Scene's.
        Assert.Equal(50f, view.Scenes[0][Vol].Values[14]);
        Assert.Equal(0x43486420u, BitConverter.SingleToUInt32Bits(view.Scenes[0][Vol].Values[13]));
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("Escena B: cadena doble mezcla 50 -> 80", message);
        Assert.Contains("Escena B: cadena doble alineación 0 -> 3", message);
        Assert.Contains("Escena B: cadena doble fase invertida no -> sí", message);
    }

    [Fact]
    public async Task ASceneThatChangesTheTopologyIsRefusedBeforeAnythingIsSent()
    {
        string file = Songs(s => s["scenes"]!["A"]!["changes"]!.AsObject()["routing"] = JsonNode.Parse("""{ "a": ["AMP"] }"""));

        var result = await h.Call("load_song", Args(file));

        Assert.True(result.IsError);
        Assert.Contains("\"a\" changes the Dual Chain topology; scenes may only change blend, align and inverted", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task AnInvalidRoutingIsRefusedWithTheBuildText()
    {
        string file = Songs(s => s["routing"]!["blend"] = 101);

        var result = await h.Call("load_song", Args(file));

        Assert.True(result.IsError);
        Assert.Contains("routing: blend 101 outside 0..100", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task WithoutScenesTheDialogStillListsTheTwoPaths()
    {
        Json(await h.Call("load_song", Args(Songs(), scenes: false)));

        Assert.Contains(Paths, Assert.Single(h.Approver.Requests).Message);
        Assert.Equal(0x86, h.Link.Bank.Slots[Empty][0x42]);
    }

    [Fact]
    public async Task FirmwareWithoutTheChainCapabilityIsRefusedBeforeAnythingIsSent()
    {
        h.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.PresetAdmission, 1024, true, true, 7, [1, 2, 3, 4]);

        var result = await h.Call("load_song", Args(Songs()));

        Assert.True(result.IsError);
        Assert.Contains("Cadena doble", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }

    [Fact]
    public async Task PanIsReportedAsNotAppliedBecauseTheGatewayHasNoBranchPanPath()
    {
        string file = Songs(s => s["routing"]!["pan"] = JsonNode.Parse("""{ "a": -30, "b": 30 }"""));

        var json = Json(await h.Call("load_song", Args(file)));

        var pan = json["routing"]!["pan"]!;
        Assert.Equal(-30, pan["a"]!.GetValue<int>());
        Assert.Equal(30, pan["b"]!.GetValue<int>());
        Assert.False(pan["applied"]!.GetValue<bool>());
        Assert.Contains("no se aplicó", pan["note"]!.GetValue<string>());
        Assert.Contains("Pan en vivo: A -30, B 30", Assert.Single(h.Approver.Requests).Message);
        // The pan never reaches the preset: the file is the same as without it.
        Assert.Equal(0x43486420u, Word(h.Link.Bank.Slots[Empty], 13));
    }

    [Fact]
    public async Task UndoRestoresThePresetAndRemovesTheBank()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[Empty].Clone();
        Json(await h.Call("load_song", Args(Songs())));
        Assert.Equal(0x86, h.Link.Bank.Slots[Empty][0x42]);

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[Empty]);
        Assert.False(h.Link.Scenes!.Banks.ContainsKey(Empty));
    }

    [Fact]
    public async Task LoadSetlistWritesTheDualSongAndASingleChainOneAndListsTheTwoPaths()
    {
        string file = Songs();

        var json = Json(await h.Call("load_setlist", new { songsFile = file, songs = new[] { "01-Chocolate", "02-The-Sound" }, firstSlot = Empty, drums = false }));

        Assert.Equal(0x86, h.Link.Bank.Slots[Empty][0x42]);
        Assert.Equal(0, h.Link.Bank.Slots[Empty + 1][0x42]);
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains(Paths, message);
        Assert.Equal(1, message.Split("Cadena doble").Length - 1);
        var songs = json["songs"]!.AsArray();
        Assert.Equal("dual", songs[0]!["routing"]!["mode"]!.GetValue<string>());
        Assert.Null(songs[1]!["routing"]);
    }

    [Fact]
    public async Task LoadSetlistRefusesASongWithAnInvalidRoutingBeforeAnythingIsSent()
    {
        string file = Songs(second: s => s["routing"] = JsonNode.Parse("""{ "mode": "dual" }"""));

        var result = await h.Call("load_setlist", new { songsFile = file, songs = new[] { "01-Chocolate", "02-The-Sound" }, firstSlot = Empty, drums = false });

        Assert.True(result.IsError);
        Assert.Contains("routing: pre must be a list of blocks", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        NothingChanged();
    }
}
