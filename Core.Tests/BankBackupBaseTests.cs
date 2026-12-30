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
}
