using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T2, S1: the one edit the leveler makes (the preset's own volume), on a stored preset and inside a preset + Scene bank bundle, and the meter's summary.</summary>
public sealed class LevelerEditTests
{
    [Fact]
    public void Only_the_volume_of_the_preset_changes()
    {
        byte[] stored = LevelFixtures.Preset("Chocolate", 70);

        var edited = LevelEdit.WithLevel(stored, 64);

        var before = new PresetDocument(stored);
        Assert.Equal(64, edited.Volume);
        Assert.Equal(before.Name, edited.Name);
        Assert.Equal(before.Tempo, edited.Tempo);
        Assert.Equal(before.Pan, edited.Pan);
        Assert.Equal(before.PatchStyle, edited.PatchStyle);
        Assert.Equal(before.Chain, edited.Chain);
        Assert.Equal(64, LevelEdit.LevelOf(edited.ToBytes()));
        // Two bytes of the volume word and the four of the checksum, nothing else.
        byte[] after = edited.ToBytes();
        Assert.Equal(stored.Length, after.Length);
        Assert.InRange(Enumerable.Range(0, stored.Length).Count(i => stored[i] != after[i]), 1, 6);
        Assert.True(SongReadback.SameContent(edited, new PresetDocument(after), Catalog.Configured(new AppPreferences { DeviceProfile = "MX42" })));
    }

    [Fact]
    public void A_level_outside_0_to_100_or_a_name_the_setter_refuses_is_not_written()
    {
        byte[] stored = LevelFixtures.Preset("Chocolate", 70);

        Assert.Throws<ArgumentException>(() => LevelEdit.WithLevel(stored, 101));
        Assert.Throws<ArgumentException>(() => LevelEdit.WithLevel(stored, -1));
        Assert.Throws<ArgumentException>(() => LevelEdit.WithLevel(LevelFixtures.UnnamablePreset(), 40));
    }

    [Fact]
    public void In_a_bundle_with_Scenes_only_the_volume_of_LIVE_and_BASE_changes()
    {
        var device = new FakeSongDevice([]);
        byte[] stored = LevelFixtures.Preset("Chocolate", 70);
        device.Slots[5] = stored;
        var legacy = device.ReadBankAsync(5).Result;
        var (withScenes, _, _) = SceneBanks.FirstBank(legacy, new PresetDocument(stored));
        Assert.True(new Mx42SceneSnapshot(withScenes.Snapshot).HasScenes);

        var edited = LevelEdit.WithLevel(withScenes, 40);

        Assert.Equal(40, new PresetDocument(edited.LivePreset).Volume);
        Assert.Equal(40, new PresetDocument(edited.BasePreset).Volume);
        Assert.Equal(70, new PresetDocument(withScenes.LivePreset).Volume); // the source is untouched
        Assert.Equal(withScenes.Snapshot, edited.Snapshot);                 // every Scene keeps its words and switches
        Assert.Equal(withScenes.NameIds, edited.NameIds);
        Assert.True(SceneBanks.SameBank(withScenes, edited));
    }

    [Fact]
    public void In_a_bundle_without_Scenes_the_volume_changes_too()
    {
        var device = new FakeSongDevice([]);
        device.Slots[5] = LevelFixtures.Preset("Chocolate", 70);
        var legacy = device.ReadBankAsync(5).Result;

        var edited = LevelEdit.WithLevel(legacy, 55);

        Assert.Equal(55, new PresetDocument(edited.LivePreset).Volume);
        Assert.False(new Mx42SceneSnapshot(edited.Snapshot).HasScenes);
    }

    [Fact]
    public void The_meter_reports_the_loud_part_of_a_take_as_a_peak_and_ignores_silence()
    {
        double[] take = [.. Enumerable.Repeat(-60.0, 20), -20, -18, -16, -15, -14, -13, -12, -11, -10, -9];

        var measure = UsbLevelMeter.Summarize(take);

        Assert.Null(measure.Problem);
        Assert.Equal(-10, measure.Db); // the 90th percentile of the ten blocks above the floor
    }

    [Fact]
    public void A_take_without_played_signal_reports_why()
    {
        MacText.SetLanguage("es", persist: false);

        var silent = UsbLevelMeter.Summarize([.. Enumerable.Repeat(-60.0, 80)]);
        var click = UsbLevelMeter.Summarize([-60, -60, -12, -60]);

        Assert.Null(silent.Db);
        Assert.Equal("No se oyó señal: toca la guitarra mientras se mide.", silent.Problem);
        Assert.Null(click.Db);
    }

    [Fact]
    public void A_custom_pedal_without_the_scene_keeping_write_is_refused_before_anything_is_sent()
    {
        // Review R1-001: on the MX42 catalog a plain ReplaceManyAsync clears the slot's Scene bank, so the leveler never falls back to it there.
        string? refusal = UsbLevelDevice.Refusal(isMx42: true, scenesAvailable: false, songRefusal: null);
        Assert.NotNull(refusal);
        // The app language is a process-wide setting other test classes switch in parallel: accept either translation.
        Assert.True(refusal!.EndsWith("No se escribió nada.") || refusal.EndsWith("Nothing was written."), refusal);
        Assert.Null(UsbLevelDevice.Refusal(isMx42: true, scenesAvailable: true, songRefusal: null));
        Assert.Null(UsbLevelDevice.Refusal(isMx42: false, scenesAvailable: false, songRefusal: null)); // stock: the plain write keeps everything
        Assert.Equal("x", UsbLevelDevice.Refusal(isMx42: true, scenesAvailable: false, songRefusal: "x"));
    }
}
