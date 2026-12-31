using System.Buffers.Binary;
using Xunit;
using static Gp200.Replica.FirmwareDetectorTests;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S5): Custom 0.8.5 scene names are detected exactly as upstream SceneLabels.Discover does it
/// (MXE1 7/8 right after the 7/7 universal-scenes probe): a valid "SN01" reply = supported, status 2 with no payload = not
/// supported (0.8.4), anything else = unknown. Simulated replies only; nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneNamesDetectionTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-names-" + Guid.NewGuid().ToString("N"));
    public SceneNamesDetectionTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>Standard CRC-32 (the one upstream Crc32.Compute implements): the 7/8 reply carries it as its revision.</summary>
    static uint Crc(byte[] bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((0u - (crc & 1)) & 0xedb88320u);
        }
        return ~crc;
    }

    /// <summary>A 7/8 reply as Custom 0.8.5 answers it: "SN01", slot, generation, Scene count, eight name IDs.</summary>
    internal static MxeReply NamesReply(int slot = 3, uint generation = 9, int count = 8, byte[]? ids = null, bool badCrc = false)
    {
        var p = new byte[24];
        "SN01"u8.CopyTo(p);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(4), slot);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), generation);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(12), count);
        (ids ?? new byte[8]).CopyTo(p, 16);
        return new MxeReply(0, 0, 0, p, Revision: badCrc ? 1u : Crc(p));
    }

    static FakeProbe Pedal(Func<MxeReply>? names, Func<MxeReply>? scenes = null)
    {
        var probe = new FakeProbe { EqModels = 7 }.On(0, 0, () => Hello()).On(7, 7, scenes ?? EightScenes).On(6, 9, FxLabProfile);
        return names is null ? probe : probe.On(7, 8, names);
    }

    [Fact]
    public async Task A_pedal_that_answers_7_8_with_scene_names_is_detected_as_0_8_5()
    {
        var probe = Pedal(() => NamesReply(ids: [0, 2, 0, 0, 0, 0, 0, 0]));
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.True(found.IsCustom);
        Assert.Equal(true, found.SceneNames);
        Assert.True(found.SupportsSceneNames);
        Assert.Equal(8, found.Scenes);
        // The names query follows the universal-scenes probe, like upstream Mx42Integration.Probe does it.
        Assert.Equal([(0, 0), (7, 7), (7, 8), (6, 9)], probe.Sent.Select(s => ((int)s.Service, (int)s.Op)));
    }

    [Fact]
    public async Task A_pedal_that_refuses_7_8_with_status_2_is_0_8_4_and_everything_else_stays_as_it_was()
    {
        var probe = Pedal(() => new MxeReply(2, 0, 0, []));
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.True(found.IsCustom);
        Assert.Equal(false, found.SceneNames);
        Assert.False(found.SupportsSceneNames);
        Assert.Equal(8, found.Scenes);
        Assert.True(found.FxLab);
        Assert.Equal(7, found.EqModels);
        Assert.Equal(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission, found.Flags);
    }

    [Fact]
    public async Task A_silent_or_invalid_7_8_reply_is_unknown_never_supported()
    {
        var silent = await new FirmwareDetector(Pedal(null)).DetectAsync();
        Assert.Null(silent.SceneNames);
        Assert.False(silent.SupportsSceneNames);
        Assert.Equal(8, silent.Scenes);

        var badCrc = await new FirmwareDetector(Pedal(() => NamesReply(badCrc: true))).DetectAsync();
        Assert.Null(badCrc.SceneNames);
        var badId = await new FirmwareDetector(Pedal(() => NamesReply(ids: [0, 99, 0, 0, 0, 0, 0, 0]))).DetectAsync();
        Assert.Null(badId.SceneNames);
        var badCount = await new FirmwareDetector(Pedal(() => NamesReply(count: 5))).DetectAsync();
        Assert.Null(badCount.SceneNames);
        Assert.True(badCount.IsCustom);
    }

    [Fact]
    public async Task Scene_names_are_only_asked_after_the_universal_probe_matched()
    {
        var probe = new FakeProbe().On(0, 0, () => Hello()).On(7, 7, () => new MxeReply(8, 0, 0, [])).On(7, 8, () => NamesReply()).On(6, 9, FxLabProfile);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(4, found.Scenes);
        Assert.Null(found.SceneNames);
        Assert.DoesNotContain((byte)8, probe.Sent.Where(s => s.Service == 7).Select(s => s.Op));
    }

    static (FirmwareSession Session, FirmwareSessionTests.FakeEnvironment Env) Session(string folder, DetectedFirmware detected)
    {
        var env = new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = true };
        var session = new FirmwareSession(env, new DeviceProfileStore(Path.Combine(folder, "device-profile.json")));
        session.Apply(detected);
        return (session, env);
    }

    const uint Flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission;

    [Fact]
    public void The_scene_names_gate_follows_the_detection()
    {
        var (on, _) = Session(folder, DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: true));
        Assert.True(on.SceneNames.Enabled);

        var (old, _) = Session(folder, DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: false));
        Assert.False(old.SceneNames.Enabled);
        Assert.Equal("Los nombres de escena necesitan el firmware Custom 0.8.5.", old.SceneNames.Reason);
        Assert.True(old.Scenes.Enabled); // 0.8.4 keeps its scenes

        var (unknown, _) = Session(folder, DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4]));
        Assert.False(unknown.SceneNames.Enabled);

        var (none, _) = Session(folder, DetectedFirmware.NotDetected("x", []));
        Assert.False(none.SceneNames.Enabled);
        Assert.Equal(FirmwareSession.ReasonNotDetected, none.SceneNames.Reason);
    }

    [Fact]
    public void The_connection_summary_mentions_scene_names_only_on_0_8_5()
    {
        var withNames = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [], sceneNames: true);
        var without = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [], sceneNames: false);
        Assert.Equal("8 escenas · nombres de escena · FX Lab · EQ 7 modelos", FirmwareSession.Summary(withNames));
        Assert.Equal("8 escenas · FX Lab · EQ 7 modelos", FirmwareSession.Summary(without));
    }
}
