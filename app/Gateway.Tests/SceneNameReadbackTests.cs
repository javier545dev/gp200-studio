using System.Buffers.Binary;
using System.Reflection;

namespace Gp200.Replica.Gateway;

/// <summary>
/// research/scene-names-0.8.5.md: the gateway's bank read (<c>UsbScenes.ReadAsync</c> = <c>Mx42PresetTransactions.ExportAsync</c> -> <c>Backup</c> ->
/// <c>WithStoredBase</c>) rebuilt the bundle without its NameIds whenever LIVE differed from the stored preset in the EXP-controlled words or the
/// tempo (always, with the template EXP1 -> VOL), so <c>write_scene</c>'s verification (<c>SameScenes</c> -> <c>SceneBanks.SameNames</c>) failed for a
/// bank the pedal had kept. The gateway fakes sit above that transaction, so this drives the real transformation the read goes through
/// (an internal of Core: reached by reflection, Core grants no InternalsVisibleTo to this assembly) and compares as the verification does.
/// </summary>
public class SceneNameReadbackTests
{
    const int Vol = 10, Slot = 2, Base = 2816, Live = 3480, First = 160, SceneBytes = 664, Order = 77, Keys = 94, Ownership = 138, Bypass = 660;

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

    static T Internal<T>(object target, string name, params object[] args) =>
        (T)target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(target, args)!;

    /// <summary>The stored preset: VOL Volume 100 under EXP1, tempo 120, a valid Custom CHAIN word.</summary>
    static PresetDocument Stored()
    {
        var document = new PresetDocument(Presets.Named("Escenas"));
        document.SetDestination(false, document.Expression[0].Slot, Vol, 0);
        var effect = document.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 100f;
        document.SetEffect(Vol, effect.Enabled, values);
        document.SetGeneral(document.Name, document.Volume, 120);
        new Mx42ChainConfig(0, 11, 11, 0, false, 0).Write(document);
        return document;
    }

    /// <summary>What a just-selected preset shows: the physical EXP position on VOL and the clock tempo.</summary>
    static PresetDocument SelectedLive(PresetDocument stored)
    {
        var live = new PresetDocument(stored.ToBytes());
        var effect = live.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 0.787f;
        live.SetEffect(Vol, effect.Enabled, values);
        live.SetGeneral(live.Name, live.Volume, 97);
        return live;
    }

    /// <summary>A four-Scene snapshot the bundle validation accepts (every region carries the preset's words, keys and masks of its models; LIVE may differ from what was saved).</summary>
    static byte[] Snapshot(PresetDocument live, PresetDocument? saved = null)
    {
        saved ??= live;
        var catalog = CatalogRuntime.Current;
        var p = new byte[4144];
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(0), 0x3153424d);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), 4144);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(16), (uint)live.Index);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(24), 15);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(28), 255);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), (ushort)live.Index);
        live.Chain.CopyTo(p, Order);
        for (int module = 0; module < 11; module++)
        {
            uint code = live.GetEffect(module).Code;
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(Ownership + 2 * module), (ushort)Internal<int>(catalog, "SceneMask", module, code));
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(Keys + 4 * module), Internal<uint>(catalog, "SceneKeyForIdentity", module, code));
        }
        foreach (int region in new[] { Base, Live, First, First + SceneBytes, First + 2 * SceneBytes, First + 3 * SceneBytes })
        {
            uint on = 0;
            var source = region == Live ? live : saved; // LIVE follows the EXP position, BASE and the Scenes are what was saved
            for (int module = 0; module < 11; module++)
            {
                var effect = source.GetEffect(module);
                for (int i = 0; i < 15; i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(region + 60 * module + 4 * i), BitConverter.SingleToUInt32Bits(effect.Parameters[i]));
                if (effect.Enabled) on |= 1u << module;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(region + Bypass), on);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(36), Crc(p));
        return p;
    }

    /// <summary>A valid bundle named "Dry" on Scene A (id 18) for <paramref name="live"/>.</summary>
    static Mx42PresetBundle NamedBundle(PresetDocument live, PresetDocument? saved = null)
    {
        byte[] bytes = live.ToBytes();
        var plain = new Mx42PresetBundle("gp200-mx42-scene-preset/v1", bytes, bytes, Snapshot(live, saved), "");
        return SceneBanks.WithName(plain, 0, 18);
    }

    /// <summary>The transformation the gateway's bank read applies to what the pedal reports.</summary>
    static Mx42PresetBundle ReadPath(Mx42PresetBundle captured, PresetDocument stored) =>
        (Mx42PresetBundle)typeof(Mx42PresetTransactions).GetMethod("WithStoredBase", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [captured, stored])!;

    [Fact]
    public void ANamedBankReadThroughTheExpCorrectionKeepsItsNamesSoTheWriteVerificationPasses()
    {
        var stored = Stored();
        var sent = NamedBundle(stored);
        var captured = NamedBundle(SelectedLive(stored), stored); // the pedal's answer: names kept, LIVE at the EXP position and the clock tempo

        var read = ReadPath(captured, stored);

        Assert.NotSame(captured, read); // the correction rebuilt the bundle (the case that lost the names)
        Assert.Equal([18, 0, 0, 0, 0, 0, 0, 0], SceneBanks.View(read).NameIds);
        Assert.True(SceneBanks.SameNames(SceneBanks.View(sent).NameIds, SceneBanks.View(read).NameIds));
        Assert.True(SceneBanks.SameBank(sent, read));
        Assert.Equal(100f, new PresetDocument(read.LivePreset).GetEffect(Vol).Parameters[0]); // and the stored EXP value is still used
    }

    [Fact]
    public void AnUnnamedBankStillReadsBackWithoutNames()
    {
        var stored = Stored();
        var live = SelectedLive(stored);
        var plain = new Mx42PresetBundle("gp200-mx42-scene-preset/v1", live.ToBytes(), live.ToBytes(), Snapshot(live), "");
        plain = SceneBanks.WithName(SceneBanks.WithName(plain, 0, 18), 0, 0); // back to "no names": v1 again

        var read = ReadPath(plain, stored);

        Assert.Null(SceneBanks.View(read).NameIds);
        Assert.Contains("scene-preset/v1", System.Text.Encoding.UTF8.GetString(SceneBanks.File(read)));
    }
}
