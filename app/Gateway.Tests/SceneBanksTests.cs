using System.Buffers.Binary;

namespace Gp200.Replica.Gateway;

/// <summary>
/// S10 helpers (Studio/Device/SceneBanks) over a real four-Scene snapshot built byte by byte (protocol layout: header,
/// ownership masks at 138, Scenes A-D from 160 every 664 bytes, BASE at 2816, LIVE at 3480, bypass at +660, order at 77).
/// </summary>
public class SceneBanksTests
{
    const int Slot = 2, Dly = 8, Mix = 0, SceneA = 160, SceneBytes = 664, Base = 2816, Live = 3480, Order = 77, Bypass = 660;

    static uint Crc(byte[] p)
    {
        uint c = uint.MaxValue;
        for (int i = 0; i < p.Length; i++)
        {
            c ^= i is >= 36 and < 40 ? (byte)0 : p[i];
            for (int b = 0; b < 8; b++) c = (c >> 1) ^ ((0u - (c & 1)) & 0xedb88320);
        }
        return ~c;
    }

    static void Put(byte[] p, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(at), value);
    static void PutFloat(byte[] p, int at, float value) => Put(p, at, BitConverter.SingleToUInt32Bits(value));

    internal static (Mx42PresetBundle Bundle, byte[] Preset) Bank()
    {
        byte[] preset = Presets.Named("Escenas");
        var p = new byte[4144];
        Put(p, 0, 0x3153424d); Put(p, 4, 1); Put(p, 8, 4144); Put(p, 16, Slot); Put(p, 20, 0); Put(p, 24, 15); Put(p, 28, 255); Put(p, 32, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), Slot);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(138 + 2 * Dly), 1 << Mix);
        new PresetDocument(preset).Chain.CopyTo(p, Order);
        for (int scene = 0; scene < 4; scene++) PutFloat(p, SceneA + scene * SceneBytes + 60 * Dly + 4 * Mix, 60 + scene);
        PutFloat(p, Base + 60 * Dly + 4 * Mix, 20);
        PutFloat(p, Live + 60 * Dly + 4 * Mix, 20);
        Put(p, 36, Crc(p));
        return (new Mx42PresetBundle("gp200-mx42-scene-preset/v1", preset, preset, p, ""), preset);
    }

    [Fact]
    public void ViewReadsOwnershipBaseAndScenes()
    {
        var view = SceneBanks.View(Bank().Bundle);
        Assert.True(view.HasScenes);
        Assert.Equal(4, view.Count);
        Assert.Equal(255, view.Active);
        Assert.True(view.Owns(Dly, Mix));
        Assert.False(view.Owns(Dly, 1));
        Assert.Equal(20f, view.Base![Dly].Values[Mix]);
        Assert.Equal([60f, 61f, 62f, 63f], view.Scenes.Select(s => s[Dly].Values[Mix]));
    }

    [Fact]
    public void WithSceneChangesOnlyThatSceneAndKeepsTheFileValid()
    {
        var (bundle, _) = Bank();
        var edited = SceneBanks.WithScene(bundle, 1, [(Dly, Mix, 55f)], [(Dly, true)]);
        var view = SceneBanks.View(SceneBanks.Parse(SceneBanks.File(edited)));
        Assert.Equal(55f, view.Scenes[1][Dly].Values[Mix]);
        Assert.True(view.Scenes[1][Dly].Enabled);
        Assert.False(view.Scenes[0][Dly].Enabled);
        Assert.Equal(60f, view.Scenes[0][Dly].Values[Mix]);
        Assert.Equal(20f, view.Base![Dly].Values[Mix]);
        Assert.False(SceneBanks.SameBank(bundle, edited));
        Assert.True(SceneBanks.SameBank(bundle, SceneBanks.Parse(SceneBanks.File(bundle))));
        Assert.Throws<InvalidOperationException>(() => SceneBanks.WithScene(bundle, 0, [(Dly, 1, 5f)], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => SceneBanks.WithScene(bundle, 4, [], []));
    }

    [Fact]
    public void RebaseKeepsTheScenesAndMakesBaseTheStoredPreset()
    {
        var (bundle, preset) = Bank();
        var stored = new PresetDocument(preset);
        var dly = stored.GetEffect(Dly);
        dly.Parameters[Mix] = 30;
        stored.SetEffect(Dly, true, dly.Parameters);
        stored.SetChain([8, 0, 1, 2, 3, 4, 5, 6, 7, 9, 10]);

        var rebased = SceneBanks.Rebase(bundle, stored);

        var view = SceneBanks.View(rebased);
        Assert.Equal(30f, view.Base![Dly].Values[Mix]);
        Assert.True(view.Base[Dly].Enabled);
        Assert.Equal([60f, 61f, 62f, 63f], view.Scenes.Select(s => s[Dly].Values[Mix]));
        Assert.Equal(255, view.Active);
        Assert.Equal(stored.Chain, rebased.Snapshot.AsSpan(Order, 11).ToArray());
        Assert.Equal(30f, new PresetDocument(rebased.BasePreset).GetEffect(Dly).Parameters[Mix]);
        Assert.Equal(30f, BitConverter.UInt32BitsToSingle(BinaryPrimitives.ReadUInt32LittleEndian(rebased.Snapshot.AsSpan(Live + 60 * Dly + 4 * Mix))));
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(rebased.Snapshot.AsSpan(Base + Bypass)) & (1u << Dly));
    }

    /// <summary>The snapshot a preset without Scenes reports: four empty Scene slots, BASE present, ownership masks set.</summary>
    static (Mx42PresetBundle Bundle, byte[] Preset) NoScenes(float live = 20)
    {
        byte[] preset = Presets.Named("Escenas");
        var p = new byte[4144];
        Put(p, 0, 0x3153424d); Put(p, 4, 1); Put(p, 8, 4144); Put(p, 16, Slot); Put(p, 20, 3); Put(p, 24, 0); Put(p, 28, 255); Put(p, 32, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), Slot);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(138 + 2 * Dly), 1 << Mix);
        new PresetDocument(preset).Chain.CopyTo(p, Order);
        PutFloat(p, Base + 60 * Dly + 4 * Mix, 20);
        PutFloat(p, Live + 60 * Dly + 4 * Mix, live);
        Put(p, 36, Crc(p));
        return (new Mx42PresetBundle("gp200-mx42-scene-preset/v1", preset, preset, p, ""), preset);
    }

    [Fact]
    public void FirstBankCopiesTheStoredPresetIntoEveryOneOfTheEightScenes()
    {
        var (bundle, preset) = NoScenes();

        var (first, bytes, limit) = SceneBanks.FirstBank(bundle, new PresetDocument(preset));

        var view = SceneBanks.View(SceneBanks.Parse(SceneBanks.File(first)));
        Assert.True(view.HasScenes);
        Assert.Equal(8, view.Count);
        Assert.Equal(255, view.Active);
        Assert.True(view.Owns(Dly, Mix));
        Assert.False(view.Owns(Dly, 1));
        for (int scene = 0; scene < 8; scene++)
            for (int module = 0; module < 11; module++)
            {
                Assert.Equal(view.Base![module].Enabled, view.Scenes[scene][module].Enabled);
                Assert.Equal(view.Base[module].Values, view.Scenes[scene][module].Values);
            }
        Assert.Equal(20f, view.Scenes[7][Dly].Values[Mix]);
        Assert.Equal(6800, first.Snapshot.Length);
        Assert.Equal(preset, first.BasePreset);
        Assert.Equal(preset, first.LivePreset);
        Assert.Equal(380, limit);
        Assert.InRange(bytes, 1, limit);
    }

    [Fact]
    public void FirstBankIgnoresAnExpPositionInLive()
    {
        // The pedal reports LIVE with the physical EXP position (EXP1 -> VOL, 5570107); Scenes must carry the stored value.
        var (bundle, preset) = NoScenes(live: 55);

        var (first, _, _) = SceneBanks.FirstBank(bundle, new PresetDocument(preset));

        var view = SceneBanks.View(first);
        Assert.All(view.Scenes, scene => Assert.Equal(20f, scene[Dly].Values[Mix]));
        Assert.Equal(20f, view.Base![Dly].Values[Mix]);
    }

    [Fact]
    public void FirstBankRefusesABankThatAlreadyHasScenes()
    {
        var (bundle, preset) = Bank();
        Assert.Throws<IOException>(() => SceneBanks.FirstBank(bundle, new PresetDocument(preset)));
    }

    [Fact]
    public void WithoutScenesDropsTheScenesKeepsBaseAndLetsAFreshFirstBankBeBuilt()
    {
        var (bundle, preset) = Bank();
        Assert.True(SceneBanks.View(bundle).HasScenes);

        var bare = SceneBanks.WithoutScenes(bundle);

        var view = SceneBanks.View(bare);
        Assert.False(view.HasScenes);
        Assert.True(view.HasBase);
        Assert.Equal(20f, view.Base![Dly].Values[Mix]);
        Assert.True(view.Owns(Dly, Mix));
        // load_song replaces a preset that had Scenes: the first bank is built from the stripped one.
        var (first, bytes, limit) = SceneBanks.FirstBank(bare, new PresetDocument(preset));
        Assert.Equal(8, SceneBanks.View(first).Count);
        Assert.Equal((bytes, limit), SceneBanks.Size(first));
        var filled = SceneBanks.WithScene(first, 0, [(Dly, Mix, 8.5f)], [(Dly, false)]);
        Assert.Equal(8.5f, SceneBanks.View(filled).Scenes[0][Dly].Values[Mix]);
        var (filledBytes, filledLimit) = SceneBanks.Size(filled);
        Assert.InRange(filledBytes, bytes, filledLimit);
    }

    [Fact]
    public void WithoutScenesLeavesABankThatHasNoneAsItIs()
    {
        var (bundle, _) = NoScenes();
        Assert.Same(bundle, SceneBanks.WithoutScenes(bundle));
    }
}
