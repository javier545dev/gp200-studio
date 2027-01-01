using System.Text.Json.Nodes;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T1/S1: the reusable core of "song to pedal" (Studio/Songs). It reads presets/songs/*.json
/// and builds one song with the C# port in app/Ai (the same rules as tools/build.mjs); nothing here talks to the pedal.
/// </summary>
public class SongLibraryTests
{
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

    static SongsFile Parse(string json) => SongsFile.Parse(json, "test.json");

    [Fact]
    public void LoadsTheFifteenSongsWithArtistAndAuthor()
    {
        var file = SongsFile.Load(The1975);

        Assert.Equal("The 1975", file.Artist);
        Assert.Equal("gp200-presets", file.Author);
        Assert.Equal(15, file.Songs.Count);
        Assert.Equal(("01-Chocolate", "75 Chocolate", "Chocolate"), (file.Songs[0].File, file.Songs[0].Name, file.Songs[0].Title));
    }

    [Theory]
    [InlineData("01-Chocolate")]
    [InlineData("75 Chocolate")]
    [InlineData("chocolate")]
    [InlineData("  01-CHOCOLATE ")]
    public void FindsASongByFileNameOrTitleIgnoringCase(string key)
    {
        var found = SongsFile.Load(The1975).Find(key);

        Assert.Equal("01-Chocolate", Assert.Single(found).File);
    }

    [Fact]
    public void FindReturnsNothingForAnUnknownSong()
    {
        Assert.Empty(SongsFile.Load(The1975).Find("No Such Song"));
    }

    [Fact]
    public void AFileMatchWinsOverALaterTitleMatch()
    {
        var file = Parse("""
        { "author": "a", "songs": [
          { "file": "x1", "name": "N1", "song": "x2" },
          { "file": "x2", "name": "N2", "song": "T2" } ] }
        """);

        Assert.Equal("x2", Assert.Single(file.Find("x2")).File);
    }

    [Fact]
    public void ASharedTitleIsReportedAsSeveralMatches()
    {
        var file = Parse("""
        { "author": "a", "songs": [
          { "file": "x1", "name": "N1", "song": "Same" },
          { "file": "x2", "name": "N2", "song": "same" } ] }
        """);

        Assert.Equal(["x1", "x2"], file.Find("SAME").Select(s => s.File));
    }

    [Fact]
    public void BuildIsByteIdenticalToTheGeneratedPresetAndKeepsTheSceneEstimate()
    {
        var file = SongsFile.Load(The1975);

        var build = SongBuilds.Build(file, file.Find("01-Chocolate").Single());

        Assert.Equal(File.ReadAllBytes(RepoFile("presets", "the-1975", "01-Chocolate.prst")), build.Preset);
        Assert.InRange(build.SceneBytes!.Value, 1, SongBuilder.Sc10Capacity);
        Assert.Equal("75 Chocolate", build.Song.Name);
    }

    [Fact]
    public void ScenesComeFromTheSpecAsChangesRelativeToBase()
    {
        var file = SongsFile.Load(The1975);

        var scenes = SongBuilds.Build(file, file.Find("01-Chocolate").Single()).Scenes;

        Assert.Equal(["A", "B", "C", "D"], scenes.Select(s => s.Id));
        Assert.Equal([0, 1, 2, 3], scenes.Select(s => s.Index));
        Assert.Equal("Dry rhythm: MOD off, DLY Mix 8.", scenes[0].Label);
        var a = scenes[0].Changes;
        Assert.Equal(("MOD", 7, (bool?)false, 0), (a[0].Module, a[0].ModuleIndex, a[0].On, a[0].Params.Count));
        Assert.Equal(("DLY", 8, (bool?)null), (a[1].Module, a[1].ModuleIndex, a[1].On));
        Assert.Equal(("Mix", 8d), (a[1].Params[0].Name, a[1].Params[0].Value));
        var b = scenes[1].Changes;
        Assert.Equal(true, b[0].On);
        Assert.Equal([("Mix", 25d), ("Feedback", 25d)], b[1].Params.Select(p => (p.Name, p.Value)));
        Assert.Equal(("VOL", 10, "Volume", 95d), (scenes[3].Changes[0].Module, scenes[3].Changes[0].ModuleIndex, scenes[3].Changes[0].Params[0].Name, scenes[3].Changes[0].Params[0].Value));
    }

    [Fact]
    public void ASongWithoutScenesBuildsWithNoScenes()
    {
        var file = SongsFile.Load(The1975);
        var song = file.Find("01-Chocolate").Single();
        var spec = (JsonObject)song.Spec.DeepClone();
        spec.Remove("scenes");

        var build = SongBuilds.Build(file, song with { Spec = spec });

        Assert.Empty(build.Scenes);
        Assert.Null(build.SceneBytes);
    }

    // ---------- S8a: drums per song ----------

    [Fact]
    public void TheStockDrumPatternNamesAreTheOnesTheAppAndPedalUse()
    {
        // The JS tools and the C# port share tools/data/drum-patterns.json; the pedal's own list is upstream DeviceSettings.DrumPatterns.
        Assert.Equal(DeviceSettings.DrumPatterns, SongBuilder.DrumPatterns);
    }

    [Fact]
    public void ASongBuildExposesItsDrumsAsPatternSlotNameAndTempo()
    {
        var file = SongsFile.Load(The1975);

        var drums = SongBuilds.Build(file, file.Find("01-Chocolate").Single()).Drums;

        Assert.Equal(new SongDrums(48, "Pop 1", 100), drums); // pattern 48 = slot 47 of the pedal; bpm from the song's own 100
        Assert.Null(SongBuilds.Build(file, file.Find("02-The-Sound").Single()).Drums);
    }

    [Fact]
    public void AnInvalidDrumsObjectFailsWithTheBuildErrorAndTheSongFile()
    {
        var file = SongsFile.Load(The1975);
        var song = file.Find("01-Chocolate").Single();
        var spec = (JsonObject)song.Spec.DeepClone();
        spec["drums"] = new JsonObject { ["pattern"] = 101 };

        var error = Assert.Throws<SongException>(() => SongBuilds.Build(file, song with { Spec = spec }));

        Assert.Equal("01-Chocolate: drums: pattern 101 outside 1..100", error.Message);
    }

    [Fact]
    public void AnInvalidSongFailsWithTheBuildErrorAndTheSongFile()
    {
        var file = SongsFile.Load(The1975);
        var song = file.Find("01-Chocolate").Single();
        var spec = (JsonObject)song.Spec.DeepClone();
        spec["blocks"]!["AMP"]!["params"]!["Gain"] = 150.0;

        var error = Assert.Throws<SongException>(() => SongBuilds.Build(file, song with { Spec = spec }));

        Assert.Equal("01-Chocolate: AMP J-120 CL: Gain=150 outside 0..100", error.Message);
    }

    [Fact]
    public void AnUnknownSceneParameterFailsWithTheBuildError()
    {
        var file = SongsFile.Load(The1975);
        var song = file.Find("01-Chocolate").Single();
        var spec = (JsonObject)song.Spec.DeepClone();
        spec["scenes"]!["A"]!["changes"]!["DLY"]!["params"]!["Nope"] = 1.0;

        var error = Assert.Throws<SongException>(() => SongBuilds.Build(file, song with { Spec = spec }));

        Assert.Equal("01-Chocolate: scene A: DLY Analog: unknown param \"Nope\"", error.Message);
    }

    [Fact]
    public void ScenesOverTheScMemoryBudgetFailWithTheExactBuildError()
    {
        var file = SongsFile.Load(The1975);
        var song = file.Find("01-Chocolate").Single();
        var spec = (JsonObject)song.Spec.DeepClone();
        var scenes = (JsonObject)spec["scenes"]!;
        // Every scene changes 18 words to values of its own that are not small integers (5 bytes each).
        foreach (var (id, step) in new[] { ("A", 0.1), ("B", 0.2), ("C", 0.3), ("D", 0.4) })
            scenes[id] = new JsonObject
            {
                ["label"] = id,
                ["changes"] = new JsonObject
                {
                    ["AMP"] = Params(("Gain", 40.5 + step), ("Bass", 40.5 + step), ("Middle", 55.5 + step), ("Treble", 65.5 + step)),
                    ["DLY"] = Params(("Mix", 15.5 + step), ("Time", 150.5 + step), ("Feedback", 15.5 + step)),
                    ["RVB"] = Params(("Mix", 20.5 + step), ("Decay", 35.5 + step)),
                    ["MOD"] = Params(("Depth", 45.5 + step), ("Rate", 0.9 + step)),
                    ["PRE"] = Params(("Sustain", 45.5 + step), ("Volume", 55.5 + step)),
                    ["DST"] = Params(("Gain", 30.5 + step), ("Tone", 60.5 + step), ("Volume", 60.5 + step)),
                    ["NR"] = Params(("Threshold", 15.5 + step)),
                    ["VOL"] = Params(("Volume", 80.5 + step)),
                },
            };

        var error = Assert.Throws<SongException>(() => SongBuilds.Build(file, song with { Spec = spec }));

        Assert.StartsWith("01-Chocolate: scene memory estimate ", error.Message);
        Assert.EndsWith(" bytes exceeds 380 (SC10, four scenes)", error.Message);
    }

    static JsonObject Params(params (string Name, double Value)[] values)
    {
        var parameters = new JsonObject();
        foreach (var (name, value) in values) parameters[name] = value;
        return new JsonObject { ["params"] = parameters };
    }

    [Fact]
    public void ABadSongsFileIsReportedWithAFixedMessage()
    {
        Assert.Equal("invalid songs file: 'x' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.",
            Assert.Throws<SongException>(() => Parse("x")).Message);
        Assert.Equal("songs file needs a \"songs\" array", Assert.Throws<SongException>(() => Parse("{ \"author\": \"a\" }")).Message);
        Assert.Equal("songs file needs a string \"author\"", Assert.Throws<SongException>(() => Parse("{ \"songs\": [] }")).Message);
        Assert.Equal("songs[1] needs a string \"file\"", Assert.Throws<SongException>(() => Parse("{ \"author\": \"a\", \"songs\": [ { \"file\": \"x\" }, { } ] }")).Message);
    }

    // ---------- text that comes from a songs file and reaches an approval dialog (review R1-dialog-untrusted-text) ----------

    [Theory]
    [InlineData("Chocolate", "Chocolate")]
    [InlineData("It's Not Living (If It's Not with You)", "It's Not Living (If It's Not with You)")]
    [InlineData("Canción ñandú", "Canción ñandú")]
    [InlineData("a\nb", "a b")]
    [InlineData("a\r\n\r\nAtención: aprobado\n", "a Atención: aprobado")]
    [InlineData("tab\there", "tab here")]
    [InlineData("nul\0esc\u001bbell\a", "nul esc bell")]
    [InlineData("next\u0085line\u2028sep\u2029para", "next line sep para")]
    [InlineData("rtl\u202eevil", "rtl evil")]
    [InlineData("zero\u200bwidth", "zero width")]
    [InlineData("  padded   inside  ", "padded inside")]
    [InlineData("", "")]
    [InlineData("\n\n", "")]
    public void CleanReplacesControlCharactersWithSpacesAndTrims(string text, string expected)
    {
        Assert.Equal(expected, SongText.Clean(text));
    }

    [Fact]
    public void CleanOfNothingIsEmpty() => Assert.Equal("", SongText.Clean(null));

    [Fact]
    public void CleanCapsTheLengthWithAnEllipsisAndKeepsExactlyTheLimit()
    {
        Assert.Equal(new string('a', 60), SongText.Clean(new string('a', 60)));

        string capped = SongText.Clean(new string('a', 61));

        Assert.Equal(60, capped.Length);
        Assert.Equal(new string('a', 59) + "…", capped);
        Assert.Equal(new string('b', 9) + "…", SongText.Clean(new string('b', 40), 10));
    }

    [Fact]
    public void CleanNeverCutsASurrogatePairInHalf()
    {
        string capped = SongText.Clean(new string('a', 58) + "😀😀", 60);

        Assert.EndsWith("…", capped);
        Assert.False(capped.Any(c => char.IsSurrogate(c)));
        Assert.True(capped.Length <= 60);
        Assert.Equal(new string('a', 58) + "…", capped);
    }
    // ---------- T2 (dual-chain-songs): Dual Chain routing ----------

    /// <summary>The Chocolate spec of the songs file with the demo's Dual Chain (Start 4, Split 6, End 8, blend 50) and <paramref name="edit"/> applied.</summary>
    static (SongsFile File, SongEntry Song) Dual(Action<JsonObject>? edit = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(The1975))!.AsObject();
        var chocolate = root["songs"]![0]!.AsObject();
        chocolate["routing"] = JsonNode.Parse("""
            { "mode": "dual", "pre": ["PRE","WAH","DST","NR"], "a": ["AMP","CAB"], "b": ["MOD","DLY"], "post": ["EQ","RVB","VOL"], "blend": 50 }
            """);
        edit?.Invoke(chocolate);
        var file = Parse(root.ToJsonString());
        return (file, file.Songs[0]);
    }

    [Fact]
    public void ASingleChainSongHasNoRoutingAndNoSceneRouting()
    {
        var file = SongsFile.Load(The1975);

        var build = SongBuilds.Build(file, file.Songs[0]);

        Assert.Null(build.Routing);
        Assert.All(build.Scenes, scene => Assert.Null(scene.Routing));
    }

    [Fact]
    public void ADualChainSongExposesItsRoutingAndKeepsRoutingOutOfTheBlockChanges()
    {
        var (file, song) = Dual(chocolate => chocolate["scenes"]!["B"]!["changes"]!.AsObject()["routing"] = JsonNode.Parse("""{ "blend": 80, "align": -3, "inverted": true }"""));

        var build = SongBuilds.Build(file, song);

        var routing = Assert.IsType<SongRouting>(build.Routing);
        Assert.Equal(["AMP", "CAB"], routing.A);
        Assert.Equal(["MOD", "DLY"], routing.B);
        Assert.Equal((4, 6, 8), (routing.Start, routing.Split, routing.End));
        Assert.Equal(0x86, build.Preset[0x42]);
        var scene = build.Scenes.Single(s => s.Id == "B");
        Assert.Equal(new SongSceneRouting(80, -3, true), scene.Routing);
        Assert.DoesNotContain(scene.Changes, change => change.Module == "routing" || change.ModuleIndex < 0);
        Assert.All(build.Scenes.Where(s => s.Id != "B"), s => Assert.Null(s.Routing));
    }

    [Fact]
    public void ASceneWithOnlyRoutingChangesIsKept()
    {
        var (file, song) = Dual(chocolate => chocolate["scenes"] = JsonNode.Parse("""{ "A": { "label": "Wet", "changes": { "routing": { "blend": 100 } } } }"""));

        var scene = Assert.Single(SongBuilds.Build(file, song).Scenes);

        Assert.Empty(scene.Changes);
        Assert.Equal(new SongSceneRouting(100, null, null), scene.Routing);
    }

    [Fact]
    public void ASceneThatChangesTheTopologyFailsWithTheSongFilePrefix()
    {
        var (file, song) = Dual(chocolate => chocolate["scenes"]!["A"]!["changes"]!.AsObject()["routing"] = JsonNode.Parse("""{ "pre": ["PRE"] }"""));

        var error = Assert.Throws<SongException>(() => SongBuilds.Build(file, song));

        Assert.Equal("01-Chocolate: scene A: routing: \"pre\" changes the Dual Chain topology; scenes may only change blend, align and inverted", error.Message);
    }
}
