using Gp200.Replica;
using Xunit;

namespace Gp200.Replica.Tests;

/// <summary>
/// WritePlain STOREs the LIVE sound. After selecting the slot the firmware has already
/// applied the physical EXP position and the clock tempo to LIVE, so the target's BASE
/// values must be staged before STORE (protocol 04-scenes-store.md:93).
/// </summary>
public class PlainStoreStagingTests
{
    const int Vol = 10;

    static PresetDocument Target()
    {
        var document = new PresetDocument(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst")));
        if (!document.Expression.Any(a => a.Module == Vol && a.Parameter == 0))
            document.SetDestination(false, document.Expression[0].Slot, Vol, 0);
        var effect = document.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 85f;
        document.SetEffect(Vol, effect.Enabled, values);
        document.SetPatchTempo(120);
        return document;
    }

    /// <summary>LIVE after selection: VOL Volume at the pedal position, tempo from the clock.</summary>
    static PresetDocument LiveAfterSelect(PresetDocument target)
    {
        var live = new PresetDocument(target.ToBytes());
        var effect = live.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = 0.7871f;
        live.SetEffect(Vol, effect.Enabled, values);
        live.SetPatchTempo(97);
        return live;
    }

    [Fact]
    public void StagesTheBaseValueOfExpControlledWordsAndTheTempo()
    {
        var target = Target();
        var live = LiveAfterSelect(target);
        var liveBytes = live.ToBytes();

        var staged = Mx42PresetTransactions.StageForStore(live, target);

        Assert.NotNull(staged);
        Assert.Equal(85f, staged!.GetEffect(Vol).Parameters[0]);
        Assert.Equal((ushort)120, staged.Tempo);
        Assert.True(Mx42PresetBundle.SameWords(target, staged));
        Assert.Equal(live.Expression, staged.Expression);
        Assert.Equal(liveBytes, live.ToBytes()); // the LIVE readback is not mutated
    }

    [Fact]
    public void LeavesOtherWordsAtTheirLiveValues()
    {
        var target = Target();
        var live = LiveAfterSelect(target);
        var effect = live.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[1] = values[1] + 1f; // a word no EXP assignment controls
        live.SetEffect(Vol, effect.Enabled, values);

        var staged = Mx42PresetTransactions.StageForStore(live, target);

        Assert.Equal(values[1], staged!.GetEffect(Vol).Parameters[1]);
        Assert.Equal(85f, staged.GetEffect(Vol).Parameters[0]);
    }

    [Fact]
    public void SendsNothingWhenLiveAlreadyHoldsTheBaseValues()
    {
        var target = Target();
        Assert.Null(Mx42PresetTransactions.StageForStore(new PresetDocument(target.ToBytes()), target));
    }
}
