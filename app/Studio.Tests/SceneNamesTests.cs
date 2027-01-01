using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3): the firmware's 31 Scene names, how a song spec label maps onto them, and the rename flow
/// (read fresh, confirm, write through the upstream path, verify). Fakes only: nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneNamesTests : IDisposable
{
    readonly string original = UiText.Language;
    public SceneNamesTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    internal sealed class FakeNamesDevice : ISceneNamesDevice
    {
        public PedalSceneNames? Names { get; set; } = new(Slot: 3, Count: 8, Ids: [0, 1, 0, 0, 0, 0, 0, 0]);
        public List<string> Calls { get; } = [];
        public Exception? FailSet { get; set; }
        /// <summary>What the pedal returns after the preset is loaded again: a name set by 7/9 lives in RAM until the preset is stored (L11/L12).</summary>
        public PedalSceneNames? Stored { get; private set; } = new(Slot: 3, Count: 8, Ids: [0, 1, 0, 0, 0, 0, 0, 0]);
        /// <summary>The preset has edits the rename must not store with the name.</summary>
        public bool UnsavedEdits { get; set; }
        public Exception? FailPersist { get; set; }
        /// <summary>The preset is loaded again: only what was stored survives.</summary>
        public void Reload() => Names = Stored;
        public Task<bool> PersistAsync(int slot, byte[] ids)
        {
            Calls.Add($"persist {slot}");
            if (FailPersist is not null) throw FailPersist;
            if (UnsavedEdits) return Task.FromResult(false);
            Stored = Names;
            return Task.FromResult(true);
        }
        public Task<PedalSceneNames?> ReadAsync() { Calls.Add("read"); return Task.FromResult(Names); }
        public Task<PedalSceneNames> SetAsync(PedalSceneNames source, int scene, byte id)
        {
            Calls.Add($"set {scene}={id}");
            if (FailSet is not null) throw FailSet;
            var ids = (byte[])source.Ids.Clone();
            ids[scene] = id;
            return Task.FromResult(Names = source with { Ids = ids });
        }
    }

    [Fact]
    public void The_firmware_has_31_scene_names_and_the_letter_alone_is_id_0()
    {
        Assert.Equal(31, SceneNameCatalog.Names.Count);
        Assert.Equal("Clean", SceneNameCatalog.Names[0]);
        Assert.Equal("Tremolo", SceneNameCatalog.Names[^1]);
        Assert.Equal("Clean", SceneNameCatalog.NameOf(1));
        Assert.Null(SceneNameCatalog.NameOf(0));
        Assert.Null(SceneNameCatalog.NameOf(32));
        Assert.Equal(32, SceneNameCatalog.Ids.Count);
    }

    [Theory]
    [InlineData("Clean", 1)]
    [InlineData("clean", 1)]
    [InlineData("  CRUNCH ", 2)]
    [InlineData("build up", 23)]
    [InlineData("letter", 0)]
    [InlineData("Letter", 0)]
    public void A_name_resolves_by_exact_case_insensitive_match_and_letter_means_no_name(string text, int id)
    {
        Assert.True(SceneNameCatalog.TryParse(text, out byte parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Cle")]
    [InlineData("Clean verse")]
    [InlineData("Default")]
    [InlineData("Soloo")]
    public void A_text_that_is_not_one_of_the_31_names_does_not_resolve(string text) =>
        Assert.False(SceneNameCatalog.TryParse(text, out _));

    [Theory]
    [InlineData("Chorus: MOD on.", 15)]
    [InlineData("Dry: MOD off, DLY off.", 18)]
    [InlineData("Lead: PRE on, DLY Mix 20.", 4)]
    [InlineData("Outro: DST on.", 17)]
    [InlineData("bridge — more delay", 16)]
    [InlineData("Clean", 1)]
    public void A_song_spec_label_maps_by_its_short_name_only_on_an_exact_match(string label, int expected)
    {
        // "Name: what changes": the name before the colon (or dash) is what the scene bar shows, so it is what is matched.
        Assert.Equal((byte)expected, SceneNameCatalog.ForSpecLabel(label));
    }

    [Theory]
    [InlineData("Wall of sound: DST on, RVB Mix 55.")]
    [InlineData("Chorus wall: AMP Gain 60.")]
    [InlineData("Solo: DST on.")]
    [InlineData("Clean verse: DST off.")]
    [InlineData("")]
    public void A_label_without_an_exact_name_leaves_the_letter(string label) => Assert.Null(SceneNameCatalog.ForSpecLabel(label));

    [Fact]
    public void Pedal_names_show_a_name_per_scene_and_none_for_the_letter_alone()
    {
        var names = new PedalSceneNames(3, 4, [0, 4, 0, 31, 0, 0, 0, 0]);
        Assert.Null(names.NameOf(0));
        Assert.Equal("Lead", names.NameOf(1));
        Assert.Equal("Tremolo", names.NameOf(3));
        Assert.Null(names.NameOf(4)); // beyond the four scenes of this bank
        Assert.Null(names.NameOf(-1));
    }

    [Fact]
    public async Task Renaming_reads_fresh_asks_once_and_writes_the_name_through_the_device()
    {
        var device = new FakeNamesDevice();
        var asked = new List<string>();
        var result = await SceneRename.RunAsync(device, expectedSlot: 3, scene: 2, id: 3, confirm: text => { asked.Add(text); return Task.FromResult(true); });
        Assert.Equal(SceneRenameOutcome.Written, result.Outcome);
        Assert.Equal(["read", "set 2=3", "persist 3"], device.Calls);
        Assert.Equal("Drive", result.Names!.NameOf(2));
        var question = Assert.Single(asked);
        Assert.Contains("escena C", question); // names the scene letter
        Assert.Contains("Drive", question);
        Assert.Contains("GP-200", question);
    }

    [Fact]
    public async Task A_renamed_scene_keeps_its_name_after_the_preset_is_loaded_again()
    {
        // L11/L12: 7/9 is volatile. Real pedal: the name was read back right after the write and lost on the next load of the slot.
        var device = new FakeNamesDevice();
        var result = await SceneRename.RunAsync(device, 3, 2, 3, _ => Task.FromResult(true));
        Assert.True(result.Persisted);

        device.Reload();

        Assert.Equal("Drive", (await device.ReadAsync())!.NameOf(2));
        Assert.Equal("Clean", (await device.ReadAsync())!.NameOf(1)); // the names the scenes already had are kept
    }

    [Fact]
    public async Task Removing_a_name_is_persisted_too()
    {
        var device = new FakeNamesDevice();
        var result = await SceneRename.RunAsync(device, 3, 1, 0, _ => Task.FromResult(true));
        Assert.True(result.Persisted);

        device.Reload();

        Assert.Null((await device.ReadAsync())!.NameOf(1));
    }

    [Fact]
    public async Task A_preset_with_unsaved_edits_keeps_the_name_in_RAM_and_says_it_was_not_stored()
    {
        // Storing the preset would save the user's live edits with the name: the rename must not do that.
        var device = new FakeNamesDevice { UnsavedEdits = true };
        var result = await SceneRename.RunAsync(device, 3, 2, 3, _ => Task.FromResult(true));

        Assert.Equal(SceneRenameOutcome.Written, result.Outcome);
        Assert.False(result.Persisted);
        Assert.Equal("Drive", result.Names!.NameOf(2)); // verified in RAM
        device.Reload();
        Assert.Null((await device.ReadAsync())!.NameOf(2)); // lost on reload, as the screen says
    }

    [Fact]
    public async Task A_failed_persist_keeps_the_written_result_with_the_error_and_is_not_retried()
    {
        // R4-002: 7/9 was verified; the step that stores it failed. The result is not discarded: the name is in RAM and the failure travels with it.
        var device = new FakeNamesDevice { FailPersist = new IOException("STORE no confirmado") };
        var result = await SceneRename.RunAsync(device, 3, 2, 3, _ => Task.FromResult(true));

        Assert.Equal(SceneRenameOutcome.Written, result.Outcome);
        Assert.False(result.Persisted);
        Assert.Equal("Drive", result.Names!.NameOf(2));
        Assert.Equal("STORE no confirmado", result.PersistFailure!.Message);
        Assert.Equal(["read", "set 2=3", "persist 3"], device.Calls); // never repeated
    }

    [Fact]
    public async Task Declining_the_confirmation_writes_nothing()
    {
        var device = new FakeNamesDevice();
        var result = await SceneRename.RunAsync(device, 3, 2, 3, _ => Task.FromResult(false));
        Assert.Equal(SceneRenameOutcome.Declined, result.Outcome);
        Assert.Equal(["read"], device.Calls);
    }

    [Fact]
    public async Task Choosing_the_name_a_scene_already_has_asks_and_writes_nothing()
    {
        var device = new FakeNamesDevice();
        var asked = false;
        var result = await SceneRename.RunAsync(device, 3, 1, 1, _ => { asked = true; return Task.FromResult(true); });
        Assert.Equal(SceneRenameOutcome.Unchanged, result.Outcome);
        Assert.False(asked);
        Assert.Equal(["read"], device.Calls);
    }

    [Fact]
    public async Task Setting_the_letter_alone_names_it_in_the_question()
    {
        var device = new FakeNamesDevice();
        string? question = null;
        var result = await SceneRename.RunAsync(device, 3, 1, 0, text => { question = text; return Task.FromResult(true); });
        Assert.Equal(SceneRenameOutcome.Written, result.Outcome);
        Assert.Equal(["read", "set 1=0", "persist 3"], device.Calls);
        Assert.Contains("la letra", question);
        Assert.Null(result.Names!.NameOf(1));
    }

    [Fact]
    public async Task A_bank_that_is_missing_or_another_slot_refuses_before_asking()
    {
        var none = new FakeNamesDevice { Names = null }; // a firmware without Scene names
        var unsupported = await Assert.ThrowsAsync<NotSupportedException>(() => SceneRename.RunAsync(none, 3, 0, 1, _ => Task.FromResult(true)));
        Assert.Contains("no guarda nombres", unsupported.Message);
        Assert.Equal(["read"], none.Calls);

        var empty = new FakeNamesDevice { Names = new PedalSceneNames(3, 0, new byte[8]) };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SceneRename.RunAsync(empty, 3, 0, 1, _ => Task.FromResult(true)));
        Assert.Contains("no tiene escenas", error.Message);
        Assert.Equal(["read"], empty.Calls);

        var other = new FakeNamesDevice { Names = new PedalSceneNames(7, 8, new byte[8]) };
        var moved = await Assert.ThrowsAsync<InvalidOperationException>(() => SceneRename.RunAsync(other, 3, 0, 1, _ => Task.FromResult(true)));
        Assert.Contains("cambió", moved.Message);
        Assert.Equal(["read"], other.Calls);

        var four = new FakeNamesDevice { Names = new PedalSceneNames(3, 4, new byte[8]) };
        var beyond = await Assert.ThrowsAsync<InvalidOperationException>(() => SceneRename.RunAsync(four, 3, 5, 1, _ => Task.FromResult(true)));
        Assert.Contains("A … D", beyond.Message);
        Assert.Equal(["read"], four.Calls);
    }

    [Fact]
    public async Task An_invalid_name_id_is_refused_without_touching_the_pedal()
    {
        var device = new FakeNamesDevice();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => SceneRename.RunAsync(device, 3, 0, 32, _ => Task.FromResult(true)));
        Assert.Empty(device.Calls);
    }

    [Fact]
    public async Task A_failed_write_surfaces_the_error_and_is_not_retried()
    {
        var device = new FakeNamesDevice { FailSet = new IOException("Scene names changed. Refresh before continuing. No retry sent.") };
        await Assert.ThrowsAsync<IOException>(() => SceneRename.RunAsync(device, 3, 2, 3, _ => Task.FromResult(true)));
        Assert.Equal(["read", "set 2=3"], device.Calls);
    }

    [Fact]
    public void Every_scene_name_text_has_an_english_pair_with_the_same_placeholders()
    {
        var field = typeof(MacText).GetField("CatalogSceneNames", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var catalog = (Dictionary<string, string>)field.GetValue(null)!;
        Assert.NotEmpty(catalog);
        foreach (var (spanish, english) in catalog)
        {
            Assert.False(string.IsNullOrWhiteSpace(english), spanish);
            Assert.Equal(System.Text.RegularExpressions.Regex.Matches(spanish, @"\{\d\}").Select(m => m.Value).Order(), System.Text.RegularExpressions.Regex.Matches(english, @"\{\d\}").Select(m => m.Value).Order());
        }
        MacText.SetLanguage("en", persist: false);
        foreach (var (spanish, english) in catalog) Assert.Equal(english, MacText.T(spanish)); // layered in, no key shadowed by another area
        Assert.Equal("Scene names need Custom firmware 0.8.5.", MacText.T(FirmwareSession.ReasonNoSceneNames));
        Assert.Equal("Letter only", MacText.T("Solo la letra"));
        Assert.Equal("Scene name…", MacText.T("Nombre de escena…"));
    }
}
