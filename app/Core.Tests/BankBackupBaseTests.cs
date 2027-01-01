using System.Buffers.Binary;
using Gp200.Replica;
using Xunit;

namespace Gp200.Replica.Tests;

/// <summary>
/// Bank operations capture each slot by selecting it and reading LIVE, where the pedal has already applied the
/// physical EXP position (and clock tempo). A slot without a saved Scene BASE derived its BASE from that LIVE, so
/// swap_presets 04-B/04-C stored VOL Volume 0.787 (the pedal position) instead of 100 (journal 000031). The backup
/// must take EXP-controlled words and tempo from the stored preset.
/// </summary>
public class BankBackupBaseTests
{
    const int Vol = 10;

    static PresetDocument Stored()
    {
        var document = new PresetDocument(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst")));
        if (!document.Expression.Any(a => a.Module == Vol && a.Parameter == 0))
            document.SetDestination(false, document.Expression[0].Slot, Vol, 0);
        var effect = document.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 100f;
        document.SetEffect(Vol, effect.Enabled, values);
        document.SetPatchTempo(120);
        return document;
    }

    static PresetDocument SelectedLive(PresetDocument stored)
    {
        var live = new PresetDocument(stored.ToBytes());
        var effect = live.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 0.787f;
        live.SetEffect(Vol, effect.Enabled, values);
        live.SetPatchTempo(97);
        return live;
    }

    [Fact]
    public void TakesTheExpControlledVolumeAndTempoFromTheStoredPreset()
    {
        var stored = Stored();
        var result = Mx42PresetTransactions.WithStoredExp(SelectedLive(stored), stored);

        Assert.Equal(100f, result.GetEffect(Vol).Parameters[0]);
        Assert.Equal((ushort)120, result.Tempo);
        Assert.True(Mx42PresetBundle.SameWords(stored, result));
    }

    [Fact]
    public void KeepsLiveWordsThatNoExpressionControls()
    {
        var stored = Stored();
        var live = SelectedLive(stored);
        var dst = live.GetEffect(2);
        var edited = (float[])dst.Parameters.Clone();
        edited[0] = dst.Parameters[0] == 42f ? 43f : 42f;
        live.SetEffect(2, dst.Enabled, edited);

        var result = Mx42PresetTransactions.WithStoredExp(live, stored);

        Assert.Equal(edited[0], result.GetEffect(2).Parameters[0]);
        Assert.Equal(100f, result.GetEffect(Vol).Parameters[0]);
    }

    [Fact]
    public void LeavesAMatchingLiveUnchanged()
    {
        var stored = Stored();
        var result = Mx42PresetTransactions.WithStoredExp(new PresetDocument(stored.ToBytes()), stored);
        Assert.Equal(stored.ToBytes(), result.ToBytes());
    }
    // ---- Scene names (Custom 0.8.5): the export must keep the NameIds when the EXP/tempo correction rebuilds the bundle ----
    // research/scene-names-0.8.5.md: WithStoredBase rebuilt the bundle without the names, so every gateway read lost them.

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

    /// <summary>The preset with a valid Custom CHAIN word and BLEND (a bundle refuses a preset without them).</summary>
    static PresetDocument Chained(PresetDocument document)
    {
        new Mx42ChainConfig(0, 11, 11, 0, false, 0).Write(document);
        return document;
    }

    /// <summary>A four-Scene snapshot (legacy 4144 B shape, saved BASE present, no ownership) for <paramref name="live"/>.</summary>
    static Mx42SceneSnapshot FourScenes(PresetDocument live)
    {
        var p = new byte[4144];
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(0), 0x3153424d);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), 4144);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(16), (uint)live.Index);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(24), 15);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(28), 255);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), (ushort)live.Index);
        live.Chain.CopyTo(p, 77);
        for (int module = 0; module < 11; module++)
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(SceneLayout.Ownership + 2 * module), (ushort)CatalogRuntime.Current.SceneMask(module, live.GetEffect(module).Code));
        for (int module = 0; module < 11; module++)
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(SceneLayout.Keys + 4 * module), CatalogRuntime.Current.SceneKeyForIdentity(module, live.GetEffect(module).Code));
        // BASE, LIVE and Scene A-D words of every block come from the preset (ApplySceneWords copies all 60 bytes of each module).
        foreach (int region in new[] { 2816, 3480, SceneLayout.SceneAt(0), SceneLayout.SceneAt(1), SceneLayout.SceneAt(2), SceneLayout.SceneAt(3) })
        {
            uint on = 0;
            for (int module = 0; module < 11; module++)
            {
                var effect = live.GetEffect(module);
                for (int i = 0; i < 15; i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(region + 60 * module + 4 * i), BitConverter.SingleToUInt32Bits(effect.Parameters[i]));
                if (effect.Enabled) on |= 1u << module;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(region + SceneLayout.BypassInState), on);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(36), Crc(p));
        return new Mx42SceneSnapshot(p);
    }

    [Fact]
    public void KeepsTheSceneNamesWhenTheExpCorrectionRebuildsTheBundle()
    {
        var stored = Chained(Stored());
        var live = SelectedLive(stored);
        byte[] names = [18, 0, 0, 0, 0, 0, 0, 0];
        var bundle = Mx42PresetBundle.Create(live, FourScenes(live), names);
        Assert.Equal(names, bundle.NameIds);

        var result = Mx42PresetTransactions.WithStoredBase(bundle, stored);

        Assert.NotSame(bundle, result); // the EXP/tempo differ, so the bundle was rebuilt
        Assert.Equal(names, result.NameIds);
        Assert.Equal("gp200-mx42-scene-preset/v2", result.Schema);
        Assert.Equal(100f, new PresetDocument(result.LivePreset).GetEffect(Vol).Parameters[0]);
    }

    [Fact]
    public void AnUnnamedBundleStaysV1AfterTheExpCorrection()
    {
        var stored = Chained(Stored());
        var live = SelectedLive(stored);
        var bundle = Mx42PresetBundle.Create(live, FourScenes(live), null);

        var result = Mx42PresetTransactions.WithStoredBase(bundle, stored);

        Assert.Null(result.NameIds);
        Assert.Equal("gp200-mx42-scene-preset/v1", result.Schema);
    }
}
