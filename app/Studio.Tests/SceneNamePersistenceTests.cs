using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T4 follow-ups (L13, L15): the production persisting step (select the preset, STORE it with the Scene names,
/// select back) over a fake device: the sequence, the refusals that send nothing, the failure reporting (R4-001), the re-check before the
/// select (R1-001) and what the window shows when the step fails after 7/9 succeeded (R4-002). Nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneNamePersistenceTests : IDisposable
{
    readonly string original = UiText.Language;
    public SceneNamePersistenceTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    /// <summary>A preset of slot <paramref name="slot"/>; <paramref name="volume"/> tells a live copy with edits from the stored one.</summary>
    internal static PresetInfo Doc(int slot, string name, int? volume = null)
    {
        var document = new PresetDocument(SyncSupport.Template());
        document.SetGeneral(name, volume ?? document.Volume, document.Tempo);
        return new(slot, name, document);
    }

    const int Home = 0;   // 01-A, the preset the user was on
    const int Target = 5; // 02-B, the preset the name belongs to
    static readonly byte[] Ids = [0, 1, 0, 0, 0, 0, 0, 0];

    sealed class FakeDevice : IScenePersistenceDevice
    {
        public List<string> Calls { get; } = [];
        /// <summary>What each ActiveAsync returns in turn (the last one repeats).</summary>
        public List<PresetInfo> ActiveReads { get; } = [Doc(Home, "Home")];
        public Dictionary<int, PresetInfo> Stored { get; } = new()
        {
            [Home] = Doc(Home, "Home"),
            [Target] = Doc(Target, "75 Chocolate"),
        };
        public PresetInfo? Live { get; set; }
        public byte[] NamesNow { get; set; } = [0, 0, 0, 0, 0, 0, 0, 0];
        public int NamesCount { get; set; } = 8;
        public int NamesSlot { get; set; } = Target;
        public Exception? FailSave { get; set; }
        public Exception? FailBack { get; set; }
        /// <summary>The pedal answers the names it had before the STORE (they were not kept).</summary>
        public bool DropNamesOnSave { get; set; }
        /// <summary>The STORE answers but writes nothing the pedal keeps: the names stay in RAM until the preset is loaded again.</summary>
        public bool StoreKeepsOnlyRam { get; set; }
        public bool NamesSupported { get; set; } = true;
        int activeReads;
        byte[] namesBeforeSave = [];
        byte[] persisted = [0, 0, 0, 0, 0, 0, 0, 0];

        public bool Equivalent(PresetDocument a, PresetDocument b) => a.ToBytes().SequenceEqual(b.ToBytes());
        public PresetDocument? StageForStore(PresetDocument live, PresetDocument stored) => null;

        public Task<PresetInfo> ActiveAsync()
        {
            Calls.Add("active");
            return Task.FromResult(ActiveReads[Math.Min(activeReads++, ActiveReads.Count - 1)]);
        }

        public Task<PresetInfo> ReadAsync(int slot) { Calls.Add($"read {slot}"); return Task.FromResult(Stored[slot]); }

        public Task<PresetInfo> SelectAsync(int slot)
        {
            Calls.Add($"select {slot}");
            if (slot == Home && FailBack is not null) throw FailBack;
            if (slot == NamesSlot) NamesNow = (byte[])persisted.Clone(); // loading the preset returns what the pedal keeps, not its RAM
            return Task.FromResult(Stored.TryGetValue(slot, out var info) ? info : Doc(slot, "Other"));
        }

        public Task<PresetInfo> LiveBaselineAsync() { Calls.Add("live"); return Task.FromResult(Live ?? Stored[Target]); }
        public Task ApplyLiveAsync(PresetDocument staged) { Calls.Add("apply"); return Task.CompletedTask; }

        public Task<PedalSceneNames> ReadNamesAsync()
        {
            Calls.Add("names");
            return Task.FromResult(new PedalSceneNames(NamesSlot, NamesCount, (byte[])NamesNow.Clone()));
        }

        public Task SetNamesAsync(PedalSceneNames names, byte[] ids)
        {
            Calls.Add("set");
            namesBeforeSave = NamesNow;
            NamesNow = (byte[])ids.Clone();
            return Task.CompletedTask;
        }

        public Task SaveActiveAsync(int slot)
        {
            Calls.Add($"save {slot}");
            if (FailSave is not null) throw FailSave;
            if (DropNamesOnSave) NamesNow = namesBeforeSave;
            if (!StoreKeepsOnlyRam) persisted = (byte[])NamesNow.Clone();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task When_another_preset_is_active_it_selects_the_target_stores_and_selects_back()
    {
        var device = new FakeDevice();
        await SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true);

        Assert.Equal(["active", $"read {Home}", "active", $"select {Target}", "live", $"read {Target}", "names", "set", $"save {Target}", "select 0", $"select {Target}", "names", $"select {Home}"], device.Calls);
    }

    [Fact]
    public async Task When_the_preset_is_already_active_nothing_is_selected()
    {
        var device = new FakeDevice();
        device.ActiveReads[0] = Doc(Target, "75 Chocolate");
        await SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true);

        Assert.Equal(["active", "live", $"read {Target}", "names", "set", $"save {Target}", "select 0", $"select {Target}", "names"], device.Calls);
    }

    [Fact]
    public async Task A_failed_STORE_selects_back_and_reports_the_STORE_error_without_repeating_it()
    {
        var device = new FakeDevice { FailSave = new IOException("STORE no confirmado") };
        var error = await Assert.ThrowsAsync<IOException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Equal("STORE no confirmado", error.Message); // the selection went back: the pedal is where the user left it
        Assert.Single(device.Calls, c => c.StartsWith("save"));
        Assert.Equal($"select {Home}", device.Calls[^1]);
    }

    [Fact]
    public async Task A_failed_STORE_and_a_failed_select_back_report_the_STORE_error_and_the_preset_the_pedal_is_left_on()
    {
        var device = new FakeDevice { FailSave = new IOException("STORE no confirmado"), FailBack = new TimeoutException("sin respuesta") };
        var error = await Assert.ThrowsAsync<SceneNamePersistence.LeftOnAnotherPresetException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.IsType<IOException>(error.InnerException);
        Assert.Equal("STORE no confirmado", error.InnerException!.Message); // the STORE is the primary cause
        Assert.StartsWith("STORE no confirmado", error.Message);
        Assert.Contains("La pedalera quedó en 02-B «75 Chocolate»: vuelve a tu preset a mano.", error.Message);
        Assert.Single(device.Calls, c => c.StartsWith("save"));
    }

    [Fact]
    public async Task A_failed_select_back_after_a_good_STORE_also_says_where_the_pedal_is()
    {
        var device = new FakeDevice { FailBack = new TimeoutException("sin respuesta") };
        var error = await Assert.ThrowsAsync<SceneNamePersistence.LeftOnAnotherPresetException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.IsType<TimeoutException>(error.InnerException);
        Assert.Contains("sin respuesta", error.Message);
        Assert.Contains("02-B «75 Chocolate»", error.Message);
    }

    [Fact]
    public async Task Unsaved_edits_on_the_active_preset_are_refused_before_anything_is_selected()
    {
        var device = new FakeDevice();
        device.ActiveReads[0] = Doc(Home, "Home", volume: 37); // the stored Home has the template volume
        var error = await Assert.ThrowsAsync<SceneNamePersistence.UnsavedEditsException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Contains("01-A", error.Message);
        Assert.Equal(["active", $"read {Home}"], device.Calls);
    }

    [Fact]
    public async Task The_active_preset_is_read_again_right_before_the_select_and_a_change_refuses_with_nothing_sent()
    {
        // R1-001: the user pressed a footswitch (another preset) between the unsaved-edits check and the select.
        var device = new FakeDevice();
        device.ActiveReads.Add(Doc(9, "Otro"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Contains("El preset activo cambió", error.Message);
        Assert.Equal(["active", $"read {Home}", "active"], device.Calls);
    }

    [Fact]
    public async Task An_edit_made_after_the_first_check_refuses_before_the_select()
    {
        var device = new FakeDevice();
        device.ActiveReads.Add(Doc(Home, "Home", volume: 37)); // the same preset, now dirty
        await Assert.ThrowsAsync<SceneNamePersistence.UnsavedEditsException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Equal(["active", $"read {Home}", "active"], device.Calls);
    }

    [Fact]
    public async Task Without_permission_to_select_another_preset_nothing_is_sent()
    {
        var device = new FakeDevice();
        await Assert.ThrowsAsync<InvalidOperationException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: false));
        Assert.Equal(["active"], device.Calls);
    }

    [Fact]
    public async Task Names_that_were_not_kept_after_the_STORE_fail_with_an_IOException_and_the_STORE_is_not_repeated()
    {
        var device = new FakeDevice { DropNamesOnSave = true };
        var error = await Assert.ThrowsAsync<IOException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Contains("Los nombres no se conservaron", error.Message);
        Assert.Single(device.Calls, c => c.StartsWith("save"));
        Assert.Equal($"select {Home}", device.Calls[^1]); // still goes back
    }

    [Fact]
    public async Task Names_only_in_RAM_after_the_STORE_are_caught_by_the_reload_before_the_read()
    {
        // Without the reload the 7/8 right after STORE is answered from RAM and would pass: the reload makes the pedal answer from what it keeps.
        var device = new FakeDevice { StoreKeepsOnlyRam = true };
        var error = await Assert.ThrowsAsync<IOException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.Contains("Los nombres no se conservaron", error.Message);
        Assert.Single(device.Calls, c => c.StartsWith("save"));
        Assert.Equal($"select {Home}", device.Calls[^1]);
    }

    [Fact]
    public async Task The_reload_goes_through_another_slot_and_back_before_the_final_names_read()
    {
        var device = new FakeDevice();
        device.ActiveReads[0] = Doc(0, "Zero");
        device.Stored[0] = Doc(0, "Zero");
        device.Live = Doc(0, "Zero");
        device.NamesSlot = 0;
        await SceneNamePersistence.PersistAsync(device, 0, Ids, selectSlot: true);

        Assert.Equal(["save 0", "select 1", "select 0", "names"], device.Calls.SkipWhile(c => c != "save 0").ToArray());
    }

    [Fact]
    public async Task Live_edits_on_the_target_are_refused_before_the_names_and_the_STORE()
    {
        var device = new FakeDevice { Live = Doc(Target, "75 Chocolate", volume: 37) };
        device.ActiveReads[0] = Doc(Target, "75 Chocolate");
        await Assert.ThrowsAsync<SceneNamePersistence.UnsavedEditsException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));

        Assert.DoesNotContain(device.Calls, c => c.StartsWith("save") || c == "set");
    }

    [Fact]
    public async Task A_bank_without_scenes_fails_before_any_name_is_written()
    {
        var device = new FakeDevice { NamesCount = 0 };
        await Assert.ThrowsAsync<IOException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));
        Assert.DoesNotContain(device.Calls, c => c.StartsWith("save") || c == "set");
        Assert.Equal($"select {Home}", device.Calls[^1]);
    }

    [Fact]
    public async Task Without_scene_name_support_the_step_refuses_before_anything_is_written()
    {
        var device = new FakeDevice { NamesSupported = false };
        device.ActiveReads[0] = Doc(Target, "75 Chocolate");
        await Assert.ThrowsAsync<NotSupportedException>(() => SceneNamePersistence.PersistAsync(device, Target, Ids, selectSlot: true));
        Assert.Equal(["active"], device.Calls);
    }

    [Fact]
    public async Task RequirePersistable_refuses_unsaved_edits_and_passes_a_clean_preset()
    {
        var clean = new FakeDevice();
        await SceneNamePersistence.RequirePersistableAsync(clean, Target);
        Assert.Equal(["active", $"read {Home}"], clean.Calls);

        var dirty = new FakeDevice();
        dirty.ActiveReads[0] = Doc(Home, "Home", volume: 37);
        var away = await Assert.ThrowsAsync<SceneNamePersistence.UnsavedEditsException>(() => SceneNamePersistence.RequirePersistableAsync(dirty, Target));
        Assert.Contains("01-A", away.Message);
        var here = await Assert.ThrowsAsync<SceneNamePersistence.UnsavedEditsException>(() => SceneNamePersistence.RequirePersistableAsync(dirty, Home));
        Assert.Contains("no se guardan con el nombre", here.Message);
    }

    // R4-002: 7/9 was verified but the persisting step failed. The written name must stay on screen, and the preset counts as changed.

    static (EditorWindow Window, LibraryEntry Entry) OpenWindow()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.SceneToolbar.Session(custom: true, ready: true, slot: 3);
        window.SceneToolbar.Confirm(5);
        var bytes = SyncSupport.Template();
        var entry = new LibraryEntry { Path = "memory", Original = bytes, Document = new PresetDocument(bytes), DeviceSlot = 3 };
        return (window, entry);
    }

    static SceneRenameResult Written(bool persisted, Exception? failure = null) =>
        new(SceneRenameOutcome.Written, new PedalSceneNames(3, 8, [0, 0, 3, 0, 0, 0, 0, 0]), persisted, failure);

    [AvaloniaFact]
    public void A_failed_persist_keeps_the_written_name_on_the_toolbar_and_marks_the_preset_unsaved()
    {
        var (window, entry) = OpenWindow();
        window.ApplySceneRenameResultForTest(entry, Written(false, new IOException("STORE no confirmado")));

        Assert.Equal("Drive", window.SceneToolbar.PedalNames![2]);
        Assert.True(entry.ScenesDirty);
        var text = window.SceneRenameStatusForTest;
        Assert.Contains("STORE no confirmado", text);
        Assert.Contains("memoria", text);
        Assert.Contains("Guarda el preset", text);
    }

    [AvaloniaFact]
    public void A_persisted_name_leaves_nothing_to_save_and_says_so()
    {
        var (window, entry) = OpenWindow();
        window.ApplySceneRenameResultForTest(entry, Written(true));

        Assert.Equal("Drive", window.SceneToolbar.PedalNames![2]);
        Assert.False(entry.ScenesDirty);
        Assert.Contains("guardado en el preset", window.SceneRenameStatusForTest);
    }

    [AvaloniaFact]
    public void Unsaved_edits_keep_the_plain_RAM_message_without_an_error()
    {
        var (window, entry) = OpenWindow();
        window.ApplySceneRenameResultForTest(entry, Written(false));

        Assert.True(entry.ScenesDirty);
        Assert.Equal("Nombre verificado en la memoria de la GP-200. Guarda el preset para conservarlo.", window.SceneRenameStatusForTest);
    }
}
