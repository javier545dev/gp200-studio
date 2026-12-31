using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T11 / S8d: the drum pattern library (presets/drums/*.json). list_drum_library lists it (read-only, no pedal);
/// build_drum_pattern, audition_drums and save_drum_pattern take a library file as <c>drumsFile</c> and keep their guarded behaviour
/// (build needs no pedal, audition stores nothing and needs no approval, save journals, asks, reads back and is undoable). Fakes only.
/// </summary>
public class DrumLibraryTests : IDisposable
{
    readonly Harness h = new();

    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static string RepoFolder(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine([dir.FullName, .. parts]);
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(Path.Combine(parts));
    }

    string LibraryFolder => Path.Combine(h.Folder, "biblioteca");

    /// <summary>A library file (a pattern as an object, or raw text) under the harness's library folder; returns its path.</summary>
    string Library(string relative, object pattern)
    {
        string path = Path.Combine(LibraryFolder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, pattern as string ?? System.Text.Json.JsonSerializer.Serialize(pattern));
        return path;
    }

    static object Rock(string name = "Rock Lib", int bpm = 96) => new
    {
        format = 1, name, description = "Rock de prueba", meter = "4/4", bars = 1, bpm, genre = new[] { "rock" }, source = "user",
        steps = new Dictionary<string, object> { ["Kick"] = "x.......x.......", ["Snare"] = new[] { 4, 12 }, ["Closed Hi-Hat"] = "X.x.X.x.X.x.X.x." },
    };

    static byte[] PatternOf(string gpdrum) => Convert.FromBase64String(JsonNode.Parse(File.ReadAllText(gpdrum))!["pattern"]!.GetValue<string>());

    // ---------- list_drum_library ----------

    [Fact]
    public async Task List_drum_library_lists_valid_patterns_and_names_the_invalid_ones_without_the_pedal()
    {
        h.Link.Available = false;
        Library("rock.json", Rock());
        Library("ai/waltz.json", new
        {
            name = "Waltz", meter = "3/4", bars = 2, bpm = 90, genre = new[] { "waltz", "folk" }, source = "ai-draft",
            steps = new Dictionary<string, object> { ["Kick"] = "x...........x..........." },
        });
        Library("broken.json", new { name = "Broken", meter = "4/4", bars = 1, bpm = 100, genre = new[] { "rock" }, source = "user", steps = new Dictionary<string, object> { ["Kick"] = "x..z" } });
        Library("notes.txt", "not a pattern");
        Library("worse.json", "{ nope");

        var json = Json(await h.Call("list_drum_library", new { folder = LibraryFolder }));

        Assert.Equal(LibraryFolder, json["folder"]!.GetValue<string>());
        var patterns = json["patterns"]!.AsArray();
        Assert.Equal(["ai/waltz.json", "rock.json"], patterns.Select(p => p!["file"]!.GetValue<string>()).ToArray());
        var rock = patterns[1]!;
        Assert.Equal("Rock Lib", rock["name"]!.GetValue<string>());
        Assert.Equal("4/4", rock["meter"]!.GetValue<string>());
        Assert.Equal(1, rock["bars"]!.GetValue<int>());
        Assert.Equal(96, rock["bpm"]!.GetValue<int>());
        Assert.Equal(["rock"], rock["genre"]!.AsArray().Select(t => t!.GetValue<string>()).ToArray());
        Assert.Equal("user", rock["source"]!.GetValue<string>());
        Assert.Equal(12, rock["hits"]!.GetValue<int>());
        Assert.Equal("Rock de prueba", rock["description"]!.GetValue<string>());
        Assert.Equal(Path.Combine(LibraryFolder, "rock.json"), rock["path"]!.GetValue<string>());
        Assert.Equal("ai-draft", patterns[0]!["source"]!.GetValue<string>());

        var invalid = json["invalid"]!.AsArray();
        Assert.Equal(["broken.json", "worse.json"], invalid.Select(p => p!["file"]!.GetValue<string>()).ToArray());
        Assert.Equal("Kick: character \"z\" is not valid in the grid (use X, x, o, . or -)", invalid[0]!["error"]!.GetValue<string>());
        Assert.StartsWith("the file is not valid JSON", invalid[1]!["error"]!.GetValue<string>());
        Assert.Equal(0, h.Link.Opened);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task List_drum_library_refuses_a_missing_folder_one_outside_the_home_and_an_unknown_argument()
    {
        var missing = await h.Call("list_drum_library", new { folder = Path.Combine(h.Folder, "no-existe") });
        Assert.True(missing.IsError);
        Assert.Contains("No existe la carpeta", missing.Text);

        var outside = await h.Call("list_drum_library", new { folder = "/usr" });
        Assert.True(outside.IsError);
        Assert.Contains("carpeta personal", outside.Text);

        var unknown = await h.Call("list_drum_library", new { carpeta = "x" });
        Assert.True(unknown.IsError);
        Assert.Contains("Argumento desconocido", unknown.Text);
    }

    [Fact]
    public async Task List_drum_library_skips_links_and_oversized_files()
    {
        Library("ok.json", Rock("Ok"));
        string target = Library("elsewhere/target.json", Rock("Linked"));
        File.CreateSymbolicLink(Path.Combine(LibraryFolder, "link.json"), target);
        Library("big.json", new string('x', 70 * 1024));

        var json = Json(await h.Call("list_drum_library", new { folder = Path.Combine(LibraryFolder) }));

        var names = json["patterns"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()).Order().ToArray();
        Assert.Equal(["Linked", "Ok"], names); // the real file in the sub-folder is listed; the link is not
        Assert.Contains(json["invalid"]!.AsArray(), p => p!["file"]!.GetValue<string>() == "big.json" && p["error"]!.GetValue<string>().Contains("tamaño"));
        Assert.DoesNotContain(json["patterns"]!.AsArray(), p => p!["file"]!.GetValue<string>() == "link.json");
    }

    [Fact]
    public async Task The_shipped_library_lists_without_invalid_files()
    {
        string shipped = RepoFolder("presets", "drums");
        string copy = Path.Combine(h.Folder, "shipped");
        foreach (string file in Directory.EnumerateFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            string target = Path.Combine(copy, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var json = Json(await h.Call("list_drum_library", new { folder = copy }));
        Assert.Empty(json["invalid"]!.AsArray());
        Assert.True(json["patterns"]!.AsArray().Count >= 4);
    }

    // ---------- build_drum_pattern with drumsFile ----------

    [Fact]
    public async Task Build_with_a_drums_file_makes_the_same_pattern_as_the_equivalent_arguments_without_the_pedal()
    {
        h.Link.Available = false;
        string path = Library("rock.json", Rock());
        var direct = Json(await h.Call("build_drum_pattern", new
        {
            name = "Rock Lib", bpm = 96, meter = "4/4", bars = 1,
            steps = new Dictionary<string, object> { ["Kick"] = "x.......x.......", ["Snare"] = new[] { 4, 12 }, ["Closed Hi-Hat"] = "X.x.X.x.X.x.X.x." },
        }));
        var fromLibrary = Json(await h.Call("build_drum_pattern", new { drumsFile = path }));

        Assert.Equal(direct["pattern"]!.GetValue<string>(), fromLibrary["pattern"]!.GetValue<string>());
        Assert.Equal("Rock Lib", fromLibrary["name"]!.GetValue<string>());
        Assert.Equal(96, fromLibrary["bpm"]!.GetValue<int>());
        Assert.Equal("4/4", fromLibrary["meter"]!.GetValue<string>());
        Assert.Equal(12, fromLibrary["hits"]!.GetValue<int>());
        Assert.Equal("x.......x.......", fromLibrary["grid"]!["Kick"]!.GetValue<string>());
        string file = fromLibrary["file"]!.GetValue<string>();
        Assert.EndsWith(".gpdrum", file);
        Assert.StartsWith(Path.Combine(h.Paths.AgentBackups, "ritmos"), file);
        Assert.Equal(PatternOf(direct["file"]!.GetValue<string>()), PatternOf(file));
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Build_with_a_drums_file_can_override_the_bpm_hint_and_builds_a_retimed_meter()
    {
        string path = Library("waltz.json", new
        {
            name = "Waltz", meter = "3/4", bars = 2, bpm = 90, genre = new[] { "waltz" }, source = "user",
            steps = new Dictionary<string, object> { ["Kick"] = "x...........x..........." },
        });
        var json = Json(await h.Call("build_drum_pattern", new { drumsFile = path, bpm = 120 }));
        Assert.Equal(120, json["bpm"]!.GetValue<int>());
        Assert.Equal("3/4", json["meter"]!.GetValue<string>());
        var info = DrumPatterns.Decode(Convert.FromBase64String(json["pattern"]!.GetValue<string>()));
        Assert.Equal(720, info.Duration); // 3 quarters x 120 ticks x 2 bars
        Assert.Equal(2, info.Bars);
    }

    [Fact]
    public async Task Build_with_a_drums_file_refuses_what_the_library_format_or_the_arguments_do_not_allow()
    {
        string good = Library("rock.json", Rock());
        string bad = Library("bad.json", new { name = "Bad", meter = "4/4", bars = 1, bpm = 100, genre = new[] { "rock" }, source = "user", steps = new Dictionary<string, object> { ["Cowbell"] = "x" } });
        string text = Library("text.txt", "x");

        var invalid = await h.Call("build_drum_pattern", new { drumsFile = bad });
        Assert.True(invalid.IsError);
        Assert.Contains("no es un ritmo válido de la biblioteca", invalid.Text);
        Assert.Contains("unknown instrument \"Cowbell\"", invalid.Text);
        Assert.EndsWith("No se escribió nada.", invalid.Text);

        foreach (var extra in new object[] { new { drumsFile = good, name = "x" }, new { drumsFile = good, meter = "3/4" }, new { drumsFile = good, bars = 2 }, new { drumsFile = good, steps = new Dictionary<string, object> { ["Kick"] = "x" } } })
        {
            var mixed = await h.Call("build_drum_pattern", extra);
            Assert.True(mixed.IsError);
            Assert.Contains("«drumsFile»", mixed.Text);
        }

        Assert.True((await h.Call("build_drum_pattern", new { drumsFile = text })).IsError);
        Assert.True((await h.Call("build_drum_pattern", new { drumsFile = Path.Combine(h.Folder, "missing.json") })).IsError);
        Assert.True((await h.Call("build_drum_pattern", new { drumsFile = "/etc/hosts.json" })).IsError);
        Assert.False(Directory.Exists(Path.Combine(h.Paths.AgentBackups, "ritmos")));

        // The plain arguments still need name and steps.
        Assert.True((await h.Call("build_drum_pattern", new { meter = "4/4" })).IsError);
    }

    // ---------- audition_drums with drumsFile ----------

    [Fact]
    public async Task Audition_with_a_drums_file_plays_in_ram_without_approval_and_stores_nothing()
    {
        string path = Library("rock.json", Rock());
        var built = Json(await h.Call("build_drum_pattern", new { drumsFile = path }));
        byte[] expected = PatternOf(built["file"]!.GetValue<string>());

        var json = Json(await h.Call("audition_drums", new { drumsFile = path, slot = 5, bpm = 96 }));

        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.True(json["playing"]!.GetValue<bool>());
        Assert.Equal("Rock Lib", json["name"]!.GetValue<string>());
        Assert.Equal(96, new DeviceSettings(h.Link.Settings.Records).Drum(2));
        Assert.Equal(4, h.Link.Drums.Active.Slot);
        Assert.Equal(DrumPatterns.ForSlot(expected, 4), h.Link.Drums.Active.Bytes);
        Assert.False(h.Link.Drums.StoredBank);
        Assert.Empty(h.Approver.Requests);
        Assert.Contains("96 BPM", json["note"]!.GetValue<string>());

        // drums_revert still puts the pedal back.
        Assert.False((await h.Call("drums_revert")).IsError);
        Assert.Equal(120, new DeviceSettings(h.Link.Settings.Records).Drum(2));
    }

    [Fact]
    public async Task Audition_with_a_drums_file_does_not_change_the_tempo_unless_asked_and_names_the_hint()
    {
        string path = Library("rock.json", Rock(bpm: 96));
        var json = Json(await h.Call("audition_drums", new { drumsFile = path }));
        Assert.Equal(120, json["bpm"]!.GetValue<int>());
        Assert.Contains("96 BPM", json["note"]!.GetValue<string>());
        Assert.Equal(120, new DeviceSettings(h.Link.Settings.Records).Drum(2));
    }

    [Fact]
    public async Task Audition_and_save_need_exactly_one_pattern_source()
    {
        string path = Library("rock.json", Rock());
        var built = Json(await h.Call("build_drum_pattern", new { drumsFile = path }))["file"]!.GetValue<string>();

        var both = await h.Call("audition_drums", new { drumsFile = path, patternFile = built });
        Assert.True(both.IsError);
        Assert.Contains("«patternFile» o «drumsFile»", both.Text);
        var neither = await h.Call("audition_drums", new { slot = 2 });
        Assert.True(neither.IsError);
        Assert.Contains("«patternFile» o «drumsFile»", neither.Text);
        var saveBoth = await h.Call("save_drum_pattern", new { slot = 7, drumsFile = path, patternFile = built });
        Assert.True(saveBoth.IsError);
        var saveNeither = await h.Call("save_drum_pattern", new { slot = 7 });
        Assert.True(saveNeither.IsError);
        Assert.Contains("«patternFile» o «drumsFile»", saveNeither.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Drums.StoredBank);
    }

    // ---------- save_drum_pattern with drumsFile ----------

    [Fact]
    public async Task Save_with_a_drums_file_is_guarded_verified_and_undone()
    {
        string path = Library("rock.json", Rock());
        string built = Json(await h.Call("build_drum_pattern", new { drumsFile = path }))["file"]!.GetValue<string>();
        byte[] original = (byte[])h.Link.Drums.Bank[6].Clone();

        var json = Json(await h.Call("save_drum_pattern", new { slot = 7, drumsFile = path }));

        Assert.True(json["verified"]!.GetValue<bool>());
        var request = Assert.Single(h.Approver.Requests);
        Assert.Contains("07 «Hard Rock 1»", request.Message);
        Assert.Contains("12 golpes", request.Message);
        string journal = json["journal"]!.GetValue<string>();
        Assert.Contains(journal, request.Message);
        Assert.True(File.Exists(Path.Combine(journal, "antes.gpdrums")));
        Assert.Equal(DrumPatterns.ForSlot(PatternOf(built), 6), h.Link.Drums.Bank[6]);
        Assert.Contains(path, File.ReadAllText(Path.Combine(journal, "entrada.json")));

        var undo = Json(await h.Call("undo_last_write"));
        Assert.True(undo["verified"]!.GetValue<bool>());
        Assert.Equal(original, h.Link.Drums.Bank[6]);
        Assert.Equal(2, h.Approver.Requests.Count);
    }

    [Fact]
    public async Task Save_with_a_drums_file_that_is_cancelled_or_invalid_writes_nothing()
    {
        string path = Library("rock.json", Rock());
        h.Approver.Answer = false;
        var cancelled = await h.Call("save_drum_pattern", new { slot = 7, drumsFile = path });
        Assert.True(cancelled.IsError);
        Assert.Contains("no aprobó", cancelled.Text);
        Assert.False(h.Link.Drums.StoredBank);

        h.Approver.Answer = true;
        string bad = Library("bad.json", new { name = "Bad", meter = "4/4", bars = 1, bpm = 100, genre = new[] { "rock" }, source = "user", steps = new Dictionary<string, object> { ["Kick"] = "................" } });
        var invalid = await h.Call("save_drum_pattern", new { slot = 7, drumsFile = bad });
        Assert.True(invalid.IsError);
        Assert.Contains("the pattern has no hits", invalid.Text);
        Assert.False(h.Link.Drums.StoredBank);
        Assert.True((await h.Call("undo_last_write")).IsError);
    }

    [Fact]
    public async Task Save_with_a_drums_file_without_drum_length_firmware_is_refused_before_asking()
    {
        string path = Library("waltz.json", new
        {
            name = "Waltz", meter = "3/4", bars = 2, bpm = 90, genre = new[] { "waltz" }, source = "user",
            steps = new Dictionary<string, object> { ["Kick"] = "x" },
        });
        h.Link.Drums.LengthSupported = false;
        var result = await h.Call("save_drum_pattern", new { slot = 1, drumsFile = path });
        Assert.True(result.IsError);
        Assert.Contains("Drum Length", result.Text);
        Assert.Empty(h.Approver.Requests);
    }

    // ---------- shipped patterns and the contract with app/Ai ----------

    [Fact]
    public async Task Every_shipped_pattern_builds_into_a_pattern_the_pedal_accepts()
    {
        string shipped = RepoFolder("presets", "drums");
        foreach (string file in Directory.EnumerateFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(h.Folder, "shipped-" + Path.GetFileName(file));
            File.Copy(file, copy);
            var spec = Gp200.Ai.Drums.DrumLibrary.Parse(File.ReadAllText(file));
            var json = Json(await h.Call("build_drum_pattern", new { drumsFile = copy }));
            Assert.Equal(spec.Hits.Count, json["hits"]!.GetValue<int>());
            Assert.Equal(spec.Meter, json["meter"]!.GetValue<string>());
            Assert.Equal(spec.Bpm, json["bpm"]!.GetValue<int>());
            var info = DrumPatterns.Decode(Convert.FromBase64String(json["pattern"]!.GetValue<string>()));
            Assert.Equal(spec.Bars, info.Bars);
            Assert.Equal(spec.Bytes, Convert.FromBase64String(json["pattern"]!.GetValue<string>()).Length);
        }
    }

    [Fact]
    public void The_library_instruments_are_the_grids_rows()
    {
        Assert.Equal(DrumPatterns.Instruments, Gp200.Ai.Drums.DrumLibrary.Instruments);
    }
}
