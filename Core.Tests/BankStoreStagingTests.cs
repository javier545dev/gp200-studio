using Gp200.Replica;
using Xunit;

namespace Gp200.Replica.Tests;

/// <summary>
/// Bank operations (rename, copy/move, swap, save-as, import) go through Mx42PresetTransactions.Write, which STOREs
/// LIVE after selecting the slot. The Scene bank LIVE words can match while the physical EXP position already moved
/// VOL Volume, so the EXP/tempo BASE values must be staged whenever they differ (incident: gateway rename_preset of
/// 04-B stored VOL Volume at the pedal position, journal 000018-20261230-085239-write-04-B).
/// </summary>
public class BankStoreStagingTests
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

    static PresetDocument WithVolume(PresetDocument source, float volume)
    {
        var live = new PresetDocument(source.ToBytes());
        var effect = live.GetEffect(Vol);
        var values = (float[])effect.Parameters.Clone();
        values[0] = volume;
        live.SetEffect(Vol, effect.Enabled, values);
        return live;
    }

    [Fact]
    public void StagesTheExpControlledVolumeEvenWhenTheSceneLiveWordsMatch()
    {
        var target = Target();
        var live = WithVolume(target, 0.7871f); // same tempo, Scene LIVE words already equal

        var staged = Mx42PresetTransactions.StageForBankStore(live, target, sameLive: true);

        Assert.NotNull(staged);
        Assert.Equal(85f, staged!.GetEffect(Vol).Parameters[0]);
        Assert.True(Mx42PresetBundle.SameWords(target, staged));
    }

    [Fact]
    public void StagesTheTempo()
    {
        var target = Target();
        var live = new PresetDocument(target.ToBytes());
        live.SetPatchTempo(97);

        var staged = Mx42PresetTransactions.StageForBankStore(live, target, sameLive: true);

        Assert.Equal((ushort)120, staged!.Tempo);
    }

    [Fact]
    public void StillReappliesLiveWhenTheSceneLiveWordsDiffer()
    {
        var target = Target();
        var staged = Mx42PresetTransactions.StageForBankStore(new PresetDocument(target.ToBytes()), target, sameLive: false);
        Assert.NotNull(staged);
        Assert.True(Mx42PresetBundle.SameWords(target, staged!));
    }

    [Fact]
    public void SendsNothingWhenLiveAlreadyHoldsTheBaseValues()
    {
        var target = Target();
        Assert.Null(Mx42PresetTransactions.StageForBankStore(new PresetDocument(target.ToBytes()), target, sameLive: true));
    }
}
